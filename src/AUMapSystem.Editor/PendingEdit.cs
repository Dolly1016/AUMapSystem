using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Operations;

namespace AUMapSystem.Editor;

/// <summary>
/// 編集を溜めるウィンドウの、まだ保存していない編集。編集はすべて aumap-cli の操作で、画面の中では AUMapSystem.Operations で適用して見せる。
/// ファイルには書かない（保存は、Pending を MapSession.ApplyTo に渡す）。
/// 派生は、編集する範囲（外部の変更と重なったか・元に戻す操作・保留するときの中身）を決める
/// </summary>
public abstract class PendingEdit
{
    /// <summary>元に戻す 1 回分: 操作と、適用した後のマップ</summary>
    sealed record Step(string Label, JsonArray Ops, MapProject Project);

    readonly List<Step> steps = new(), undone = new();
    /// <summary>追加した物（UID は保存するときに決まるので、保存するまでは別名で指す）の、別名 → 画面の中での UID</summary>
    Dictionary<string, string> aliases = new();
    /// <summary>操作が読むために作ったファイル（建物の画像など。相対パス）</summary>
    readonly List<string> files = new();
    MapProject? preview;
    int lastAlias;

    /// <summary>編集する物の ID（建物の UID など）</summary>
    public string Id { get; }
    /// <summary>編集を始めたときのマップ</summary>
    protected MapProject Origin { get; private set; }
    /// <summary>ドラッグの途中を除いた編集を適用したマップ</summary>
    protected MapProject Settled => steps.Count > 0 ? steps[^1].Project : Origin;
    /// <summary>編集（ドラッグの途中を含む）を適用したマップ</summary>
    public MapProject Project => preview ?? Settled;
    public bool Dirty => steps.Count > 0;
    public bool Previewing => preview != null;
    /// <summary>ドラッグの途中を除いた、編集の版（描いた画像が今の編集の物かを見分ける）</summary>
    public int Version { get; private set; }

    /// <summary>編集が変わった（ドラッグの途中を含む）</summary>
    public event Action? Changed;
    /// <summary>操作を断った</summary>
    public event Action<OperationException>? Refused;

    protected PendingEdit(string id, MapProject project)
    {
        Id = id;
        Origin = project;
    }

    // ---------------------------------------------------------------- 派生が決める

    /// <summary>読み直したマップを、編集を始める姿にする（編集の途中で読み書きしない画像を重ねるなど）。使うと決まったら Opened を呼ぶ</summary>
    protected virtual MapProject Open(MapProject project) => project;
    protected virtual void Opened() { }
    /// <summary>読み直したマップに入れ替わった（Changed の前）</summary>
    protected virtual void Replaced() { }
    /// <summary>編集が変わった（Changed の前）</summary>
    protected virtual void Updated() { }
    /// <summary>操作に、編集する物を書き足す</summary>
    protected virtual void Complete(JsonObject op) { }
    /// <summary>追加した物を、後の操作から指す操作か</summary>
    protected abstract bool Adds(string op);

    /// <summary>編集する物が project にあるか（無くなったら、ウィンドウを閉じる）</summary>
    public virtual bool Exists(MapProject project) => true;
    /// <summary>編集を始めたときから、next で同じ物が変わっているか（保存していない編集があるときに呼ぶ）</summary>
    public abstract bool Conflicts(MapProject next);
    /// <summary>next を、編集を始めたときの中身に戻す操作</summary>
    protected abstract JsonArray Restore(MapProject next);
    /// <summary>編集する物を書いたファイル</summary>
    public abstract IReadOnlyList<string> WrittenFiles { get; }
    /// <summary>保留する編集（external は、外部で変更された後のマップ）</summary>
    public abstract HeldEdit Held(MapProject external, IReadOnlyList<ChangeRecord> changes);

    // ---------------------------------------------------------------- 操作が読むファイル

    /// <summary>操作が読むファイルの、新しい名前（マップのディレクトリからの相対パス）。編集を空にしたときに削除する</summary>
    public string NewFile(string extension)
    {
        files.Add($"build/editor/{string.Concat(Id.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'))}-{Guid.NewGuid():N}{extension}");
        return files[^1];
    }

    /// <summary>NewFile のファイルを残す（保留した編集の操作が読む）</summary>
    public void KeepFiles() => files.Clear();

    public void DeleteFiles()
    {
        foreach (var f in files)
            try { File.Delete(Origin.Files.FullPath(f)); }
            catch (Exception e) when (Faults.IsFile(e)) { }
        files.Clear();
    }

    // ---------------------------------------------------------------- 編集

    /// <summary>追加した物の UID を別名に直して、編集する物を書き足す</summary>
    JsonArray Prepare(IEnumerable<JsonObject> ops)
    {
        var ids = aliases.GroupBy(a => a.Value).ToDictionary(g => g.Key, g => g.Last().Key);
        JsonNode? Point(JsonNode? n) => n switch
        {
            JsonObject o => new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, Point(kv.Value)))),
            JsonArray a => new JsonArray(a.Select(Point).ToArray()),
            JsonValue v when v.GetValueKind() == JsonValueKind.String && ids.TryGetValue(v.GetValue<string>(), out var alias) => alias,
            _ => n?.DeepClone(),
        };
        return new JsonArray(ops.Select(o =>
        {
            var op = (JsonObject)Point(o)!;
            Complete(op);
            if (op["as"] == null && Adds((string)op["op"]!)) op["as"] = NewAlias();
            return (JsonNode)op;
        }).ToArray());
    }

    /// <summary>新しい別名（1 回の編集の中で、追加した物を次の操作から指すとき）</summary>
    public string NewAlias() => $"$e{++lastAlias}";

    /// <summary>1 回で元に戻せる編集として適用する。追加した物の UID を返す（追加しない操作なら空。断ったら null）</summary>
    public IReadOnlyList<string>? Apply(string label, params JsonObject[] ops)
    {
        preview = null;
        var draft = new MapDraft(Settled);
        var prepared = Prepare(ops);
        try
        {
            var added = Changes.Run(draft, prepared, aliases).Added.Select(a => a.Id).ToList();
            steps.Add(new Step(label, prepared, draft.Project));
            undone.Clear();
            Update();
            return added;
        }
        catch (ChangeException e)
        {
            Update(false);
            Refused?.Invoke(e.Reason);
            return null;
        }
    }

    /// <summary>ドラッグの途中: 最後の編集に操作を重ねた姿を見せる。適用できなければ、前の姿のまま false</summary>
    public bool Preview(params JsonObject[] ops)
    {
        var draft = new MapDraft(Settled);
        try { Changes.Run(draft, Prepare(ops), new(aliases)); }
        catch (ChangeException) { return false; }
        preview = draft.Project;
        Update(false);
        return true;
    }

    /// <summary>ドラッグをやめて、最後の編集の姿に戻す</summary>
    public void CancelPreview()
    {
        preview = null;
        Update(false);
    }

    /// <summary>元に戻した編集の見出し（無ければ null）</summary>
    public string? Undo() => Move(steps, undone);
    public string? Redo() => Move(undone, steps);

    string? Move(List<Step> from, List<Step> to)
    {
        if (from.Count == 0) return null;
        preview = null;
        var s = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(s);
        Update();
        return s.Label;
    }

    /// <summary>保存していない操作（順に適用する）と、その見出し</summary>
    public (string Label, JsonObject[] Ops) Pending =>
        (steps.Count > 1 ? UiText.T("op.label.more", new { label = steps[0].Label, count = steps.Count - 1 }) : steps.FirstOrDefault()?.Label ?? "",
        steps.SelectMany(s => s.Ops).Select(o => (JsonObject)o!.DeepClone()).ToArray());

    /// <summary>Pending の操作を、ツールに渡す JSON にする</summary>
    public string PendingJson => new JsonArray(Pending.Ops.Select(o => (JsonNode)o).ToArray()).ToJsonString();

    /// <summary>保存していない編集（1 回で元に戻す単位）</summary>
    protected IReadOnlyList<(string Label, JsonArray Ops)> Edits => steps.Select(s => (s.Label, s.Ops)).ToList();

    // ---------------------------------------------------------------- 読み直したマップに合わせる

    /// <summary>保存した後など: 編集を空にして、読み直したマップから始める</summary>
    public void Reset(MapProject project)
    {
        steps.Clear();
        undone.Clear();
        aliases = new();
        DeleteFiles();
        Replace(Open(project));
    }

    /// <summary>ほかで変わったマップに、保存していない編集を適用し直す。適用できなければ、何も変えずに false</summary>
    public bool Rebase(MapProject project) => Restart(Open(project), steps);

    /// <summary>ほかで変わった物を、編集を始めたときの中身に戻してから、保存していない編集を重ねる。適用できなければ、何も変えずに false</summary>
    public bool Overwrite(MapProject project)
    {
        try { return Restart(Open(project), steps.Prepend(new Step(UiText.T("externalChange.overwrite"), Restore(project), project))); }
        catch (Exception e) when (Faults.IsFile(e)) { return false; }
    }

    bool Restart(MapProject from, IEnumerable<Step> edits)
    {
        var again = new List<Step>();
        var names = new Dictionary<string, string>();
        var at = from;
        try
        {
            foreach (var s in edits)
            {
                var draft = new MapDraft(at);
                Changes.Run(draft, s.Ops, names);
                again.Add(s with { Project = at = draft.Project });
            }
        }
        catch (ChangeException) { return false; }
        steps.Clear();
        steps.AddRange(again);
        undone.Clear();
        aliases = names;
        Replace(from);
        return true;
    }

    void Replace(MapProject from)
    {
        Origin = from;
        preview = null;
        Opened();
        Replaced();
        Update();
    }

    void Update(bool settled = true)
    {
        if (settled) Version++;
        Updated();
        Changed?.Invoke();
    }
}
