using System.Text.Json.Serialization;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>面の上の模様。on を書けば、その面の上の割合（左上が [0, 0]、右下が [1, 1]）、書かなければ画像の画素で位置を書く</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "mark")]
[JsonDerivedType(typeof(LineMark), "line")]
[JsonDerivedType(typeof(PatchMark), "patch")]
[JsonDerivedType(typeof(GleamMark), "gleam")]
[JsonDerivedType(typeof(SpecksMark), "specks")]
[JsonDerivedType(typeof(FrameMark), "frame")]
[JsonDerivedType(typeof(ScreenMark), "screen")]
[JsonDerivedType(typeof(ButtonsMark), "buttons")]
[JsonDerivedType(typeof(VentsMark), "vents")]
[JsonDerivedType(typeof(BoltsMark), "bolts")]
[JsonDerivedType(typeof(LabelMark), "label")]
[JsonDerivedType(typeof(StripesMark), "stripes")]
[JsonDerivedType(typeof(StitchMark), "stitch")]
public abstract record Mark
{
    /// <summary>描く面: 箱は top・left・right、筒は side・top、ほかは front（厚みのある形の側面は side）。省略すると、形全体</summary>
    public string? On { get; init; }
    /// <summary>色。省略すると、面の色から決まる</summary>
    public string? Color { get; init; }

    internal abstract void Draw(SKCanvas canvas, Face face, Brush brush);

    private protected SKColor ColorOr(SKColor usual) => Color == null ? usual : Palette.Get(Color);
    /// <summary>on を書いたときだけ、面の上の位置として読む</summary>
    private protected SKPath PathOf(List<double[]> points, bool closed, Face face) => Curve.Of(points, closed, On == null ? face.Moved : face.At);

    private protected static void Fill(SKCanvas canvas, SKPath path, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawPath(path, paint);
    }
}

/// <summary>線（板の継ぎ目・しわ・ひび）</summary>
public sealed record LineMark : Mark
{
    /// <summary>線の点。[x, y] は滑らかに通る点、[x, y, 丸み] は角</summary>
    public required List<double[]> Points { get; init; }
    /// <summary>太さ（画素）</summary>
    public double Width { get; init; } = 1.5;
    /// <summary>端を細くする長さの割合（0〜0.5）</summary>
    public double Taper { get; init; }

    internal override void Draw(SKCanvas canvas, Face face, Brush brush)
    {
        using var path = PathOf(Points, false, face);
        using var ink = Curve.Stroke(path, (float)Width, (float)Taper);
        Fill(canvas, ink, ColorOr(Tones.Seam(face.Color)));
    }
}

/// <summary>色の違う範囲（雪・ラベル・画面）</summary>
public sealed record PatchMark : Mark
{
    /// <summary>範囲の点</summary>
    public required List<double[]> Area { get; init; }
    /// <summary>縁取りの色。省略すると、縁取りなし</summary>
    public string? Ink { get; init; }
    /// <summary>縁取りの太さ</summary>
    public double Line { get; init; } = 2;

    internal override void Draw(SKCanvas canvas, Face face, Brush brush)
    {
        using var path = PathOf(Area, true, face);
        Fill(canvas, path, ColorOr(Tones.Shade(face.Color)));
        if (Ink == null) return;
        using var paint = new SKPaint { Color = Palette.Get(Ink), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)Line, StrokeJoin = SKStrokeJoin.Round };
        canvas.DrawPath(path, paint);
    }
}

/// <summary>つや。手描きの光の筆跡を、線に沿って付ける。材質で付くつやに足したり、材質を plain にして好きな所へ付けたりする</summary>
public sealed record GleamMark : Mark
{
    /// <summary>線の点。[x, y] は滑らかに通る点、[x, y, 丸み] は角</summary>
    public required List<double[]> Points { get; init; }
    /// <summary>筆跡の幅（画素）</summary>
    public double Width { get; init; } = 3;
    /// <summary>引き方。scribble: 左右に振った走り書き、streak: 長い筋、line: 書いた線のとおりになぞる</summary>
    public string Stroke { get; init; } = "scribble";

    internal override void Draw(SKCanvas canvas, Face face, Brush brush)
    {
        using var path = PathOf(Points, false, face);
        Action<SKPath, float, SKColor> stroke = Stroke switch
        {
            "scribble" => brush.Scribble,
            "streak" => brush.Streak,
            "line" => brush.Trace,
            _ => throw new DrawException("stroke は scribble・streak・line のどれかです"),
        };
        stroke(path, (float)Width, ColorOr(Tones.Gleam(face.Color)));
    }
}

/// <summary>小さな傷（岩のくぼみ・さび）。同じ向きの、短い筆跡になる</summary>
public sealed record SpecksMark : Mark
{
    /// <summary>位置</summary>
    public required List<double[]> Points { get; init; }
    /// <summary>大きさ（画素）</summary>
    public double Size { get; init; } = 1.6;

    internal override void Draw(SKCanvas canvas, Face face, Brush brush)
    {
        if (Points.Any(p => p.Length != 2)) throw new DrawException("points は [x, y] の並びです");
        var at = Points.Select(p => new SKPoint((float)p[0], (float)p[1]));
        brush.Specks(at.Select(p => On != null ? face.At(p) : face.Moved(p)), (float)Size, ColorOr(Tones.Nick(face.Color)));
    }
}

/// <summary>面の縁に沿った、内側の枠（箱のふち・扉）</summary>
public sealed record FrameMark : Mark
{
    /// <summary>縁から枠までの割合</summary>
    public double Inset { get; init; } = 0.1;
    /// <summary>太さ（画素）</summary>
    public double Width { get; init; } = 1.2;

    internal override void Draw(SKCanvas canvas, Face face, Brush brush)
    {
        double a = Inset, b = 1 - Inset;
        using var path = Curve.Of([[a, a, 0], [b, a, 0], [b, b, 0], [a, b, 0]], true, face.At);
        brush.Outline(path, (float)Width, ColorOr(Tones.Seam(face.Color)));
    }
}
