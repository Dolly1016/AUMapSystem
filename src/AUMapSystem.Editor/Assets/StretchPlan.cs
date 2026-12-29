using System.Globalization;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>
/// 壁のパターンの、引き延ばす範囲（stretch）を決める図。左は本来の高さの画像で、範囲の上端と下端の線をドラッグする。
/// 右は、高さ 2 倍の壁に使ったときの見た目
/// </summary>
public sealed class StretchPlan : Control
{
    const double Pad = 12, Gap = 24, Step = 0.01, Least = 0.01, Tall = 2;
    readonly Bitmap image;
    readonly double usual;
    readonly Action<PatternStretch> commit;
    PatternStretch range;
    /// <summary>掴んでいる線（true は上端）</summary>
    bool? held;

    public PatternStretch Range => range;

    /// <param name="usual">本来の高さ</param>
    public StretchPlan(Bitmap image, PatternStretch range, double usual, Action<PatternStretch> commit)
    {
        (this.image, this.range, this.usual, this.commit) = (image, range, usual, commit);
        (Height, ClipToBounds, Margin) = (250, true, new Thickness(0, 4));
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    /// <summary>1 単位の画面での長さ</summary>
    double Unit => (Bounds.Height - 2 * Pad) / (Tall * usual);
    double Half => (Bounds.Width - 2 * Pad - Gap) / 2;
    double Foot => Bounds.Height - Pad;

    /// <summary>範囲の線の、画面の縦の位置</summary>
    public double LineY(bool top) => Foot - (top ? range.To : range.From) * usual * Unit;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || at.X > Pad + Half + Gap / 2) return;
        double top = Math.Abs(at.Y - LineY(true)), bottom = Math.Abs(at.Y - LineY(false));
        if (Math.Min(top, bottom) <= EditHandles.HitRadius) held = top <= bottom;
        e.Handled = held != null;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (held is not { } top) return;
        double v = Math.Round(Math.Round((Foot - e.GetPosition(this).Y) / (usual * Unit) / Step) * Step, 3);
        range = top ? range with { To = Math.Clamp(v, range.From + Least, 1) } : range with { From = Math.Clamp(v, 0, range.To - Least) };
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (held == null) return;
        held = null;
        InvalidateVisual();
        commit(range);
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(AppTheme.Document, new Rect(Bounds.Size));
        if (Half <= 0) return;
        double w = image.PixelSize.Width, h = image.PixelSize.Height, right = Pad + Half + Gap, across = w / h * usual * Unit;
        Strip(Pad, 0, 1, 0, usual);
        double low = range.From * usual, high = (Tall - (1 - range.To)) * usual;
        Strip(right, 0, range.From, 0, low);
        Strip(right, range.From, range.To, low, high);
        Strip(right, range.To, 1, high, Tall * usual);
        foreach (var (x, y0, y1) in new[] { (Pad, low, range.To * usual), (right, low, high) })
        {
            ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(60, 60, 200, 130)), new Rect(x, Foot - y1 * Unit, Half, (y1 - y0) * Unit));
            foreach (var y in new[] { y0, y1 }) ctx.DrawLine(new Pen(AppTheme.Handle, 2), new Point(x, Foot - y * Unit), new Point(x + Half, Foot - y * Unit));
        }
        foreach (var top in new[] { true, false }) EditHandles.Vertex(ctx, new Point(Pad + Half / 2, LineY(top)), held == top);
        if (held is { } l)
            ctx.DrawText(new FormattedText(PropertySheet.N(l ? range.To : range.From), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, AppTheme.Dim), new Point(Pad + 6, LineY(l) - (l ? 16 : -2)));

        // 画像の from〜to（下からの割合）を、足元からの高さ y0〜y1 に、横に繰り返して描く
        void Strip(double x, double from, double to, double y0, double y1)
        {
            if (to - from < 1e-9) return;
            using var clip = ctx.PushClip(new Rect(x, 0, Half, Bounds.Height));
            var source = new Rect(0, (1 - to) * h, w, (to - from) * h);
            for (int i = 0; i * across < Half; i++)
            {
                double a = Math.Round(x + i * across), b = Math.Round(x + (i + 1) * across);   // 画素にそろえて、継ぎ目を出さない
                ctx.DrawImage(image, source, new Rect(a, Foot - y1 * Unit, b - a, (y1 - y0) * Unit));
            }
        }
    }
}
