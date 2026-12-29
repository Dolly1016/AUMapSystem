using AUMapSystem.Core;
using AUMapSystem.Geometry;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>
/// 描いた線（DrawnCurve）を編集する図。枠が、描く所の全体。点・制御点はドラッグで動かし、中点の丸をドラッグすると点を足す。
/// 点の右クリックで、点を消し、次の点までの線の形を変える。dots なら点だけで、空いた所を押すと点を足す
/// </summary>
public sealed class CurvePlan : Control
{
    const double Pad = 14, Step = 0.005;
    static readonly string[] Kinds = ["line", "bezier", "arc"];

    DrawnCurve curve;
    readonly bool dots;
    readonly double aspect;
    readonly Action<DrawnCurve> commit;
    /// <summary>掴んでいる点か制御点（Handle が null なら点）</summary>
    (int Part, int? Handle)? held;
    int? middle;
    Point pressed;
    Rect view;

    public DrawnCurve Curve => curve;
    /// <summary>最後に開いたメニュー（テスト用）</summary>
    internal ContextMenu? LastMenu { get; private set; }

    public CurvePlan(DrawnCurve curve, bool dots, double aspect, Action<DrawnCurve> commit)
    {
        (this.curve, this.dots, this.aspect, this.commit) = (curve, dots, Math.Clamp(aspect, 0.2, 8), commit);
        (Height, ClipToBounds, Margin) = (150, true, new Thickness(0, 4));
        Fit();
    }

    /// <summary>枠と、はみ出した点が入る範囲</summary>
    void Fit()
    {
        var all = curve.Points.SelectMany(p => (p.Curve?.Bezier ?? []).Append(p.Curve?.Arc ?? p.At).Append(p.At)).Append(new(0, 0)).Append(new(1, 1)).ToList();
        double x0 = all.Min(p => p.X), y0 = all.Min(p => p.Y);
        view = new Rect(x0 * aspect, y0, (all.Max(p => p.X) - x0) * aspect, all.Max(p => p.Y) - y0);
    }

    double Scale => Math.Max(1, Math.Min((Bounds.Width - 2 * Pad) / view.Width, (Bounds.Height - 2 * Pad) / view.Height));
    public Point ToScreen(RoomPoint p) => new(Bounds.Width / 2 + (p.X * aspect - view.Center.X) * Scale, Bounds.Height / 2 - (p.Y - view.Center.Y) * Scale);
    static double Snap(double v) => Math.Round(Math.Round(v / Step) * Step, 4) + 0.0;
    RoomPoint FromScreen(Point p) => new(Snap((view.Center.X + (p.X - Bounds.Width / 2) / Scale) / aspect), Snap(view.Center.Y - (p.Y - Bounds.Height / 2) / Scale));

    // 円弧が、使う所と同じ形に見えるように、幅を掛けた座標で線を作る
    PlacedCurve Placed => new(curve, p => new(p.X * aspect, p.Y), p => new(p.X / aspect, p.Y), 0.002);
    Point Screen(RoomPoint placed) => ToScreen(new(placed.X / aspect, placed.Y));
    RoomPoint Point(Point screen) => FromScreen(screen) is var p ? new(p.X * aspect, p.Y) : default;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        pressed = e.GetPosition(this);
        e.Handled = true;
        int point = EditHandles.Nearest(curve.Points.Select(p => ToScreen(p.At)).ToList(), pressed);
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            if (point >= 0) Menu(point);
            return;
        }
        if (point >= 0) { held = (point, null); return; }
        for (int i = 0; !dots && i < Placed.Parts; i++)
            if (EditHandles.Nearest(Placed.Handles(i).Select(Screen).ToList(), pressed) is >= 0 and var h) { held = (i, h); return; }
        if (!dots) middle = Enumerable.Range(0, Placed.Parts).Where(i => EditHandles.Dist(Screen(Placed.Middle(i)), pressed) <= EditHandles.HitRadius).Select(i => (int?)i).FirstOrDefault();
        else Commit(curve with { Points = [.. curve.Points, new() { At = FromScreen(pressed) }] });
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (middle is { } m && EditHandles.Dist(at, pressed) >= EditHandles.DragStart) { curve = Placed.Split(m); (held, middle) = ((m + 1, null), null); }
        if (held is not var (part, handle)) return;
        curve = handle is { } h ? Placed.MoveHandle(part, h, Point(at)) : Placed.Move(part, Point(at));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        bool moved = held != null && EditHandles.Dist(e.GetPosition(this), pressed) > 1;
        (held, middle) = (null, null);
        if (moved) Commit(curve);
    }

    void Commit(DrawnCurve c) { curve = c; Fit(); InvalidateVisual(); commit(c); }

    void Menu(int i)
    {
        MenuItem Item(string key, bool enabled, Action act)
        {
            var item = new MenuItem { Header = UiText.T(key), IsEnabled = enabled };
            item.Click += (_, _) => act();
            return item;
        }
        var items = new List<MenuItem>();
        if (!dots && i < Placed.Parts)
            foreach (var kind in Kinds) items.Add(Item($"curve.next.{kind}", kind != (curve.Points[i].Curve switch { { Bezier: not null } => "bezier", { Arc: not null } => "arc", _ => "line" }), () => Commit(Placed.Bend(i, kind))));
        if (!dots && i < Placed.Parts) items.Add(Item("curve.point.add", true, () => Commit(Placed.Split(i))));
        items.Add(Item("ceiling.point.remove", PlacedCurve.CanRemove(curve, dots), () => Commit(PlacedCurve.Without(curve, i))));
        LastMenu = new ContextMenu { ItemsSource = items };
        LastMenu.Open(this);
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(AppTheme.Document, new Rect(Bounds.Size));
        ctx.DrawRectangle(AppTheme.Header, new Pen(AppTheme.Dim, 1), new Rect(ToScreen(new(0, 1)), ToScreen(new(1, 0))));
        if (!dots && Placed is { Parts: > 0 } placed)
        {
            var line = placed.Line().Select(Screen).ToList();
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(line[0], curve.Closed == true);
                foreach (var p in line.Skip(1)) g.LineTo(p);
                g.EndFigure(curve.Closed == true);
            }
            ctx.DrawGeometry(curve.Closed == true ? AppTheme.RowSelected : null, new Pen(AppTheme.Handle, 2), shape);
            for (int i = 0; i < placed.Parts; i++)
            {
                var handles = placed.Handles(i).Select(Screen).ToList();
                List<Point> arm = [Screen(placed.At(i)), .. handles, Screen(placed.At(i + 1))];
                if (handles.Count > 0) foreach (var (a, b) in arm.Zip(arm.Skip(1))) ctx.DrawLine(new Pen(AppTheme.Dim, 1, DashStyle.Dash), a, b);
                foreach (var h in handles) ctx.DrawEllipse(AppTheme.Document, new Pen(AppTheme.Handle, 1.5), h, 4.5, 4.5);
                if (handles.Count != 1) EditHandles.Midpoint(ctx, Screen(placed.Middle(i)));
            }
        }
        for (int i = 0; i < curve.Points.Count; i++) EditHandles.Vertex(ctx, ToScreen(curve.Points[i].At), held == (i, null));
    }
}
