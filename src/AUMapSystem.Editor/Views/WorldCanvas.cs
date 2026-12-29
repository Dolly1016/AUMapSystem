using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;
using Point = Avalonia.Point;

namespace AUMapSystem.Editor;

/// <summary>
/// ワールド座標（y が上）の物を描く画面の土台。
///   ホイール      カーソルの所を中心に拡大縮小
///   中ドラッグ    移動。右ドラッグも移動で、右を動かさずに離すと右クリック（OnRightClick）
///   左            OnLeftPress / OnDrag / OnLeftRelease（派生で使う）
/// </summary>
public abstract class WorldCanvas : Control
{
    protected double Scale = 40;
    protected Point Center;
    Point? _pan; Point _panCenter; Point _rightDown; bool _rightMoved;
    protected bool Dragging { get; private set; }

    /// <summary>カーソルの所（ワールド座標）。ステータスバーに出す</summary>
    public event Action<WorldPoint>? CursorMoved;
    /// <summary>表示（中心・拡大）が変わった</summary>
    public event Action? ViewChanged;

    /// <summary>画面の中央のワールド座標と、1 ワールド単位あたりの画素</summary>
    public (WorldPoint Center, double Scale) View => (new WorldPoint(Center.X, Center.Y), Scale);

    protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); ViewChanged?.Invoke(); }

    protected WorldCanvas() { ClipToBounds = true; Focusable = true; }

    public Point ToScreen(double x, double y) => new((x - Center.X) * Scale + Bounds.Width / 2, -(y - Center.Y) * Scale + Bounds.Height / 2);
    public Point ToScreen(Coordinate c) => ToScreen(c.X, c.Y);
    public WorldPoint ToWorld(Point p) => new((p.X - Bounds.Width / 2) / Scale + Center.X, -(p.Y - Bounds.Height / 2) / Scale + Center.Y);

    /// <summary>ワールドの矩形が全部見えるようにする</summary>
    public void Fit(double minx, double miny, double maxx, double maxy)
    {
        Center = new((minx + maxx) / 2, (miny + maxy) / 2);
        if (Bounds.Width > 0 && maxx > minx && maxy > miny)
            Scale = Math.Min(Bounds.Width / (maxx - minx) * 0.92, Bounds.Height / (maxy - miny) * 0.92);
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    /// <summary>形（多角形・穴）を画面の図形にする</summary>
    protected StreamGeometry Geometry(G g)
    {
        var sg = new StreamGeometry();
        using var c = sg.Open();
        c.SetFillRule(FillRule.EvenOdd);
        void Ring(Coordinate[] cs)
        {
            if (cs.Length < 3) return;
            c.BeginFigure(ToScreen(cs[0]), true);
            foreach (var q in cs.Skip(1)) c.LineTo(ToScreen(q));
            c.EndFigure(true);
        }
        for (int i = 0; i < g.NumGeometries; i++)
            if (g.GetGeometryN(i) is Polygon poly)
            {
                Ring(poly.ExteriorRing.Coordinates);
                foreach (var h in poly.InteriorRings) Ring(h.Coordinates);
            }
        return sg;
    }

    /// <summary>ビューの中の太字の文字</summary>
    protected static readonly Typeface NameFace = new("Yu Gothic UI", FontStyle.Normal, FontWeight.Bold);

    protected static void Text(DrawingContext ctx, string text, Point center, double size, IBrush color, bool bold = false, bool outline = true)
    {
        var ft = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Yu Gothic UI", FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, color);
        var at = new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2);
        if (outline)
        {
            var back = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Yu Gothic UI", FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, Brushes.Black);
            foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) }) ctx.DrawText(back, at + new Point(dx, dy));
        }
        ctx.DrawText(ft, at);
    }

    protected virtual void OnLeftPress(Point screen, WorldPoint world, KeyModifiers mods) { }
    protected virtual void OnDrag(Point screen, WorldPoint world, KeyModifiers mods) { }
    /// <summary>ドラッグで通った所（前の知らせから今まで。最後が今のカーソルの所）。途中の点が要らなければ、OnDrag だけを使う</summary>
    protected virtual void OnDragThrough(IReadOnlyList<Point> points, KeyModifiers mods) => OnDrag(points[^1], ToWorld(points[^1]), mods);
    protected virtual void OnLeftRelease(Point screen, WorldPoint world) { }
    protected virtual void OnRightClick(Point screen, WorldPoint world) { }
    protected virtual void OnHover(Point screen, WorldPoint world) { }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        var pt = e.GetCurrentPoint(this);
        if (pt.Properties.IsMiddleButtonPressed || pt.Properties.IsRightButtonPressed)
        {
            _pan = pt.Position; _panCenter = Center;
            _rightDown = pt.Position; _rightMoved = !pt.Properties.IsRightButtonPressed;
            e.Pointer.Capture(this);
            return;
        }
        if (pt.Properties.IsLeftButtonPressed)
        {
            Dragging = true;
            e.Pointer.Capture(this);
            OnLeftPress(pt.Position, ToWorld(pt.Position), e.KeyModifiers);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        var w = ToWorld(p);
        CursorMoved?.Invoke(w);
        if (_pan is { } d)
        {
            if (Math.Abs(p.X - _rightDown.X) + Math.Abs(p.Y - _rightDown.Y) > 4) _rightMoved = true;
            if (_rightMoved)
            {
                Center = new(_panCenter.X - (p.X - d.X) / Scale, _panCenter.Y + (p.Y - d.Y) / Scale);
                InvalidateVisual();
                ViewChanged?.Invoke();
            }
            return;
        }
        if (Dragging)
        {
            var points = e.GetIntermediatePoints(this).Select(q => q.Position).ToList();
            if (points.Count == 0 || points[^1] != p) points.Add(p);
            OnDragThrough(points, e.KeyModifiers);
        }
        else OnHover(p, w);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var p = e.GetPosition(this);
        e.Pointer.Capture(null);
        if (_pan != null)
        {
            _pan = null;
            if (!_rightMoved && e.InitialPressMouseButton == MouseButton.Right) OnRightClick(p, ToWorld(p));
            return;
        }
        if (Dragging) { Dragging = false; OnLeftRelease(p, ToWorld(p)); }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var p = e.GetPosition(this);
        var before = ToWorld(p);
        Scale = Math.Clamp(Scale * (e.Delta.Y > 0 ? 1.2 : 1 / 1.2), 2, 2000);
        var after = ToWorld(p);
        Center = new(Center.X + before.X - after.X, Center.Y + before.Y - after.Y);
        InvalidateVisual();
        ViewChanged?.Invoke();
        e.Handled = true;
    }
}
