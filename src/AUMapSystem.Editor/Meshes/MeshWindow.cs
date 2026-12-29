using System.Globalization;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace AUMapSystem.Editor;

/// <summary>
/// 背景 1 つのメッシュエディタ（主な画面のヒエラルキーの背景から開く）。左に形の一覧、中央にビュー、右にインスペクタ。
/// 面の塗り分けと、マップのプレビュー（後ろに地面とほかの背景、上に半透明の建物）は、aumap-render に求める
/// </summary>
public sealed class MeshWindow : EditWindow
{
    /// <summary>上に重ねる建物の不透明度</summary>
    const double AboveOpacity = 0.5;
    /// <summary>プレビューの画像の、長い辺の画素の上限</summary>
    const int MaxPixels = 4096;

    readonly MapSession session;
    readonly MeshEdit edit;
    readonly MeshCanvas canvas;
    readonly MeshList list;
    readonly MeshPanel panel;
    readonly LatestTask faces, map;
    readonly CheckBox showMap = new() { Content = UiText.T("meshEditor.showMapPreview"), IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>出しているプレビューの範囲と細かさ（マップが変わったら null）</summary>
    (ViewRect Rect, double Ppu)? shownMap;
    readonly string mapFile = $"build/editor/mesh-{Guid.NewGuid():N}";
    /// <summary>塗り分けた面を出している編集の版</summary>
    int drawn = -1;

    // 画面のテストから触る部品
    internal MeshCanvas Canvas => canvas;
    internal MeshList List => list;
    internal MeshPanel Panel => panel;
    internal MeshEdit Edit => edit;
    internal CheckBox MapPreviewCheck => showMap;
    internal bool Waiting => faces.Busy || map.Busy || drawn != edit.Version;
    internal string BackgroundId => edit.Id;

    public MeshWindow(MapSession session, string background) : this(session, new MeshEdit(session.Project, background)) { }

    MeshWindow(MapSession session, MeshEdit edit) : base(session, edit)
    {
        (this.session, this.edit) = (session, edit);
        var model = new BackgroundMesh(edit);
        canvas = new MeshCanvas(model);
        list = new MeshList(model, canvas);
        panel = new MeshPanel(model, canvas);
        faces = new LatestTask(DrawFaces);
        map = new LatestTask(DrawMap);
        faces.Failed += Failed;
        map.Failed += Failed;

        Button Tool(string text, Action click)
        {
            var b = new Button { Content = UiText.T(text) };
            b.Click += (_, _) => click();
            return b;
        }
        var top = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(8, 6),
            Children = { Tool("meshEditor.save", () => _ = Save()), Tool("meshEditor.undo", Undo), Tool("meshEditor.redo", Redo), Tool("meshEditor.fit", canvas.FitAll), showMap },
        };
        list.Width = 260;
        Content = AppLayout.Shell(top, status, list, panel, canvas, errors, 120);

        showMap.IsCheckedChanged += (_, _) => RequestMap(true);
        canvas.ViewChanged += () => RequestMap(false);
        canvas.CursorMoved += w => status.Position.Text = $"x {w.X:0.00}  y {w.Y:0.00}";
        session.Reloaded += MapChanged;
        Opened += (_, _) => { canvas.FitAll(); canvas.Focus(); };
        Closed += (_, _) =>
        {
            session.Reloaded -= MapChanged;
            faces.Dispose();
            map.Dispose();
            canvas.Dispose();
            model.Dispose();
        };
        Begin();
    }

    protected override string Caption => UiText.T("meshEditor.title", new { name = edit.Id, dirty = "" });
    protected override string EditedName => edit.Id;
    protected override string TitleText(string dirty) => UiText.T("meshEditor.title", new { name = edit.Id, dirty });
    protected override bool Operating => canvas.Operating;
    protected override void Edited() => faces.Request();
    protected override void FocusView() => canvas.Focus();

    protected override bool KeyPressed(KeyEventArgs e, bool ctrl)
    {
        if (ctrl) return false;
        switch (e.Key)
        {
            case Key.F: canvas.FitAll(); return true;
            case Key.Delete: canvas.RemoveSelected(); return true;
            case Key.B or Key.E when canvas.Masking && !canvas.Operating:
                canvas.Eraser = e.Key == Key.E;
                panel.Refresh();
                return true;
            default: return false;
        }
    }

    // ---------------------------------------------------------------- aumap-render に求める

    void Failed(string message) => status.Fail($"{UiText.T("MainWindow.Generate.3")} — {message}");

    async Task DrawFaces()
    {
        int version = edit.Version;
        var r = await Tools.Render(edit.PendingJson, "background", edit.Project.AumapPath, "--background", edit.Id, "--ops", "-");
        if (faces.Disposed) return;
        drawn = version;
        if (r.ErrorMessage is { } message) { Failed(message); return; }
        status.Drew();
        canvas.Show(r.Output["faces"]!.AsArray().Select(f => new MeshFill(ColorEditor.Parse((string)f!["color"]!)!.Value, BuildingPicture.Shape(f["polygons"]!.AsArray()))).ToList());
        ShowErrors(r.Diagnostics());
    }

    void MapChanged() => RequestMap(true);

    /// <summary>マップのプレビューを描き直す（again でなければ、出している画像で足りないときだけ）</summary>
    void RequestMap(bool again)
    {
        if (again) shownMap = null;
        if (showMap.IsChecked != true) { canvas.ShowMap(null, null); return; }
        if (canvas.Bounds.Width < 1 || canvas.Bounds.Height < 1) return;
        var v = canvas.Visible;
        if (shownMap is { } s && s.Rect.X0 <= v.X0 && s.Rect.Y0 <= v.Y0 && s.Rect.X1 >= v.X1 && s.Rect.Y1 >= v.Y1 && canvas.View.Scale <= s.Ppu * 1.5) return;
        map.Request();
    }

    async Task DrawMap()
    {
        if (showMap.IsChecked != true) return;
        // 見えている範囲より広く描いて、少し動かしただけでは描き直さない
        var v = canvas.Visible;
        double mx = (v.X1 - v.X0) / 4, my = (v.Y1 - v.Y0) / 4;
        var rect = new ViewRect(v.X0 - mx, v.Y0 - my, v.X1 + mx, v.Y1 + my);
        double scale = canvas.View.Scale, ppu = Math.Min(scale, MaxPixels / Math.Max(rect.X1 - rect.X0, rect.Y1 - rect.Y0));
        shownMap = (rect, scale);
        var pictures = await Task.WhenAll(Draw("behind", rect, ppu, "ground,backgrounds", 1), Draw("above", rect, ppu, "buildings", AboveOpacity));
        if (map.Disposed || showMap.IsChecked != true || pictures.Contains(null)) { foreach (var p in pictures) p?.Image.Dispose(); return; }
        canvas.ShowMap(pictures[0], pictures[1]);
    }

    async Task<MapPicture?> Draw(string name, ViewRect rect, double ppu, string only, double opacity)
    {
        static string N(double x) => x.ToString("0.####", CultureInfo.InvariantCulture);
        var path = session.Project.Files.FullPath($"{mapFile}-{name}.png");
        var r = await Tools.Render(null, "image", session.Project.AumapPath, "--out", path, "--only", only, "--hide", edit.Id,
            "--rect", $"{N(rect.X0)},{N(rect.Y0)},{N(rect.X1)},{N(rect.Y1)}", "--ppu", N(ppu));
        if (map.Disposed) return null;
        if (r.ErrorMessage is { } message) { Failed(message); return null; }
        var at = r.Output["rect"]!.AsArray().Select(x => (double)x!).ToArray();
        var image = await Task.Run(() =>
        {
            var read = Png.Load(path);
            File.Delete(path);
            return Faded(read, opacity);
        });
        return new MapPicture(image, new ViewRect(at[0], at[1], at[2], at[3]));
    }

    /// <summary>不透明度を掛けた画像</summary>
    static Bitmap Faded(Rgba8Image image, double opacity)
    {
        for (int i = 3; i < image.Data.Length; i += 4) image.Data[i] = (byte)Math.Round(image.Data[i] * opacity);
        var bitmap = new WriteableBitmap(new PixelSize(image.Width, image.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using var frame = bitmap.Lock();
        for (int y = 0; y < image.Height; y++) System.Runtime.InteropServices.Marshal.Copy(image.Data, y * image.Width * 4, frame.Address + y * frame.RowBytes, image.Width * 4);
        return bitmap;
    }
}
