using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>
/// 手本の画像にある細部: 縁に沿う影と明るい線、短い傷、角のへこみ、画面に映る光。量は Pen.Detail（0〜1）で決まり、0 なら描かない。
/// 乱数は Pen.Wear だけを使うので、量を変えても、線のずれ方は変わらない
/// </summary>
static class Details
{
    /// <summary>形の縁に沿う帯: 形から、(dx, dy) だけずらした同じ形を引いた残り</summary>
    public static void Rim(Pen pen, SKPath shape, float dx, float dy, SKColor color)
    {
        using var moved = new SKPath(shape);
        moved.Transform(SKMatrix.CreateTranslation(dx, dy));
        using var rest = shape.Op(moved, SKPathOp.Difference);
        pen.Fill(rest, color);
    }

    static SKColor Dark(float k) => new(0, 0, 0, (byte)Math.Clamp(k * 255, 0, 255));
    static SKColor Light(float k) => new(255, 255, 255, (byte)Math.Clamp(k * 255, 0, 255));

    /// <summary>箱の面: 上に 2 段の影、右と下に薄い影、左の内側に明るい線。大きい面には、傷とへこみ</summary>
    public static void Face(Pen pen, SKPath inner)
    {
        float k = pen.Fine;
        var r = inner.TightBounds;
        float small = Math.Min(r.Width, r.Height);
        if (k <= 0 || small < 8) return;
        // 大きい画像ほど、縁の影も太い
        float unit = Math.Clamp(small / 34, 0.7f, 1.6f);
        pen.Inside(inner, () =>
        {
            Rim(pen, inner, 0, 1 + 1.3f * unit, Dark(0.34f * k));
            Rim(pen, inner, 0, -0.9f * unit, Dark(0.36f * k));
            Rim(pen, inner, -0.9f * unit, 0, Dark(0.3f * k));
            Rim(pen, inner, 0.7f * unit, 0, Dark(0.22f * k));
            if (small >= 26) Highlight(pen, r, unit, k);
            Scratches(pen, r, Count(pen, r, k));
        });
    }

    /// <summary>左と下の縁の、とぎれた明るい線</summary>
    static void Highlight(Pen pen, SKRect r, float unit, float k)
    {
        float x = r.Left + 1.6f * unit, y = r.Bottom - 1.9f * unit;
        float Any() => pen.Wear.NextSingle();
        Line(pen, new(x, r.Top + r.Height * (0.2f + 0.15f * Any())), new(x, r.Bottom - r.Height * (0.3f + 0.3f * Any())), Light(0.34f * k), 0.9f * unit, 0.3f);
        Line(pen, new(r.Left + r.Width * (0.08f + 0.1f * Any()), y), new(r.Left + r.Width * (0.4f + 0.3f * Any()), y), Light(0.3f * k), 0.9f * unit, 0.3f);
    }

    static int Count(Pen pen, SKRect r, float k)
    {
        float n = r.Width * r.Height * k / 650;
        return (int)Math.Min(MathF.Floor(n) + (pen.Wear.NextSingle() < n % 1 ? 1 : 0), 14);
    }

    /// <summary>傷: 斜めの短い線を 1〜3 本ずつ。暗い線の脇に明るい線を添えて、彫れたように見せる。縁に寄せて置く</summary>
    public static void Scratches(Pen pen, SKRect r, int count, SKColor? color = null)
    {
        float Any(float from, float to) => from + (to - from) * pen.Wear.NextSingle();
        float size = Math.Clamp(Math.Min(r.Width, r.Height) * 0.1f, 2, 6);
        for (int i = 0; i < count; i++)
        {
            // 0〜1 の一方を端に寄せる
            float u = Any(0.05f, 0.95f), v = pen.Wear.Next(2) == 0 ? Any(0.06f, 0.24f) : Any(0.76f, 0.94f);
            if (pen.Wear.Next(2) == 0) (u, v) = (v, u);
            var at = new SKPoint(r.Left + u * r.Width, r.Top + v * r.Height);
            float angle = Any(-0.9f, -0.5f) + (pen.Wear.Next(5) == 0 ? 1.5f : 0);
            var way = new SKPoint(MathF.Cos(angle), MathF.Sin(angle));
            if (pen.Wear.Next(4) == 0) { Dent(pen, at, size * 0.45f); continue; }
            for (int j = pen.Wear.Next(1, 4); j > 0; j--)
            {
                float half = size * Any(0.35f, 0.8f);
                SKPoint a = new(at.X - way.X * half, at.Y - way.Y * half), b = new(at.X + way.X * half, at.Y + way.Y * half);
                Line(pen, a, b, color ?? Dark(0.3f), Any(0.6f, 0.95f), 0.5f);
                Line(pen, new(a.X + 0.7f, a.Y + 0.7f), new(b.X + 0.7f, b.Y + 0.7f), Light(0.14f), 0.6f, 0.5f);
                at.Offset(size * Any(0.25f, 0.5f), size * Any(0.1f, 0.35f));
            }
        }
    }

    static void Dent(Pen pen, SKPoint at, float size)
    {
        using var dent = new SKPath();
        dent.AddOval(new SKRect(at.X - size, at.Y - size * 0.55f, at.X + size, at.Y + size * 0.55f));
        pen.Fill(dent, Dark(0.17f));
        Rim(pen, dent, 0, -0.6f, Light(0.2f));
    }

    /// <summary>画面の枠: 上と左は暗く、下と右の外側に明るい線（面から浮いて見える）</summary>
    public static void Bezel(Pen pen, SKPath outer, float bezel)
    {
        float k = pen.Fine;
        if (k <= 0) return;
        using var lit = new SKPath(outer);
        lit.Transform(SKMatrix.CreateTranslation(0.5f, 0.8f));
        pen.Fill(lit, Light(0.3f * k));
        using var shade = new SKPath(outer);
        shade.Transform(SKMatrix.CreateTranslation(-0.4f, -0.8f));
        pen.Fill(shade, Dark(0.4f * k));
    }

    /// <summary>画面に斜めに映る光と、上の縁の影</summary>
    public static void Glare(Pen pen, SKPath inner, float strength = 1)
    {
        float k = pen.Fine * strength;
        var r = inner.TightBounds;
        if (k <= 0 || Math.Min(r.Width, r.Height) < 20) return;
        pen.Inside(inner, () =>
        {
            foreach (var (from, to) in new[] { (0.52f, 0.74f), (0.8f, 0.86f) })
            {
                using var stripe = new SKPath();
                float slant = r.Height * 0.3f, x0 = r.Left + r.Width * from, x1 = r.Left + r.Width * to;
                stripe.AddPoly([new(x0 + slant, r.Top), new(x1 + slant, r.Top), new(x1 - slant, r.Bottom), new(x0 - slant, r.Bottom)], true);
                pen.Fill(stripe, Light(0.1f * k));
            }
            Rim(pen, inner, 0, 1.1f, Dark(0.4f * k));
        });
    }

    /// <summary>継ぎ目: 暗い線と、そのすぐ下（右）の明るい線</summary>
    public static void Seam(Pen pen, SKPoint a, SKPoint b, SKColor dark, float width)
    {
        bool across = Math.Abs(b.X - a.X) > Math.Abs(b.Y - a.Y);
        float by = width * 0.5f + 0.4f;
        Line(pen, across ? new(a.X, a.Y + by) : new(a.X + by, a.Y), across ? new(b.X, b.Y + by) : new(b.X + by, b.Y), Light(0.25f), 0.8f, 0);
        Line(pen, a, b, dark, width, 0);
    }

    static void Line(Pen pen, SKPoint a, SKPoint b, SKColor color, float width, float taper)
    {
        using var line = new SKPath();
        line.MoveTo(a);
        line.LineTo(b);
        float slip = pen.Slip;
        pen.Slip = 0;   // 細部の線は、ここで位置を決めている
        pen.Stroke(line, color, width, taper);
        pen.Slip = slip;
    }
}
