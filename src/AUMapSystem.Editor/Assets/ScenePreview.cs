using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>ドアの画像と、その範囲（ワールド座標）</summary>
public sealed record DoorPicture(string Image, ViewRect Rect, bool FlipX, bool FlipY);

/// <summary>プレビューの部屋のドア: 閉じたときの影の線と、開いた画像・閉じた画像（ゲームから取り込んでいなければ null）</summary>
public sealed record PreviewDoor(Visibility.Segment? Shadow, DoorPicture? Open, DoorPicture? Closed);

/// <summary>aumap-render asset が描いた、ドア・柱を置いた部屋（ワールド座標）</summary>
public sealed record PreviewScene(Bitmap Image, ViewRect Rect, ViewRect View, (double X, double Y) Light, IReadOnlyList<Visibility.Segment> Shadows, IReadOnlyList<PreviewDoor> Doors)
{
    public static PreviewScene Of(Bitmap image, JsonObject o)
    {
        static double[] Numbers(JsonNode n) => n.AsArray().Select(v => (double)v!).ToArray();
        static ViewRect Range(JsonNode n) => Numbers(n) is var v ? new ViewRect(v[0], v[1], v[2], v[3]) : default;
        static Visibility.Segment Line(JsonNode n) => Numbers(n) is var v ? new Visibility.Segment(v[0], v[1], v[2], v[3]) : default;
        static DoorPicture? Picture(JsonNode? n) => n == null ? null : new((string)n["image"]!, Range(n["rect"]!), (bool)n["flipX"]!, (bool)n["flipY"]!);
        var light = Numbers(o["light"]!);
        return new(image, Range(o["rect"]!), Range(o["view"]!), (light[0], light[1]), o["shadows"]!.AsArray().Select(s => Line(s!)).ToList(),
            o["doors"]!.AsArray().Select(d => new PreviewDoor(d!["shadow"] is { } s ? Line(s) : null, Picture(d["open"]), Picture(d["closed"]))).ToList());
    }
}

/// <summary>
/// アセットのプレビューの部屋。
///   ドア  ゲームから取り込んだ画像（開いた画像・閉じた画像）を描く。無ければ、閉じたドアを影の線の所に板として描く。押すと開け閉めする（DoorToggled）
///   影    ShadowOn なら、光源（ドラッグで動かす）から見えない所を暗くする。閉じたドアも光をさえぎる
/// </summary>
public sealed class ScenePreview : Control
{
    /// <summary>光の届く半径</summary>
    const double LightRadius = 6;
    /// <summary>暗い所の色（ゲームの視界の外のように、ほぼ黒で少し透ける）</summary>
    static readonly IBrush Darkness = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0));

    readonly Dictionary<string, Bitmap?> sprites = new();
    PreviewScene? scene;
    (double X, double Y) light;
    bool draggingLight;

    public PreviewScene? Scene => scene;
    /// <summary>閉じたドア（番号）</summary>
    public HashSet<int> ClosedDoors { get; } = new();
    public bool ShadowOn { get; set; }
    public (double X, double Y) Light => light;

    /// <summary>ドアを押して開け閉めした</summary>
    public event Action? DoorToggled;

    public ScenePreview() => ClipToBounds = true;

    public void Show(PreviewScene? next)
    {
        // 光源が見せる範囲の外なら、その部屋の初めの位置へ（同じ範囲のまま描き直したときは、そのまま）
        if (next is { View: var v } && (scene == null || !(light.X >= v.X0 && light.X <= v.X1 && light.Y >= v.Y0 && light.Y <= v.Y1))) light = next.Light;
        scene?.Image.Dispose();
        scene = next;
        InvalidateVisual();
    }

    /// <summary>1 単位の画素と、画面の左上に当たるワールドの点（見せる範囲が収まる大きさ）</summary>
    (double Scale, double Left, double Top) Fit
    {
        get
        {
            var v = scene!.View;
            double w = v.X1 - v.X0, h = v.Y1 - v.Y0, s = Math.Min(Bounds.Width / w, Bounds.Height / h);
            return (s, v.X0 - (Bounds.Width / s - w) / 2, v.Y1 + (Bounds.Height / s - h) / 2);
        }
    }

    internal Point ToScreen(double x, double y) { var (s, l, t) = Fit; return new Point((x - l) * s, (t - y) * s); }
    (double X, double Y) ToWorld(Point p) { var (s, l, t) = Fit; return (p.X / s + l, t - p.Y / s); }
    Rect ToScreen(ViewRect r) => new(ToScreen(r.X0, r.Y1), ToScreen(r.X1, r.Y0));

    public override void Render(DrawingContext ctx)
    {
        var view = new Rect(Bounds.Size);
        ctx.FillRectangle(AppTheme.Document, view);
        if (scene == null || view.Width < 1 || view.Height < 1) return;
        ctx.DrawImage(scene.Image, ToScreen(scene.Rect));
        for (int i = 0; i < scene.Doors.Count; i++)
        {
            var door = scene.Doors[i];
            bool closed = ClosedDoors.Contains(i);
            if ((closed ? door.Closed : door.Open) is { } p && Sprite(p.Image) is { } sprite) DrawSprite(ctx, sprite, p);
            else if (closed && door.Shadow is { } d)
            {
                double width = Math.Max(4, 0.14 * Fit.Scale);
                var (a, b) = (ToScreen(d.Ax, d.Ay), ToScreen(d.Bx, d.By));
                ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(40, 44, 52)), width + 3), a, b);
                ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(138, 148, 166)), width), a, b);
            }
        }
        if (!ShadowOn) return;
        var lines = scene.Shadows.Concat(scene.Doors.Where((_, i) => ClosedDoors.Contains(i)).Select(d => d.Shadow).OfType<Visibility.Segment>()).ToList();
        DrawDarkness(ctx, view, Visibility.Polygon(light.X, light.Y, lines, LightRadius).Select(p => ToScreen(p.X, p.Y)).ToList());
        var at = ToScreen(light.X, light.Y);
        ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, 255, 220, 120)), null, at, 16, 16);
        ctx.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 214, 90)), new Pen(draggingLight ? Brushes.White : new SolidColorBrush(Color.FromRgb(90, 70, 20)), 1.5), at, 7, 7);
    }

    /// <summary>view の中の、見える範囲 visible の外を暗くする</summary>
    static void DrawDarkness(DrawingContext ctx, Rect view, IReadOnlyList<Point> visible)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.SetFillRule(FillRule.EvenOdd);
            c.BeginFigure(view.TopLeft, true);
            c.LineTo(view.TopRight); c.LineTo(view.BottomRight); c.LineTo(view.BottomLeft);
            c.EndFigure(true);
            if (visible.Count >= 3)
            {
                c.BeginFigure(visible[0], true);
                foreach (var p in visible.Skip(1)) c.LineTo(p);
                c.EndFigure(true);
            }
        }
        ctx.DrawGeometry(Darkness, null, g);
    }

    void DrawSprite(DrawingContext ctx, Bitmap sprite, DoorPicture p)
    {
        var r = ToScreen(p.Rect);
        var c = r.Center;
        var flip = Matrix.CreateTranslation(-c.X, -c.Y) * Matrix.CreateScale(p.FlipX ? -1 : 1, p.FlipY ? -1 : 1) * Matrix.CreateTranslation(c.X, c.Y);
        using (ctx.PushTransform(flip))
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            ctx.DrawImage(sprite, r);
    }

    Bitmap? Sprite(string path)
    {
        if (sprites.TryGetValue(path, out var b)) return b;
        try { b = new Bitmap(path); }
        catch (Exception e) when (Faults.IsLibrary(e)) { b = null; }
        return sprites[path] = b;
    }

    /// <summary>画面の点にあるドア（ドアの画像の中か、閉じたドアの線から 10 画素以内）</summary>
    int? DoorAt(Point p)
    {
        for (int i = 0; i < (scene?.Doors.Count ?? 0); i++)
        {
            var door = scene!.Doors[i];
            if (door.Shadow is { } d && Distance(p, ToScreen(d.Ax, d.Ay), ToScreen(d.Bx, d.By)) <= 10) return i;
            if ((ClosedDoors.Contains(i) ? door.Closed : door.Open) is { } picture && ToScreen(picture.Rect).Contains(p)) return i;
        }
        return null;
    }

    static double Distance(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
        double t = l2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
        return Math.Sqrt(Math.Pow(a.X + dx * t - p.X, 2) + Math.Pow(a.Y + dy * t - p.Y, 2));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || scene == null) return;
        var p = e.GetPosition(this);
        var at = ToScreen(light.X, light.Y);
        bool onLight = ShadowOn && Math.Abs(p.X - at.X) <= 12 && Math.Abs(p.Y - at.Y) <= 12;
        if (!onLight && DoorAt(p) is { } i)
        {
            if (!ClosedDoors.Remove(i)) ClosedDoors.Add(i);
            DoorToggled?.Invoke();
        }
        else if (ShadowOn)
        {
            if (!onLight) light = ToWorld(p);
            draggingLight = true;
            e.Pointer.Capture(this);
        }
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (scene == null) return;
        var p = e.GetPosition(this);
        if (draggingLight) { light = ToWorld(p); InvalidateVisual(); return; }
        Cursor = new Cursor(DoorAt(p) != null ? StandardCursorType.Hand : StandardCursorType.Arrow);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (!draggingLight) return;
        draggingLight = false;
        e.Pointer.Capture(null);
        InvalidateVisual();
    }
}
