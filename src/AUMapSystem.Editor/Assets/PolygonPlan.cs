using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>自由な形の頂点を編集する図。頂点はドラッグで動かす。中点の丸をドラッグすると頂点を足す。右クリックで消す</summary>
public abstract class PolygonPlan : Control
{
    protected const double Step = 0.01;
    const double Pad = 14;
    List<RoomPoint> points;
    readonly Action<List<RoomPoint>> commit;
    /// <summary>掴んでいる頂点</summary>
    int? held;
    int? middle;
    Point pressed;
    /// <summary>画面の範囲（掴んでいる間は動かさない）</summary>
    Rect view;

    public IReadOnlyList<RoomPoint> Points => points;

    protected PolygonPlan(IEnumerable<RoomPoint> points, Action<List<RoomPoint>> commit)
    {
        (this.points, this.commit) = (points.ToList(), commit);
        (Height, ClipToBounds, Margin) = (170, true, new Thickness(0, 4));
    }

    /// <summary>図に入れる範囲（図の座標。下が y の正）</summary>
    protected abstract Rect Fit(IReadOnlyList<RoomPoint> points);
    /// <summary>頂点と図の座標の変換</summary>
    protected abstract Point ToPlan(RoomPoint p);
    protected abstract RoomPoint FromPlan(Point p);
    /// <summary>形の後ろに描く物</summary>
    protected abstract void Backdrop(DrawingContext ctx);

    protected static double Snap(double v) => Math.Round(Math.Round(v / Step) * Step, 3) + 0.0;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); view = Fit(points); }

    double Scale => Math.Min((Bounds.Width - 2 * Pad) / view.Width, (Bounds.Height - 2 * Pad) / view.Height);
    public Point ToScreen(double x, double y) => ToPlan(new(x, y)) is var p ? new(Bounds.Width / 2 + (p.X - view.Center.X) * Scale, Bounds.Height / 2 + (p.Y - view.Center.Y) * Scale) : default;
    RoomPoint FromScreen(Point p) => FromPlan(new(view.Center.X + (p.X - Bounds.Width / 2) / Scale, view.Center.Y + (p.Y - Bounds.Height / 2) / Scale));

    List<Point> Corners => points.Select(p => ToScreen(p.X, p.Y)).ToList();
    List<Point> Middles => Corners.Zip(Corners.Skip(1).Append(Corners[0]), (a, b) => new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2)).ToList();

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        pressed = e.GetPosition(this);
        var vertex = EditHandles.Nearest(Corners, pressed);
        e.Handled = true;
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            if (vertex < 0 || points.Count <= 3) return;
            points.RemoveAt(vertex);
            Commit();
            return;
        }
        if (vertex >= 0) held = vertex;
        else if (EditHandles.Nearest(Middles, pressed) is >= 0 and var m) middle = m;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (middle is { } m && EditHandles.Dist(at, pressed) >= EditHandles.DragStart) { points.Insert(m + 1, FromScreen(at)); (held, middle) = (m + 1, null); }
        if (held is not { } i) return;
        points[i] = FromScreen(at);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        bool moved = held != null && EditHandles.Dist(e.GetPosition(this), pressed) > 1;
        (held, middle) = (null, null);
        if (moved) Commit(); else InvalidateVisual();
    }

    void Commit() { view = Fit(points); InvalidateVisual(); commit(points.ToList()); }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(AppTheme.Document, new Rect(Bounds.Size));
        Backdrop(ctx);
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(Corners[0], true);
            foreach (var c in Corners.Skip(1)) g.LineTo(c);
            g.EndFigure(true);
        }
        ctx.DrawGeometry(AppTheme.RowSelected, new Pen(AppTheme.Handle, 2), shape);
        foreach (var m in Middles) EditHandles.Midpoint(ctx, m);
        for (int i = 0; i < points.Count; i++) EditHandles.Vertex(ctx, Corners[i], held == i);
        if (held is { } h)
            ctx.DrawText(new FormattedText(PropertySheet.P(points[h].X, points[h].Y), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, AppTheme.Dim), new Point(6, Bounds.Height - 18));
    }
}

/// <summary>柱を上から見た形（shape.polygon）の図。上の帯が壁で、下へ行くほど壁から張り出す</summary>
public sealed class PillarPlan(IEnumerable<RoomPoint> points, Action<List<RoomPoint>> commit) : PolygonPlan(points, commit)
{
    /// <summary>壁の線（y = 0）と形が入る範囲</summary>
    protected override Rect Fit(IReadOnlyList<RoomPoint> points)
    {
        double x0 = points.Min(p => p.X), x1 = points.Max(p => p.X), y0 = Math.Min(-0.08, points.Min(p => p.Y)), y1 = Math.Max(0.1, points.Max(p => p.Y)), m = Math.Max(0.04, (x1 - x0) * 0.12);
        return new Rect(x0 - m, y0 - 0.02, x1 - x0 + 2 * m, y1 - y0 + 0.02 + m);
    }

    protected override Point ToPlan(RoomPoint p) => new(p.X, p.Y);
    protected override RoomPoint FromPlan(Point p) => new(Snap(p.X), Snap(p.Y));

    protected override void Backdrop(DrawingContext ctx)
    {
        double wall = ToScreen(0, 0).Y;
        ctx.FillRectangle(AppTheme.Header, new Rect(0, 0, Bounds.Width, Math.Max(0, wall)));
        ctx.DrawLine(new Pen(AppTheme.Dim, 1), new Point(0, wall), new Point(Bounds.Width, wall));
    }
}

/// <summary>窓の形（shape）の図。頂点は幅と高さに対する割合で、枠が窓の幅と高さ</summary>
public sealed class WindowPlan(IEnumerable<RoomPoint> points, double width, double height, Action<List<RoomPoint>> commit) : PolygonPlan(points, commit)
{
    protected override Rect Fit(IReadOnlyList<RoomPoint> points) => new(0, -height, width, height);
    protected override Point ToPlan(RoomPoint p) => new(p.X * width, -p.Y * height);
    protected override RoomPoint FromPlan(Point p) => new(Snap(Math.Clamp(p.X / width, 0, 1)), Snap(Math.Clamp(-p.Y / height, 0, 1)));
    protected override void Backdrop(DrawingContext ctx) => ctx.DrawRectangle(AppTheme.Header, new Pen(AppTheme.Dim, 1), new Rect(ToScreen(0, 1), ToScreen(1, 0)));
}
