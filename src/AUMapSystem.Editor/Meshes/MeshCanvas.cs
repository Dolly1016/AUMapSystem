using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using G = NetTopologySuite.Geometries.Geometry;
using Point = Avalonia.Point;

namespace AUMapSystem.Editor;

/// <summary>塗り分けた面の 1 つ（aumap-render の結果）</summary>
public sealed record MeshFill(Color Color, G Shape);

/// <summary>
/// メッシュエディタのビュー。塗り分けた面（Show で受け取る）の上で、輪郭・くり抜き・描き込みを編集する。
///   編集する形   Active（MeshGeometry の番号）。形の中を押すと、その形になる（手前の描き込み → くり抜き → 輪郭の順）
///   つまみ       矩形の角・円の中心と半径・頂点・通る点をドラッグ（Grid の間隔に合わせる。Alt を押している間は合わせない）
///   辺の中点     ドラッグすると、そこに頂点を追加する
///   形の中       ドラッグで形ごと動かす（スタンプは配置する位置）
///   右クリック   頂点の削除、角の切り替え。くり抜き・描き込みの中なら、それを削除
///   範囲を塗る   散布を編集しているとき（MaskMode）、左ドラッグで散布の範囲を塗る（Eraser なら消す）
/// ドラッグの間は線だけを動かし、面は離してから塗り分け直す
/// </summary>
public sealed class MeshCanvas : WorldCanvas, IDisposable
{
    enum Grab { None, Handle, Midpoint, Body, Stamp }

    static readonly IBrush HoleLine = new SolidColorBrush(Color.FromRgb(255, 170, 80));
    static readonly IBrush PaintLine = new SolidColorBrush(Color.FromRgb(255, 210, 60));
    /// <summary>散布の範囲を示す色</summary>
    static readonly Color MaskColor = Color.FromArgb(110, 80, 200, 255);

    readonly MeshModel model;
    PendingEdit Edit => model.Edit;
    MeshGeometry Geo => model.Geometry;

    Grab grab;
    int handle;
    /// <summary>ドラッグで動かす、もとの形</summary>
    ShapeSpec? basis;
    WorldPoint from, stampFrom;
    Point pressed;
    bool free;
    /// <summary>離したときに適用する操作と、その見出し</summary>
    JsonObject? pending;
    string label = "";

    ScatterStroke? stroke;
    readonly List<WorldPoint> strokePoints = new();
    WorldPoint? hover;

    IReadOnlyList<MeshFill> fills = [];
    (Point Center, double Scale, Size Size, List<(IBrush Brush, StreamGeometry Shape)> Drawn)? fillCache;
    (PaintMask Mask, WriteableBitmap Image)? maskImage;
    MapPicture? behind, above;

    public MeshCanvas(MeshModel model)
    {
        this.model = model;
        model.Changed += Revalidate;
    }

    /// <summary>編集する形（MeshGeometry の番号）</summary>
    public int Active { get; private set; }
    /// <summary>選んだ頂点（無ければ -1）</summary>
    public int SelectedVertex { get; private set; } = -1;
    public event Action? SelectionChanged;

    /// <summary>散布の範囲を塗る</summary>
    public bool MaskMode { get; set; }
    public bool Eraser { get; set; }
    /// <summary>範囲を塗るブラシの直径（ワールドの長さ）</summary>
    public double BrushSize { get; set; } = 1;
    public bool Masking => MaskMode && ActivePaint is { Kind: "scatter" };
    /// <summary>ドラッグしている（塗っている間を含む）</summary>
    public bool Operating => grab != Grab.None || stroke != null;

    ShapeSpec? ActiveShape => Geo.ShapeAt(Active);
    PaintSpec? ActivePaint => Geo.PaintAt(Active);
    bool ActiveOpen => Geo.IsOpen(Active);
    int ActiveIndex => Active - Geo.PaintBase;

    /// <summary>最後に開いた右クリックのメニュー（画面のテスト用）</summary>
    internal ContextMenu? LastMenu { get; private set; }
    internal IReadOnlyList<MeshFill> Fills => fills;
    internal (MapPicture? Behind, MapPicture? Above) MapPictures => (behind, above);

    public void Dispose()
    {
        ShowMap(null, null);
        maskImage?.Image.Dispose();
        maskImage = null;
    }

    // ---------------------------------------------------------------- 見せる物

    /// <summary>塗り分けた面を見せる</summary>
    public void Show(IReadOnlyList<MeshFill> faces)
    {
        fills = faces;
        fillCache = null;
        InvalidateVisual();
    }

    /// <summary>マップのプレビュー: 面の後ろと上に重ねる画像（前の画像は捨てる）</summary>
    public void ShowMap(MapPicture? behindMesh, MapPicture? aboveMesh)
    {
        behind?.Image.Dispose();
        above?.Image.Dispose();
        (behind, above) = (behindMesh, aboveMesh);
        InvalidateVisual();
    }

    public void FitAll()
    {
        var points = model.HasOutline ? ShapeEdits.Outline(Geo.Shape!) : Geo.Paint.Where(q => q.Shape != null).SelectMany(q => ShapeEdits.Outline(q.Shape!)).Append(default).ToList();
        if (points.Count == 0) return;
        double x0 = points.Min(p => p.X), y0 = points.Min(p => p.Y), x1 = points.Max(p => p.X), y1 = points.Max(p => p.Y);
        double longest = Math.Max(x1 - x0, y1 - y0), margin = model.HasOutline ? Math.Max(2, longest * 0.5) : Math.Max(0.25, longest * 0.25);
        Fit(x0 - margin, y0 - margin, x1 + margin, y1 + margin);
    }

    /// <summary>見えている範囲</summary>
    public ViewRect Visible
    {
        get
        {
            var (a, b) = (ToWorld(new Point(0, Bounds.Height)), ToWorld(new Point(Bounds.Width, 0)));
            return new ViewRect(a.X, a.Y, b.X, b.Y);
        }
    }

    // ---------------------------------------------------------------- 選ぶ

    /// <summary>編集する形を変える（頂点の選択は外す）</summary>
    public void SetActive(int index)
    {
        if (index == Active) return;
        (Active, SelectedVertex) = (index, -1);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    void Select(int vertex)
    {
        if (vertex == SelectedVertex) return;
        SelectedVertex = vertex;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>編集が変わった: 編集する形や選んだ頂点が無くなっていれば外す</summary>
    void Revalidate()
    {
        if (Active >= Geo.Count) SetActive(0);
        if (SelectedVertex >= 0 && (ActiveShape is not { } s || !ShapeEdits.HasVertices(s) || SelectedVertex >= ShapeEdits.Handles(s).Count)) Select(-1);
        InvalidateVisual();
    }

    /// <summary>at にある形（番号。無ければ -1）。散布は、範囲を持たないので選べない</summary>
    public int ItemAt(WorldPoint at)
    {
        var g = Geo;
        for (int k = g.Paint.Count - 1; k >= 0; k--)
        {
            var q = g.Paint[k];
            bool hit = q.Hidden != true && q.Kind switch
            {
                "path" => PathLine(q) is var line && Enumerable.Range(0, Math.Max(0, line.Count - 1)).Any(i => Distance(at, line[i], line[i + 1]) <= Math.Max((q.Width ?? 0) / 2, 6 / Scale)),
                "stamp" => StampRings(q).Any(r => ShapeEdits.Inside(r, at)),
                "scatter" => false,
                _ => q.Shape != null && ShapeEdits.Contains(q.Shape, at),
            };
            if (hit) return g.PaintBase + k;
        }
        for (int i = g.Holes.Count; i >= 1; i--)
            if (ShapeEdits.Contains(g.Holes[i - 1], at)) return i;
        return g.Shape != null && ShapeEdits.Contains(g.Shape, at) ? 0 : -1;
    }

    static double Distance(WorldPoint p, WorldPoint a, WorldPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length2 = dx * dx + dy * dy;
        double t = length2 < 1e-18 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length2, 0, 1);
        double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
        return Math.Sqrt(x * x + y * y);
    }

    /// <summary>帯状の線の中心</summary>
    static List<WorldPoint> PathLine(PaintSpec q) => SmoothCurves.Flatten(q.Points ?? [], false, ShapeEdits.ViewTolerance);

    /// <summary>スタンプの面の輪郭（配置した位置で）</summary>
    List<List<WorldPoint>> StampRings(PaintSpec q)
    {
        if (q.At is not { } at || MeshAssets.Find(Edit.Project.Packs, MeshAssets.StampSection, q.Stamp) is not { } def) return [];
        double scale = q.Scale ?? 1, angle = (q.Angle ?? 0) * Math.PI / 180, cos = Math.Cos(angle), sin = Math.Sin(angle);
        return MeshAssets.Faces(def).Select(f =>
        {
            var (points, curve) = MeshAssets.Points(f.Shape);
            var ring = curve ? SmoothCurves.Flatten(points, true, ShapeEdits.ViewTolerance) : points.Select(p => p.At).ToList();
            return ring.Select(p => new WorldPoint(at.X + (p.X * cos - p.Y * sin) * scale, at.Y + (p.X * sin + p.Y * cos) * scale)).ToList();
        }).ToList();
    }

    // ---------------------------------------------------------------- 描く

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(AppTheme.Document, new Rect(Bounds.Size));
        if (behind != null) Picture(ctx, behind);
        if (!model.HasOutline)
        {
            // 原点
            var o = ToScreen(0, 0);
            var axis = new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 1, DashStyle.Dash);
            ctx.DrawLine(axis, new Point(0, o.Y), new Point(Bounds.Width, o.Y));
            ctx.DrawLine(axis, new Point(o.X, 0), new Point(o.X, Bounds.Height));
        }
        if (fillCache is not { } cache || cache.Center != Center || cache.Scale != Scale || cache.Size != Bounds.Size)
            fillCache = cache = (Center, Scale, Bounds.Size, fills.Select(f => ((IBrush)new SolidColorBrush(f.Color), Geometry(f.Shape))).ToList());
        using (ctx.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased }))
            foreach (var (brush, face) in cache.Drawn) ctx.DrawGeometry(brush, null, face);
        if (above != null) Picture(ctx, above);

        var g = Geo;
        if (g.Shape != null) ctx.DrawGeometry(null, new Pen(AppTheme.Handle, Active == 0 ? 2 : 1), Line(ShapeEdits.Outline(g.Shape), true));
        for (int i = 1; i <= g.Holes.Count; i++)
            ctx.DrawGeometry(null, new Pen(HoleLine, i == Active ? 2 : 1, i == Active ? null : DashStyle.Dash), Line(ShapeEdits.Outline(g.Holes[i - 1]), true));
        if (ActivePaint is { } q) RenderPaint(ctx, q);
        if (Masking && hover is { } h)
        {
            var c = ToScreen(h.X, h.Y);
            double r = BrushSize / 2 * Scale;
            ctx.DrawEllipse(null, new Pen(Brushes.White), c, r, r);
            ctx.DrawEllipse(null, new Pen(Brushes.Black), c, r + 1, r + 1);
        }
        if (ActiveShape is not { } shape) return;
        foreach (var m in ShapeEdits.Midpoints(shape, ActiveOpen)) EditHandles.Midpoint(ctx, ToScreen(m.X, m.Y));
        var handles = ShapeEdits.Handles(shape);
        for (int i = 0; i < handles.Count; i++)
        {
            var at = ToScreen(handles[i].X, handles[i].Y);
            EditHandles.Vertex(ctx, at, i == SelectedVertex);
            if (shape.Curve?[i].Corner == true) ctx.DrawEllipse(Brushes.Black, null, at, 2, 2);
        }
    }

    void Picture(DrawingContext ctx, MapPicture p) => ctx.DrawImage(p.Image, new Rect(ToScreen(p.Rect.X0, p.Rect.Y1), ToScreen(p.Rect.X1, p.Rect.Y0)));

    /// <summary>編集している描き込みの線・範囲</summary>
    void RenderPaint(DrawingContext ctx, PaintSpec q)
    {
        var pen = new Pen(PaintLine, 1.5);
        switch (q.Kind)
        {
            case "path":
                ctx.DrawGeometry(null, new Pen(PaintLine, 1.5, DashStyle.Dash), Line(PathLine(q), false));
                break;
            case "stamp":
                foreach (var r in StampRings(q)) ctx.DrawGeometry(null, pen, Line(r, true));
                if (q.At is not { } at) break;
                var c = ToScreen(at.X, at.Y);
                ctx.DrawLine(pen, c - new Point(6, 0), c + new Point(6, 0));
                ctx.DrawLine(pen, c - new Point(0, 6), c + new Point(0, 6));
                break;
            case "scatter":
                RenderMask(ctx, q);
                break;
            default:
                if (q.Shape != null) ctx.DrawGeometry(null, new Pen(PaintLine, 2), Line(ShapeEdits.Outline(q.Shape), true));
                break;
        }
    }

    /// <summary>散布の範囲を重ねる（塗っている間は、塗った所まで）</summary>
    void RenderMask(DrawingContext ctx, PaintSpec q)
    {
        var (spec, mask) = stroke is { } s ? (s.Spec, s.Mask) : (q.Mask, Mask(q));
        if (spec == null || mask == null) return;
        if (stroke != null || maskImage?.Mask != mask) DrawMask(mask);
        double ppu = spec.Ppu ?? PaintMask.DefaultPpu;
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            ctx.DrawImage(maskImage!.Value.Image, new Rect(ToScreen(spec.Origin.X, spec.Origin.Y + mask.Height / ppu), ToScreen(spec.Origin.X + mask.Width / ppu, spec.Origin.Y)));
    }

    PaintMask? Mask(PaintSpec q) => q.Mask == null ? null : Edit.Project.Files.Draft<ScatterMask>(q.Mask.Image)?.Pixels;

    void DrawMask(PaintMask mask)
    {
        var image = maskImage?.Image;
        if (image == null || image.PixelSize.Width != mask.Width || image.PixelSize.Height != mask.Height)
        {
            image?.Dispose();
            image = new WriteableBitmap(new PixelSize(mask.Width, mask.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        }
        var row = new int[mask.Width];
        int color = MaskColor.R | MaskColor.G << 8 | MaskColor.B << 16 | MaskColor.A << 24;
        using (var frame = image.Lock())
            for (int y = 0; y < mask.Height; y++)
            {
                for (int x = 0; x < row.Length; x++) row[x] = mask.Data[y * mask.Width + x] >= 128 ? color : 0;
                System.Runtime.InteropServices.Marshal.Copy(row, 0, frame.Address + y * frame.RowBytes, row.Length);
            }
        maskImage = (mask, image);
    }

    StreamGeometry Line(IReadOnlyList<WorldPoint> points, bool closed)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        if (points.Count < 2) return g;
        c.BeginFigure(ToScreen(points[0].X, points[0].Y), closed);
        foreach (var p in points.Skip(1)) c.LineTo(ToScreen(p.X, p.Y));
        c.EndFigure(closed);
        return g;
    }

    // ---------------------------------------------------------------- 操作

    double Round(double v) => free ? Math.Round(v, 3) : Math.Round(Math.Round(v / model.Grid) * model.Grid, 4);
    WorldPoint Snap(WorldPoint p) => new(Round(p.X), Round(p.Y));

    int Nearest(Point p, IEnumerable<WorldPoint> points) => EditHandles.Nearest(points.Select(q => ToScreen(q.X, q.Y)).ToList(), p);

    protected override void OnLeftPress(Point screen, WorldPoint world, KeyModifiers mods)
    {
        (basis, from, pressed, pending, free) = (ActiveShape, world, screen, null, mods.HasFlag(KeyModifiers.Alt));
        if (Masking) { BeginStroke(world); return; }
        if (basis != null)
        {
            handle = Nearest(screen, ShapeEdits.Handles(basis));
            if (handle >= 0)
            {
                bool vertices = ShapeEdits.HasVertices(basis);
                (grab, label) = (Grab.Handle, UiText.T(vertices ? "meshEditor.moveVertex" : "meshEditor.resize"));
                if (vertices) Select(handle);
                return;
            }
            handle = Nearest(screen, ShapeEdits.Midpoints(basis, ActiveOpen));
            if (handle >= 0) { (grab, label) = (Grab.Midpoint, UiText.T("meshEditor.addVertex")); return; }
        }
        int item = ItemAt(world);
        SetActive(Math.Max(0, item));
        Select(-1);
        if (item < 0) return;
        basis = ActiveShape;
        if (ActivePaint is { Kind: "stamp", At: { } at }) (grab, stampFrom) = (Grab.Stamp, at);
        else if (basis != null) grab = Grab.Body;
        label = UiText.T(item == 0 ? "meshEditor.move" : Geo.IsHole(item) ? "meshEditor.moveHole" : "meshEditor.movePaint");
    }

    protected override void OnDragThrough(IReadOnlyList<Point> points, KeyModifiers mods)
    {
        hover = ToWorld(points[^1]);
        if (stroke == null) { OnDrag(points[^1], hover.Value, mods); return; }
        foreach (var p in points) StrokeTo(ToWorld(p));
    }

    protected override void OnDrag(Point screen, WorldPoint world, KeyModifiers mods)
    {
        free = mods.HasFlag(KeyModifiers.Alt);
        if (grab == Grab.Midpoint)
        {
            if (EditHandles.Dist(screen, pressed) < EditHandles.DragStart) return;
            basis = ShapeEdits.InsertVertex(basis!, handle, Snap(world));
            grab = Grab.Handle;
            Move(model.SetShape(Active, basis));   // 頂点が増えてから選ぶ
            Select(++handle);
        }
        double dx = Round(world.X - from.X), dy = Round(world.Y - from.Y);
        switch (grab)
        {
            case Grab.Handle: Move(model.SetShape(Active, ShapeEdits.MoveHandle(basis!, handle, Snap(world)))); break;
            case Grab.Body: Move(dx == 0 && dy == 0 ? null : model.SetShape(Active, ShapeEdits.Translate(basis!, dx, dy))); break;
            case Grab.Stamp:
                Move(dx == 0 && dy == 0 ? null : model.SetPaint(ActiveIndex, ("at", Ops.Value(new WorldPoint(Math.Round(stampFrom.X + dx, 4), Math.Round(stampFrom.Y + dy, 4))))));
                break;
        }
    }

    /// <summary>op を適用した姿を見せる（null なら、もとの姿）</summary>
    void Move(JsonObject? op)
    {
        if (op == null) { pending = null; Edit.CancelPreview(); }
        else if (Edit.Preview(op)) pending = op;
    }

    protected override void OnLeftRelease(Point screen, WorldPoint world)
    {
        var (op, painted) = (pending, stroke != null);
        (grab, pending, stroke) = (Grab.None, null, null);
        if (painted)
            Edit.Apply(UiText.T(Eraser ? "meshEditor.maskErase" : "meshEditor.maskPaint"), Ops.Op("scatter.paint",
                ("paint", $"#{ActiveIndex}"), ("points", Ops.Value(strokePoints)), ("size", BrushSize), ("erase", Eraser ? true : null)));
        else if (op != null) Edit.Apply(label, op);
        InvalidateVisual();
    }

    void BeginStroke(WorldPoint world)
    {
        var q = ActivePaint!;
        var outline = ShapeEdits.Outline(Geo.Shape!);
        var (spec, mask) = Mask(q) is { } m ? (q.Mask!, m)
            : ScatterStroke.New("", outline.Min(p => p.X), outline.Min(p => p.Y), outline.Max(p => p.X), outline.Max(p => p.Y), Eraser);
        stroke = new ScatterStroke(spec, mask, BrushSize, Eraser);
        strokePoints.Clear();
        StrokeTo(world);
    }

    void StrokeTo(WorldPoint world)
    {
        var at = new WorldPoint(Math.Round(world.X, 3), Math.Round(world.Y, 3));   // 操作に書く値で塗る
        if (strokePoints.Count > 0 && strokePoints[^1] == at) return;
        strokePoints.Add(at);
        stroke!.LineTo(at);
        InvalidateVisual();
    }

    protected override void OnHover(Point screen, WorldPoint world)
    {
        hover = world;
        if (Masking) { Cursor = new Cursor(StandardCursorType.Cross); InvalidateVisual(); return; }
        bool onHandle = ActiveShape is { } s && (Nearest(screen, ShapeEdits.Handles(s)) >= 0 || Nearest(screen, ShapeEdits.Midpoints(s, ActiveOpen)) >= 0);
        Cursor = onHandle ? new Cursor(StandardCursorType.Hand) : ItemAt(world) >= 0 ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
    }

    protected override void OnRightClick(Point screen, WorldPoint world)
    {
        var menu = new ContextMenu();
        void Item(string text, Action click, bool enabled = true)
        {
            var item = new MenuItem { Header = UiText.T(text), IsEnabled = enabled };
            item.Click += (_, _) => click();
            menu.Items.Add(item);
        }
        int vertex = ActiveShape is { } s && ShapeEdits.HasVertices(s) ? Nearest(screen, ShapeEdits.Handles(s)) : -1;
        if (vertex >= 0)
        {
            Select(vertex);
            Item("meshEditor.removeVertex", RemoveSelected, Without(vertex) != null);
            if (ActiveShape!.Curve is { } curve) Item(curve[vertex].Corner == true ? "meshEditor.smooth" : "meshEditor.corner", ToggleCorner);
        }
        else if (ItemAt(world) is var item and >= 1)
        {
            SetActive(item);
            Item(Geo.IsHole(item) ? "meshEditor.removeHole" : "meshEditor.removePaint", RemoveActive);
        }
        else return;
        LastMenu = menu;
        menu.Open(this);
    }

    ShapeSpec? Without(int vertex) => ShapeEdits.RemoveVertex(ActiveShape!, vertex, ActiveOpen ? 2 : 3);

    /// <summary>選んだ頂点の、角と滑らかを切り替える</summary>
    public void ToggleCorner()
    {
        if (ActiveShape is { Curve: { } curve } s && SelectedVertex >= 0 && SelectedVertex < curve.Count)
            Edit.Apply(UiText.T("meshEditor.cornerLabel"), model.SetShape(Active, ShapeEdits.ToggleCorner(s, SelectedVertex)));
    }

    /// <summary>選んだ頂点を削除する（少なくなりすぎるなら、何もしない）</summary>
    public void RemoveSelected()
    {
        if (Operating || SelectedVertex < 0 || ActiveShape is not { } s || !ShapeEdits.HasVertices(s) || Without(SelectedVertex) is not { } next) return;
        Edit.Apply(UiText.T("meshEditor.removeVertex"), model.SetShape(Active, next));
        Select(-1);
    }

    /// <summary>編集しているくり抜き・描き込みを削除する</summary>
    public void RemoveActive()
    {
        var g = Geo;
        int active = Active;
        var done = g.IsHole(active) ? Edit.Apply(UiText.T("meshEditor.removeHole"), model.SetHoles(g.Holes.Where((_, i) => i != active - 1)))
            : g.IsPaint(active) ? Edit.Apply(UiText.T("meshEditor.removePaint"), model.RemovePaint(active - g.PaintBase)) : null;
        if (done == null) return;
        (Active, SelectedVertex) = (0, -1);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    // ---------------------------------------------------------------- 追加

    WorldPoint Middle { get { free = false; return Snap(ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2))); } }

    /// <summary>くり抜きを、表示の中央に追加する</summary>
    public void AddHole()
    {
        var square = ShapeEdits.Convert(ShapeEdits.Rect(Middle, 2, 2), ShapeKind.Polygon);
        if (Edit.Apply(UiText.T("meshEditor.addHole"), model.SetHoles(Geo.Holes.Append(square))) != null) SetActive(Geo.Holes.Count);
    }

    /// <summary>描き込みを、一番手前に追加する（表示の中央に配置する）</summary>
    public void AddPaint(string kind, string? stamp = null)
    {
        var c = Middle;
        var color = model.BaseColor;
        static string Hex(float[] v) => MapColor.Hex(v)[..7];
        var darker = Hex(MapColor.Darker(color));
        double width = Bounds.Width / Scale, span = Math.Max(2, Math.Round(Math.Min(width * 0.3, 8) * 4) / 4);
        // 滑らかな丸
        ShapeSpec Round(double rx, double ry) => new()
        {
            Curve = Enumerable.Range(0, 6).Select(i => new CurvePoint { At = new(Math.Round(c.X + rx * Math.Cos(i * Math.PI / 3), 3), Math.Round(c.Y + ry * Math.Sin(i * Math.PI / 3), 3)) }).ToList(),
        };
        static CurvePoint At(double x, double y) => new() { At = new(Math.Round(x, 3), Math.Round(y, 3)) };
        double radius = Math.Max(0.1, Math.Round(width * 0.1 / model.Grid) * model.Grid);
        var q = !model.HasOutline ? new PaintSpec { Kind = "area", Color = model.ColorOptional ? null : darker, Shape = Round(radius, radius) } : kind switch
        {
            "path" => new PaintSpec
            {
                Kind = "path", Width = 1, Color = Hex(color.Select(v => Math.Min(1, v * 1.3f)).ToArray()),
                Points = [At(c.X - span / 2, c.Y), At(c.X - span / 6, c.Y + 0.5), At(c.X + span / 6, c.Y - 0.5), At(c.X + span / 2, c.Y)],
            },
            "scatter" => new PaintSpec { Kind = "scatter", Brush = DefaultBrush(), Density = 1, Size = [0.04, 0.1], Color = darker, Seed = Geo.Paint.Count + 1 },
            "stamp" => new PaintSpec { Kind = "stamp", Stamp = stamp, At = c, Color = darker },
            _ => new PaintSpec { Kind = "area", Color = darker, Shape = Round(span / 4, span / 6) },
        };
        if (Edit.Apply(UiText.T("meshEditor.addPaint"), model.AddPaint(q)) != null) SetActive(Geo.Count - 1);
    }

    /// <summary>新しい散布のブラシ: 組み込みの粒（無ければ、使える最初のブラシ）</summary>
    string? DefaultBrush()
    {
        var brushes = AssetCatalog.List(Edit.Project).Where(e => e.Kind == AssetKind.ScatterBrush).ToList();
        return (brushes.FirstOrDefault(e => Names.Same(e.Pack.Id, BuiltinAssets.Id) && e.Uid == BuiltinAssets.SpeckBrush) ?? brushes.FirstOrDefault())?.Ref;
    }
}
