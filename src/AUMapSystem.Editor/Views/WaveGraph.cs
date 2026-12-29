using System.Globalization;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>動きの項目の、時刻と値のグラフの土台。下が時刻、左が値</summary>
public abstract class GraphView : Control
{
    protected const double Left = 40, Right = 8, Top = 8, Bottom = 18;
    static readonly IPen Grid = new Pen(AppTheme.Dim, 0.5, DashStyle.Dash), Line = new Pen(AppTheme.Accent, 1.5);

    protected GraphView(double height) => (Height, ClipToBounds, Margin) = (height, true, new Thickness(0, 4));

    protected (double Low, double High) Values { get; set; }
    protected Rect Area => new(Left, Top, Math.Max(1, Bounds.Width - Left - Right), Math.Max(1, Bounds.Height - Top - Bottom));
    /// <summary>時刻の割合（0〜1）と値の、画面の位置</summary>
    public Point ToScreen(double at, double value) => new(Area.X + at * Area.Width, Area.Bottom - (value - Values.Low) / (Values.High - Values.Low) * Area.Height);

    /// <summary>値が上下の端に付かない範囲</summary>
    protected static (double, double) Around(IEnumerable<double> values)
    {
        var all = values.ToList();
        double low = all.Min(), high = all.Max(), margin = high - low < 1e-6 ? Math.Max(0.05, Math.Abs(high) * 0.2) : (high - low) * 0.1;
        return (low - margin, high + margin);
    }

    /// <summary>グラフの線。1 周して戻る角度（breaks）は、戻る所で線を切る</summary>
    protected void DrawLine(DrawingContext ctx, Func<double, double> value, double seconds, bool breaks)
    {
        ctx.FillRectangle(AppTheme.Document, new Rect(Bounds.Size));
        double high = Values.High - (Values.High - Values.Low) / 12, low = Values.Low + (Values.High - Values.Low) / 12;
        foreach (var v in new[] { high, low })
        {
            ctx.DrawLine(Grid, new(Area.X, ToScreen(0, v).Y), new(Area.Right, ToScreen(0, v).Y));
            var t = Text(PropertySheet.N(Math.Round(v, 3)));
            ctx.DrawText(t, new Point(Left - t.Width - 4, ToScreen(0, v).Y - t.Height / 2));
        }
        ctx.DrawText(Text("0"), new Point(Area.X, Area.Bottom + 2));
        var end = Text(UiText.T("animation.seconds", new { n = PropertySheet.N(seconds) }));
        ctx.DrawText(end, new Point(Area.Right - end.Width, Area.Bottom + 2));
        int n = (int)Math.Clamp(Area.Width, 50, 1200);
        Point? before = null;
        double last = 0;
        for (int i = 0; i <= n; i++)
        {
            double v = value(i / (double)n);
            var at = ToScreen(i / (double)n, v);
            if (before is { } b && !(breaks && Math.Abs(v - last) > 180)) ctx.DrawLine(Line, b, at);
            (before, last) = (at, v);
        }
    }

    protected static FormattedText Text(string text) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 10, AppTheme.Dim);
}

/// <summary>波形を足し合わせた値の、1 回りのグラフ。clock を渡すと、今の時刻を縦の線で示す</summary>
public sealed class WaveGraph : GraphView
{
    readonly MotionWave[] waves;
    readonly AnimationChannel channel;
    readonly double loop;
    readonly MotionClock? clock;
    readonly AnimationTimer? timer;

    public WaveGraph(IReadOnlyList<AnimationWave> list, AnimationChannel channel, MotionClock? clock) : base(84)
    {
        (this.channel, this.clock) = (channel, clock);
        waves = list.Select(w => w.Motion()).ToArray();
        loop = AnimationChannel.Loop(list);
        Values = Around(Enumerable.Range(0, 801).Select(i => Value(i / 800.0)));
        if (clock != null) timer = new AnimationTimer(InvalidateVisual);
    }

    /// <summary>1 回りの秒数</summary>
    public double Loop => loop;
    /// <summary>1 回りの中の割合での値。始まりは、波形の終わりにならないように、わずかに内側を見る</summary>
    public double Value(double at) => MotionWave.Sum(waves, Math.Min(at, 1 - 1e-9) * loop);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); if (timer != null) timer.Running = true; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); if (timer != null) timer.Running = false; }

    public override void Render(DrawingContext ctx)
    {
        DrawLine(ctx, Value, loop, channel.Turns);
        if (clock == null) return;
        double at = (AnimationTimer.Now + clock.Shift) % loop / loop, x = ToScreen(at, 0).X;
        ctx.DrawLine(new Pen(AppTheme.Dim, 1), new(x, Area.Y), new(x, Area.Bottom));
        ctx.DrawEllipse(AppTheme.Accent, null, ToScreen(at, Value(at)), 3, 3);
    }
}

/// <summary>
/// 自由定義の波形を、点で決める図（横は 1 周期）。点をドラッグで動かし、点の無い所を押すと点を足し、右クリックで点を消す（2 点より少なくはしない）
/// </summary>
public sealed class WavePointsPlan : GraphView
{
    const double TimeStep = 0.01;
    readonly AnimationWave wave;
    readonly AnimationChannel channel;
    readonly Action<List<List<double>>> commit;
    List<List<double>> points;
    int held = -1;

    public IReadOnlyList<List<double>> Points => points;

    public WavePointsPlan(AnimationWave wave, AnimationChannel channel, Action<List<List<double>>> commit) : base(150)
    {
        (this.wave, this.channel, this.commit) = (wave, channel, commit);
        points = (wave.Points ?? []).Select(p => p.ToList()).ToList();
        Values = Around(points.Select(p => p[1]).Append((points[0][1] + 360 * (wave.Turns ?? 0))));
    }

    AnimationWave Now => wave with { Points = points, Phase = null };

    /// <summary>値の刻み: 見えている範囲の 1/100 くらいの、切りのよい数</summary>
    double ValueStep
    {
        get
        {
            double raw = (Values.High - Values.Low) / 100, unit = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            return raw / unit < 2 ? unit : raw / unit < 5 ? 2 * unit : 5 * unit;
        }
    }

    List<double> At(Point p, int index)
    {
        double lo = index > 0 ? points[index - 1][0] : 0, hi = index + 1 < points.Count ? points[index + 1][0] : 1;
        double at = Math.Clamp(Math.Round((p.X - Area.X) / Area.Width / TimeStep) * TimeStep, lo, hi);
        double value = Values.Low + (Area.Bottom - p.Y) / Area.Height * (Values.High - Values.Low);
        return [Math.Round(at, 4), Math.Round(Math.Clamp(Math.Round(value / ValueStep) * ValueStep, channel.Min, channel.Max), 6) + 0.0];
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        e.Handled = true;
        int near = EditHandles.Nearest(points.Select(p => ToScreen(p[0], p[1])).ToList(), at);
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            if (near < 0 || points.Count <= 2) return;
            points.RemoveAt(near);
            commit(points);
            return;
        }
        if (near < 0)
        {
            if (points.Count >= ObjectAnimation.MaxPoints) return;
            double t = (at.X - Area.X) / Area.Width;
            near = points.FindLastIndex(p => p[0] <= t) + 1;
            points.Insert(near, [Math.Clamp(t, 0, 1), 0]);
            points[near] = At(at, near);
        }
        held = near;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (held < 0) return;
        points[held] = At(e.GetPosition(this), held);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (held < 0) return;
        held = -1;
        commit(points);
    }

    public override void Render(DrawingContext ctx)
    {
        var motion = Now.Motion();
        double period = wave.Period ?? 1;
        DrawLine(ctx, x => motion.At(Math.Min(x, 1 - 1e-9) * period), period, false);
        for (int i = 0; i < points.Count; i++) EditHandles.Vertex(ctx, ToScreen(points[i][0], points[i][1]), i == held);
        if (held < 0) return;
        var text = Text(UiText.T("animation.point", new { at = PropertySheet.N(points[held][0] * period), value = PropertySheet.N(points[held][1]) }));
        ctx.DrawText(text, new Point(Area.Center.X - text.Width / 2, Area.Bottom + 2));
    }
}
