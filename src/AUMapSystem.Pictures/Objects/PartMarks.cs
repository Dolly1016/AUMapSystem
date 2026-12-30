using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>場所を四角で決める部品。on を書けば、面の上の割合で置き、面の傾きに合わせて傾く</summary>
public abstract record AreaMark : Mark
{
    /// <summary>[左, 上, 横, 縦]。on を書いたときは、面に対する割合</summary>
    public double[] Area { get; init; } = [0.15, 0.15, 0.7, 0.7];

    internal sealed override void Draw(SKCanvas canvas, Face face, Brush brush)
    {
        if (Area is not [var x, var y, > 0 and var w, > 0 and var h]) throw new DrawException("area は [左, 上, 横, 縦] です");
        SKPoint At(SKPoint p)
        {
            var q = new SKPoint((float)(x + p.X * w), (float)(y + p.Y * h));
            return On == null ? face.Moved(q) : face.At(q);
        }
        Draw(canvas, face, brush, new Plot(At, brush));
    }

    private protected abstract void Draw(SKCanvas canvas, Face face, Brush brush, Plot plot);
}

/// <summary>部品を置く四角。中の位置は、左上が 0、右下が 1</summary>
sealed class Plot(Func<SKPoint, SKPoint> at, Brush brush)
{
    public float Wide => SKPoint.Distance(at(new(0, 0.5f)), at(new(1, 0.5f)));
    public float Tall => SKPoint.Distance(at(new(0.5f, 0)), at(new(0.5f, 1)));
    public SKPoint At(float x, float y) => at(new(x, y));
    public SKPath Path(SKPath source) => Curve.Mapped(source, at);

    /// <summary>角の丸みが、少しずつ違う四角</summary>
    /// <param name="corner">角の丸み（画素）</param>
    public SKPath Box(float left, float top, float right, float bottom, float corner)
    {
        float rx = corner / Math.Max(Wide, 1), ry = corner / Math.Max(Tall, 1);
        using var box = new SKPath();
        float[] k = [brush.Any(0.6f, 1.4f), brush.Any(0.6f, 1.4f), brush.Any(0.6f, 1.4f), brush.Any(0.6f, 1.4f)];
        box.MoveTo(left + rx * k[0], top);
        box.LineTo(right - rx * k[1], top);
        box.QuadTo(right, top, right, top + ry * k[1]);
        box.LineTo(right, bottom - ry * k[2]);
        box.QuadTo(right, bottom, right - rx * k[2], bottom);
        box.LineTo(left + rx * k[3], bottom);
        box.QuadTo(left, bottom, left, bottom - ry * k[3]);
        box.LineTo(left, top + ry * k[0]);
        box.QuadTo(left, top, left + rx * k[0], top);
        box.Close();
        return Path(box);
    }

    public SKPath Line(params SKPoint[] points)
    {
        var line = new SKPath();
        line.AddPoly([.. points.Select(at)], false);
        return line;
    }
}

/// <summary>画面。暗い枠・光の反射・映っている物まで描く</summary>
public sealed record ScreenMark : AreaMark
{
    /// <summary>映っている物: glare（斜めの反射だけ）・text（走り書きの文字）・wave（波形）・none</summary>
    public string Show { get; init; } = "glare";
    /// <summary>角の丸み（画素）</summary>
    public double Corner { get; init; } = 2;

    private protected override void Draw(SKCanvas canvas, Face face, Brush brush, Plot plot)
    {
        var color = ColorOr(new SKColor(0x3E, 0x9F, 0xC4));
        var ink = Tones.Ink(face.Color);
        using var shape = plot.Box(0, 0, 1, 1, (float)Corner);
        brush.Fill(shape, color);
        canvas.Save();
        canvas.ClipPath(shape, SKClipOperation.Intersect, true);
        using (var top = plot.Box(-0.1f, -0.1f, 1.1f, Math.Min(0.2f, 3.4f / plot.Tall), 0)) brush.Fill(top, Tones.Shade(color));
        float pen = Math.Clamp(plot.Tall * 0.07f, 1.2f, 2.4f);
        switch (Show)
        {
            case "glare": Glare(brush, plot, Tones.Lerp(color, SKColors.White, 0.6f)); break;
            case "text": Glare(brush, plot, Tones.Lerp(color, SKColors.White, 0.16f)); Text(brush, plot, Tones.Lerp(color, SKColors.White, 0.72f), 0.12f, 0.2f, 0.9f, 0.86f); break;
            case "wave":
                Glare(brush, plot, Tones.Lerp(color, SKColors.White, 0.16f));
                float[] ys = [0.55f, 0.55f, 0.25f, 0.82f, 0.4f, 0.58f, 0.55f];
                using (var wave = plot.Line([.. ys.Select((y, i) => new SKPoint(0.06f + i * 0.146f + brush.Any(-0.02f, 0.02f), y + (i is > 0 and < 6 ? brush.Any(-0.07f, 0.07f) : 0)))])) brush.Trace(wave, pen, Tones.Lerp(color, SKColors.White, 0.75f));
                break;
            case "none": break;
            default: throw new DrawException("show は glare・text・wave・none のどれかです");
        }
        canvas.Restore();
        brush.Outline(shape, 2.2f, ink);
    }

    static void Glare(Brush brush, Plot plot, SKColor color)
    {
        float lean = Math.Min(0.4f, 0.45f * plot.Tall / plot.Wide), x = brush.Any(0.12f, 0.3f), wide = brush.Any(0.16f, 0.24f);
        foreach (var (from, w) in new[] { (x, wide), (x + wide * 1.55f, wide * 0.4f) })
        {
            using var band = plot.Line(new(from + lean, -0.05f), new(from + lean + w, -0.05f), new(from + w, 1.05f), new(from, 1.05f));
            band.Close();
            brush.Fill(band, color);
        }
    }

    /// <summary>読めない、走り書きの文字</summary>
    internal static void Text(Brush brush, Plot plot, SKColor color, float left, float top, float right, float bottom)
    {
        float size = Math.Clamp(plot.Tall * (bottom - top) * 0.4f, 2.6f, 5), step = size * 1.7f / plot.Tall, high = size / plot.Tall, letter = size * 0.75f / plot.Wide;
        int rows = Math.Max(1, (int)((bottom - top + step - high) / step));
        float first = top + (bottom - top - (rows * step - (step - high))) / 2;
        for (int r = 0; r < rows; r++)
            for (float x = left, end = r == rows - 1 && rows > 1 ? left + (right - left) * brush.Any(0.4f, 0.8f) : right; x + letter * 0.7f < end; x += letter * (brush.Chance(0.2f) ? 2.2f : 1.25f))
            {
                float y = first + r * step, x1 = x + letter * 0.7f, mid = y + high * brush.Any(0.35f, 0.65f);
                SKPoint[] glyph = ((int)brush.Any(0, 4.99f)) switch
                {
                    0 => [new(x, y), new(x, y + high), new(x1, y + high)],
                    1 => [new(x, y), new(x1, y), new(x1, y + high)],
                    2 => [new(x1, y), new(x, y), new(x, y + high), new(x1, y + high)],
                    3 => [new(x, y + high), new(x, y), new(x1, mid), new(x1, y + high)],
                    _ => [new(x, mid), new(x1, mid)],
                };
                using var line = plot.Line(glyph);
                brush.Trace(line, Math.Clamp(size * 0.26f, 0.9f, 1.4f), color);
            }
    }
}

/// <summary>四隅のねじ</summary>
public sealed record BoltsMark : AreaMark
{
    /// <summary>大きさ（画素）</summary>
    public double Size { get; init; } = 2.6;

    private protected override void Draw(SKCanvas canvas, Face face, Brush brush, Plot plot)
    {
        foreach (var (x, y) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
        {
            var at = plot.At(x, y);
            brush.Blot(at, (float)Size, ColorOr(Tones.Seam(face.Color)));
            brush.Blot(new(at.X - (float)Size * 0.2f, at.Y - (float)Size * 0.22f), (float)Size * 0.4f, Tones.Sheen(face.Color));
        }
    }
}

/// <summary>通気口。横に長い穴が並ぶ</summary>
public sealed record VentsMark : AreaMark
{
    /// <summary>穴の数</summary>
    public int Count { get; init; } = 3;

    private protected override void Draw(SKCanvas canvas, Face face, Brush brush, Plot plot)
    {
        if (Count is < 1 or > 20) throw new DrawException("count は 1〜20 です");
        float step = 1f / Count, thick = step * 0.5f;
        for (int i = 0; i < Count; i++)
        {
            float y = i * step + (step - thick) / 2;
            using var hole = plot.Box(0, y, 1, y + thick, plot.Tall * thick * 0.45f);
            brush.Fill(hole, ColorOr(Tones.Ink(face.Color)));
            using var rim = plot.Line(new(0.06f, y + thick + 0.8f / plot.Tall), new(brush.Any(0.8f, 0.95f), y + thick + 0.8f / plot.Tall));
            brush.Trace(rim, 1, Tones.Sheen(face.Color));
        }
    }
}

/// <summary>ボタン。縦横に並べる</summary>
public sealed record ButtonsMark : AreaMark
{
    /// <summary>横の数</summary>
    public int Columns { get; init; } = 3;
    /// <summary>縦の数</summary>
    public int Rows { get; init; } = 2;
    /// <summary>ボタンの色。左上から順に使い、足りなければ繰り返す</summary>
    public List<string>? Colors { get; init; }
    /// <summary>丸いボタンにする</summary>
    public bool Round { get; init; }

    private protected override void Draw(SKCanvas canvas, Face face, Brush brush, Plot plot)
    {
        if (Columns is < 1 or > 20 || Rows is < 1 or > 20) throw new DrawException("columns と rows は 1〜20 です");
        float w = 1f / Columns, h = 1f / Rows, side = Math.Min(plot.Wide * w, plot.Tall * h);
        for (int i = 0; i < Columns * Rows; i++)
        {
            var color = Colors is { Count: > 0 } ? Palette.Get(Colors[i % Colors.Count]) : ColorOr(Tones.Sheen(face.Color));
            float x = i % Columns * w, y = i / Columns * h, dx = Round ? (1 - side * 0.72f / (plot.Wide * w)) / 2 : 0.14f, dy = Round ? (1 - side * 0.72f / (plot.Tall * h)) / 2 : 0.14f;
            using var key = plot.Box(x + w * dx, y + h * dy, x + w * (1 - dx), y + h * (1 - dy), Round ? side * 0.36f : side * 0.14f);
            brush.Fill(key, color);
            canvas.Save();
            canvas.ClipPath(key, SKClipOperation.Intersect, true);
            using (var low = plot.Box(x, y + h * 0.66f, x + w, y + h, 0)) brush.Fill(low, Tones.Shade(color));
            canvas.Restore();
            if (side > 6) brush.Blot(plot.At(x + w * 0.38f, y + h * 0.34f), side * 0.13f, Tones.Lerp(color, SKColors.White, 0.7f));
            brush.Outline(key, Math.Clamp(side * 0.16f, 1.1f, 2), Tones.Ink(face.Color));
        }
    }
}

/// <summary>貼った紙や印刷。走り書きの文字か記号が入る</summary>
public sealed record LabelMark : AreaMark
{
    /// <summary>記号の名前（aumap-draw list で出る物）。省略すると、走り書きの文字</summary>
    public string? Symbol { get; init; }
    /// <summary>文字や記号の色</summary>
    public string? Print { get; init; }
    /// <summary>下地を描かず、文字や記号だけにする</summary>
    public bool Bare { get; init; }

    private protected override void Draw(SKCanvas canvas, Face face, Brush brush, Plot plot)
    {
        var paper = ColorOr(new SKColor(0xD8, 0xD2, 0xBC));
        if (!Bare)
        {
            using var shape = plot.Box(0, 0, 1, 1, 1);
            brush.Fill(shape, paper);
            using var low = plot.Box(0, 1 - Math.Min(0.3f, 2.4f / plot.Tall), 1, 1, 0.5f);
            brush.Fill(low, Tones.Shade(paper));
        }
        var print = Print != null ? Palette.Get(Print) : Bare ? Tones.Seam(face.Color) : Tones.Ink(paper);
        if (Symbol == null) { ScreenMark.Text(brush, plot, print, 0.12f, 0.16f, 0.9f, 0.8f); return; }
        if (!Symbols.All.TryGetValue(Symbol, out var marks)) throw new DrawException($"知らない記号です: {Symbol}（{string.Join("・", Symbols.All.Keys)}）");
        // 記号は、縦横の比を保って、四角の中央に置く
        float room = Bare ? 1 : 0.76f, side = Math.Min(plot.Wide, plot.Tall) * room, w = side / plot.Wide, h = side / plot.Tall;
        foreach (var mark in marks)
        {
            using var source = SKPath.ParseSvgPathData(mark.Path);
            source.Transform(SKMatrix.CreateScaleTranslation(w / 24, h / 24, (1 - w) / 2, (1 - h) / 2));
            using var path = plot.Path(source);
            var color = mark.Color != null ? Palette.Get(mark.Color) : mark.Tone is { } tone ? print.Tone(tone) : print;
            if (mark.Width is { } wide) brush.Trace(path, (float)wide * side / 24, color); else brush.Fill(path, color);
        }
    }
}

/// <summary>斜めの縞（危険の印）</summary>
public sealed record StripesMark : AreaMark
{
    /// <summary>もう 1 つの縞の色</summary>
    public string Other { get; init; } = "#2b2c34";

    private protected override void Draw(SKCanvas canvas, Face face, Brush brush, Plot plot)
    {
        using var shape = plot.Box(0, 0, 1, 1, 0.5f);
        brush.Fill(shape, ColorOr(new SKColor(0xE0, 0xA8, 0x38)));
        canvas.Save();
        canvas.ClipPath(shape, SKClipOperation.Intersect, true);
        bool lying = plot.Wide >= plot.Tall;
        float thick = Math.Min(plot.Wide, plot.Tall), length = Math.Max(plot.Wide, plot.Tall), step = thick * 1.5f / length;
        for (float at = -step; at < 1 + step; at += step)
        {
            float a = at + brush.Any(-0.04f, 0.04f) * step, b = a + step * 0.5f, lean = thick * 0.7f / length;
            using var band = lying ? plot.Line(new(a + lean, -0.02f), new(b + lean, -0.02f), new(b, 1.02f), new(a, 1.02f)) : plot.Line(new(-0.02f, a + lean), new(-0.02f, b + lean), new(1.02f, b), new(1.02f, a));
            band.Close();
            brush.Fill(band, Palette.Get(Other));
        }
        canvas.Restore();
    }
}

/// <summary>縫い目。短い線が、少しずつ傾きながら並ぶ</summary>
public sealed record StitchMark : Mark
{
    /// <summary>線の点。[x, y] は滑らかに通る点、[x, y, 丸み] は角</summary>
    public required List<double[]> Points { get; init; }

    internal override void Draw(SKCanvas canvas, Face face, Brush brush)
    {
        using var path = PathOf(Points, false, face);
        brush.Stitch(path, 1.5f, ColorOr(Tones.Seam(face.Color)));
    }
}
