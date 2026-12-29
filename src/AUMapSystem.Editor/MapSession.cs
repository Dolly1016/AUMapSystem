using System.Globalization;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AUMapSystem.Editor;

/// <summary>ワールド座標の矩形</summary>
public readonly record struct ViewRect(double X0, double Y0, double X1, double Y1);

/// <summary>適用の結果: 書けた、ほかで変更されていた、書けなかった</summary>
public enum ApplyOutcome { Done, Conflict, Failed }

/// <summary>aumap-render の画像 1 枚と、それが写しているワールドの範囲</summary>
public sealed record MapPicture(Bitmap Image, ViewRect Rect, double Ppu = 0);

/// <summary>
/// 開いているマップか、アセットプロジェクト 1 つ。画面のスレッドで使う（アセットプロジェクトには、描くマップが無い）。
///   読む   ファイルを見張り、誰が変えても（この画面・AI エージェント・手）読み直して、描き直す
///   変える 操作を aumap-cli apply に渡す。取り消しは、この画面で行った変更だけを aumap-cli revert で戻す
///   描く   aumap-render image に、マップの全体を描かせて持っておく。動かす・拡大するだけなら描き直さない。
///          全体の画像では粗い所と、文字などを重ねるときだけ、見えている所を別に描く（Detail）。描いている間に中身が変わったら、終わってから最後の状態を描く
/// </summary>
public sealed class MapSession : IDisposable
{
    internal const string Author = "AUMapEditor";
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(200);

    readonly FileSystemWatcher watcher;
    readonly DispatcherTimer changed;
    readonly List<(int Number, string Label)> undo = new(), redo = new();
    /// <summary>画像の長い辺の画素（1 単位 100 画素で、60 単位まで）</summary>
    const int MaxPixels = 6000;
    ViewRect? visible;
    double needPpu;
    IReadOnlyList<string> detailOverlays = [];
    /// <summary>描く中身の版と、それぞれの画像を描いたときの版</summary>
    int content = 1, pictureContent, detailContent, detailFailed;
    IReadOnlyList<string> overlays = [];
    readonly HashSet<string> hidden = new(StringComparer.OrdinalIgnoreCase);
    JsonArray? trial;
    bool drawing, disposed;

    public string AumapPath { get; }
    public MapProject Project { get; private set; }
    /// <summary>読んだ入力の版（ApplyTo に渡すと、その後に変わっていれば適用しない）</summary>
    public string Revision { get; private set; } = "";
    /// <summary>読んだときの診断と、生成したときの診断</summary>
    public DiagnosticLog Diagnostics { get; private set; } = new();
    /// <summary>マップの全体の画像</summary>
    public MapPicture? Picture { get; private set; }
    /// <summary>全体の画像の上に重ねる、見えている所の画像（要らなければ null）</summary>
    public MapPicture? Detail { get; private set; }
    /// <summary>開いたときに見せる範囲（建物とスポーン地点。建物が無ければ地面）</summary>
    public ViewRect Home { get; private set; }
    public bool Drawing => drawing;
    /// <summary>生成したドア（最後に描いた姿の物）</summary>
    public IReadOnlyList<BuiltDoor> Doors { get; private set; } = [];

    /// <summary>マップを読み直した</summary>
    public event Action? Reloaded;
    /// <summary>画像か診断が変わった</summary>
    public event Action? Drawn;
    /// <summary>知らせ（ステータスバーに出す）</summary>
    public event Action<string>? Said;

    public MapSession(string aumapPath)
    {
        AumapPath = Path.GetFullPath(aumapPath);
        Project = Load();
        changed = new DispatcherTimer(Settle, DispatcherPriority.Background, (_, _) => Reload());
        changed.Stop();
        watcher = new FileSystemWatcher(Project.Root) { IncludeSubdirectories = true };
        watcher.Changed += Seen;
        watcher.Created += Seen;
        watcher.Deleted += Seen;
        watcher.Renamed += Seen;
        watcher.EnableRaisingEvents = true;
    }

    public void Dispose()
    {
        disposed = true;
        Play?.Dispose();
        watcher.Dispose();
        changed.Stop();
    }

    /// <summary>最初の画像を描き始める</summary>
    public void Start() => Draw();

    MapProject Load()
    {
        var log = new DiagnosticLog();
        // 版は読む前に求める。読んでいる間に変わったら、版が違うので適用で断られる
        var revision = new ProjectFiles(Path.GetDirectoryName(AumapPath)!).Revision(Path.GetFileName(AumapPath));
        var project = MapProject.Load(AumapPath, log);
        Revision = revision;
        Diagnostics = log;
        return project;
    }

    /// <summary>入力のファイルが変わった（見張りのスレッドで呼ばれる）。続けて変わる間は待つ</summary>
    void Seen(object sender, FileSystemEventArgs e)
    {
        var top = Project.Relative(e.FullPath).Split('/')[0];
        if (top is "build" or ProjectStore.HistoryDir or ExternalChange.HeldDir || e.FullPath.EndsWith(".tmp", StringComparison.Ordinal)) return;
        Dispatcher.UIThread.Post(() => { if (disposed) return; changed.Stop(); changed.Start(); });
    }

    public void Reload()
    {
        changed.Stop();
        try { Project = Load(); }
        catch (Exception e) when (Faults.IsFile(e)) { changed.Start(); return; }   // 書いている途中。少し待って読み直す
        catch (Exception e) when (e is System.Text.Json.JsonException or DiagnosticException) { Said?.Invoke(e.Message); return; }
        Reloaded?.Invoke();
        Redraw();
    }

    // ---------------------------------------------------------------- 変える

    /// <summary>操作をまとめて適用する（書けたか）</summary>
    public async Task<bool> Apply(string label, params JsonObject[] ops) => await ApplyTo(null, label, ops) == ApplyOutcome.Done;

    /// <summary>操作をまとめて適用して、追加した物の UID（か名前）を返す（書けなければ null）</summary>
    public async Task<string?> Add(string label, params JsonObject[] ops) => await ApplyTo(null, label, ops) == ApplyOutcome.Done ? added : null;
    string? added;

    /// <summary>expect の版のままなら、操作をまとめて適用する。allowErrors でなければ、新しいエラーが出る変更は断る。ほかで変更されていれば、書かずに Conflict</summary>
    public async Task<ApplyOutcome> ApplyTo(string? expect, string label, JsonObject[] ops, bool allowErrors = false)
    {
        var request = new JsonObject { ["author"] = Author, ["label"] = label, ["ops"] = new JsonArray(ops.Select(o => (JsonNode)o).ToArray()) };
        if (expect != null) request["expect"] = expect;
        bool tried = trial != null;
        trial = null;
        var outcome = await Run(request, expect, label, allowErrors);
        if (tried && outcome != ApplyOutcome.Done) Redraw();
        return outcome;
    }

    /// <summary>
    /// 変更と「元に戻す」は 1 つずつ順に。変更がファイルに書かれてから履歴に入るまでの間に元に戻すと、1 つ前の変更を戻そうとしてしまう
    /// （画面は、ファイルが変わった時点で新しくなるので、その間にも押せる）
    /// </summary>
    readonly SemaphoreSlim turn = new(1, 1);

    async Task<ApplyOutcome> Run(JsonObject request, string? expect, string label, bool allowErrors)
    {
        await turn.WaitAsync();
        try { return await Write(request, expect, label, allowErrors); }
        finally { turn.Release(); }
    }

    async Task<ApplyOutcome> Write(JsonObject request, string? expect, string label, bool allowErrors)
    {
        var r = await Tools.Cli(request.ToJsonString(), ["apply", AumapPath, "--ops", "-", .. allowErrors ? new[] { "--allow-errors" } : []]);
        if (expect != null && r.ExitCode == ExitCodes.Conflict) return ApplyOutcome.Conflict;
        if (r.ExitCode != 0)
        {
            Said?.Invoke(UiText.T("MainWindow.ApplyEdit.1", new { label }) + Reason(r));
            return ApplyOutcome.Failed;
        }
        added = (string?)r.Output["added"]?.AsArray().LastOrDefault()?["id"];
        if ((int?)r.Output["change"] is { } number) { undo.Add((number, label)); redo.Clear(); }
        var notes = r.Output["notes"]?.AsArray().Select(n => (string)n!).ToList() ?? [];
        Said?.Invoke(UiText.T("MainWindow.ApplyEdit.2", new { label }) + (notes.Count > 0 ? " — " + string.Join(" / ", notes) : ""));
        Reload();
        return ApplyOutcome.Done;
    }

    /// <summary>知らせを出す</summary>
    public void Say(string text) => Said?.Invoke(text);

    static string Reason(ToolResult r) => (r.ErrorMessage ?? r.Diagnostics("newErrors").Items.FirstOrDefault()?.Message) is { } m ? $" — {m}" : "";

    public Task Undo() => Step(undo, redo, "MainWindow.MainWindow.7");
    /// <summary>やり直す（取り消しの変更を、さらに元に戻す）</summary>
    public Task Redo() => Step(redo, undo, "MainWindow.MainWindow.9");

    async Task Step(List<(int Number, string Label)> from, List<(int Number, string Label)> to, string textKey)
    {
        await turn.WaitAsync();
        try { await TakeStep(from, to, textKey); }
        finally { turn.Release(); }
    }

    async Task TakeStep(List<(int Number, string Label)> from, List<(int Number, string Label)> to, string textKey)
    {
        if (from.Count == 0) return;
        var last = from[^1];
        var r = await Tools.Cli(null, "revert", AumapPath, last.Number.ToString(CultureInfo.InvariantCulture), "--author", Author);
        if (r.ExitCode != 0) { Said?.Invoke(r.ErrorMessage ?? ""); return; }
        from.RemoveAt(from.Count - 1);
        to.Add(((int)r.Output["change"]!["number"]!, last.Label));
        Said?.Invoke($"{UiText.T(textKey)}: {last.Label}");
        Reload();
    }

    // ---------------------------------------------------------------- 描く

    /// <summary>
    /// 見えている範囲と、要る細かさ（1 単位の画素）、重ねる物を知らせる。
    /// 全体の画像と拡大用の画像で足りていれば、描き直さない
    /// </summary>
    public void Look(ViewRect visible, double ppu, IReadOnlyList<string> show)
    {
        (this.visible, needPpu, overlays) = (visible, ppu, show);
        if (Picture == null) return;   // 最初の画像が出たら、改めて呼ばれる
        if (!NeedsDetail) { if (Detail != null) SetDetail(null); return; }
        if (!DetailCovers) Draw();
    }

    /// <summary>全体の画像では足りないか: 粗すぎるか、重ねる物がある（文字と線の太さは拡大率で変わるので、全体の画像には描けない）</summary>
    bool NeedsDetail => visible != null && detailFailed != content && (overlays.Count > 0 || Picture is { } p && p.Ppu < needPpu * 0.99);

    /// <summary>拡大用の画像が、今の見え方に足りているか（重ねる物があれば、拡大率も同じであること）</summary>
    bool DetailCovers => Detail is { } d && visible is { } v && detailOverlays.SequenceEqual(overlays) && BuildingSpot.Within(d.Rect, v)
        && d.Ppu >= Math.Min(needPpu, DetailPpu(d.Rect)) * 0.99 && (overlays.Count == 0 || d.Ppu <= needPpu * 1.01);

    double DetailPpu(ViewRect r) => Math.Min(needPpu, MaxPixels / Math.Max(r.X1 - r.X0, r.Y1 - r.Y0));

    /// <summary>まだ適用していない操作の姿を描く（色を選んでいる間など。null でやめる）</summary>
    public void Try(JsonObject? op)
    {
        if (op == null && trial == null) return;
        trial = op == null ? null : [op];
        Redraw();
    }

    /// <summary>ビューで隠している物（建物の UID・背景の名前・屋外のオブジェクトと移動装置の UID・スポーン地点）</summary>
    public IReadOnlySet<string> Hidden => hidden;
    public void SetHidden(string key, bool hide)
    {
        if (hide ? hidden.Add(key) : hidden.Remove(key)) Redraw();
    }

    /// <summary>描く中身が変わった: どちらの画像も描き直す</summary>
    void Redraw()
    {
        content++;
        Draw();
    }

    async void Draw()
    {
        if (Project.IsAssetProject || drawing) return;   // 描いている途中なら、終わりに確かめる
        drawing = true;
        try
        {
            while (!disposed)
            {
                // 見えている所を先に描く
                if (Picture != null && NeedsDetail && (detailContent != content || !DetailCovers)) await DrawDetail();
                else if (pictureContent != content) await DrawWhole();
                else if (playing && playContent != content) await DrawPlay();
                else break;
            }
        }
        catch (Exception e) when (Faults.IsProcess(e)) { Failed(e.Message); }
        finally { drawing = false; }
        if (!disposed) Drawn?.Invoke();
    }

    async Task DrawWhole()
    {
        int version = content;
        var r = await Render("whole", ["--whole", "--max", MaxPixels.ToString(CultureInfo.InvariantCulture)]);
        if (disposed) return;
        pictureContent = version;   // 描けなくても、中身が変わるまでは繰り返さない
        if (r is not { } drawn) return;
        var old = Picture;
        (Picture, Home) = (drawn.Picture, RectOf(drawn.Output["view"]!));
        if (Detail != null && !NeedsDetail) SetDetail(null);
        Drawn?.Invoke();
        old?.Image.Dispose();
    }

    /// <summary>景色とパララックスを動かして見る画像</summary>
    public MapPlay? Play { get; private set; }
    bool playing;
    int playContent;
    const int PlayPixels = 3000;

    /// <summary>動かして見る（やめると、画像を捨てる）</summary>
    public bool Playing
    {
        get => playing;
        set
        {
            if (playing == value) return;
            (playing, playContent) = (value, 0);
            if (playing) Draw(); else SetPlay(null);
        }
    }

    void SetPlay(MapPlay? next)
    {
        var old = Play;
        Play = next;
        Drawn?.Invoke();
        old?.Dispose();
    }

    async Task DrawPlay()
    {
        int version = content;
        var dir = Path.Combine(Project.Root, "build", "editor", "layers");
        var r = await Render("play", ["--whole", "--max", PlayPixels.ToString(CultureInfo.InvariantCulture), "--layers", dir]);
        if (disposed) return;
        playContent = version;
        if (r is not { } drawn) return;
        drawn.Picture.Image.Dispose();
        var next = await Task.Run(() => MapPlay.Read((JsonObject)drawn.Output["layers"]!));
        if (disposed || !playing) next.Dispose(); else SetPlay(next);
    }

    async Task DrawDetail()
    {
        int version = content;
        var show = overlays;
        // 見えている範囲より広く描いて、少し動かしただけでは描き直さない
        var v = visible!.Value;
        double mx = (v.X1 - v.X0) / 2, my = (v.Y1 - v.Y0) / 2;
        var rect = new ViewRect(v.X0 - mx, v.Y0 - my, v.X1 + mx, v.Y1 + my);
        static string N(double x) => x.ToString("0.####", CultureInfo.InvariantCulture);
        List<string> args = ["--rect", $"{N(rect.X0)},{N(rect.Y0)},{N(rect.X1)},{N(rect.Y1)}", "--ppu", N(DetailPpu(rect))];
        if (show.Count > 0) args.AddRange(["--show", string.Join(",", show)]);
        var r = await Render("view", args);
        if (disposed) return;
        (detailContent, detailOverlays) = (version, show);
        if (r is not { } drawn) { detailFailed = version; return; }
        SetDetail(drawn.Picture);
    }

    void SetDetail(MapPicture? next)
    {
        var old = Detail;
        Detail = next;
        Drawn?.Invoke();
        old?.Image.Dispose();
    }

    void Failed(string message) => Said?.Invoke($"{UiText.T("MainWindow.Generate.3")} — {message}");
    static ViewRect RectOf(JsonNode n) { var r = n.AsArray().Select(x => (double)x!).ToArray(); return new(r[0], r[1], r[2], r[3]); }

    /// <summary>aumap-render image を動かして、画像を読む（描けなければ、知らせて null）</summary>
    async Task<(MapPicture Picture, JsonObject Output)?> Render(string name, IReadOnlyList<string> range)
    {
        var path = Path.Combine(Project.Root, "build", "editor", name + ".png");
        List<string> args = ["image", AumapPath, "--out", path, .. range];
        foreach (var key in hidden.Where(k => Project.Buildings.ContainsKey(k) || Project.Map.Scenery?.Any(s => Names.Same(s.Id, k)) == true || Project.Map.Backgrounds?.Any(b => Names.Same(b.Id, k)) == true || Project.Map.Transports?.Any(t => Names.Same(t.Id, k)) == true || Project.Map.Objects?.Any(o => Names.Same(o.Id, k)) == true)) args.AddRange(["--hide", key]);
        var ops = trial?.ToJsonString();
        if (ops != null) args.AddRange(["--ops", "-"]);
        var r = await Tools.Render(ops, args.ToArray());
        if (disposed) return null;
        if (r.ErrorMessage is { } message) { Failed(message); return null; }
        var image = await Task.Run(() => { using var stream = File.OpenRead(path); return new Bitmap(stream); });
        if (disposed) { image.Dispose(); return null; }
        Diagnostics = r.Diagnostics();
        Doors = ModelJson.Read<List<BuiltDoor>>(r.Output["doors"]!.ToJsonString());
        return (new MapPicture(image, RectOf(r.Output["rect"]!), (double)r.Output["ppu"]!), r.Output);
    }
}
