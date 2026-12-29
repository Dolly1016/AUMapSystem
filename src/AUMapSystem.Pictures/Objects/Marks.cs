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
public abstract record Mark
{
    /// <summary>描く面: 箱は top・left・right、筒は side・top。省略すると、形全体</summary>
    public string? On { get; init; }
    /// <summary>色。省略すると、面の色から決まる</summary>
    public string? Color { get; init; }

    internal abstract void Draw(SKCanvas canvas, Face face, float line);

    private protected SKColor ColorOr(SKColor usual) => Color == null ? usual : Palette.Get(Color);
    /// <summary>on を書いたときだけ、面の上の位置として読む</summary>
    private protected SKPath PathOf(List<double[]> points, bool closed, Face face) => Curve.Of(points, closed, On == null ? null : face.Place);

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

    internal override void Draw(SKCanvas canvas, Face face, float line)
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

    internal override void Draw(SKCanvas canvas, Face face, float line)
    {
        using var path = PathOf(Area, true, face);
        Fill(canvas, path, ColorOr(Tones.Shade(face.Color)));
        if (Ink == null) return;
        using var paint = new SKPaint { Color = Palette.Get(Ink), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)Line, StrokeJoin = SKStrokeJoin.Round };
        canvas.DrawPath(path, paint);
    }
}

/// <summary>つや。明るい線を引く</summary>
public sealed record GleamMark : Mark
{
    /// <summary>線の点。[x, y] は滑らかに通る点、[x, y, 丸み] は角</summary>
    public required List<double[]> Points { get; init; }
    /// <summary>太さ（画素）</summary>
    public double Width { get; init; } = 3;
    /// <summary>端を細くする長さの割合（0〜0.5）</summary>
    public double Taper { get; init; } = 0.3;
    /// <summary>何本に切れるか。1 なら切れない。後ろほど短くなる</summary>
    public int Pieces { get; init; } = 1;

    internal override void Draw(SKCanvas canvas, Face face, float line)
    {
        if (Pieces is < 1 or > 12) throw new DrawException("pieces は 1〜12 です");
        using var whole = PathOf(Points, false, face);
        using var path = Curve.Pieces(whole, Pieces);
        using var ink = Curve.Stroke(path, (float)Width, (float)Taper);
        Fill(canvas, ink, ColorOr(Tones.Gleam(face.Color)));
    }
}

/// <summary>小さな点（岩のくぼみ・さび）</summary>
public sealed record SpecksMark : Mark
{
    /// <summary>点の位置</summary>
    public required List<double[]> Points { get; init; }
    /// <summary>点の大きさ（画素）</summary>
    public double Size { get; init; } = 1.6;

    internal override void Draw(SKCanvas canvas, Face face, float line)
    {
        foreach (var p in Points)
        {
            if (p is not [var x, var y]) throw new DrawException("points は [x, y] の並びです");
            var at = new SKPoint((float)x, (float)y);
            if (On != null && face.Place != null) at = face.Place(at);
            using var dot = new SKPath();
            dot.AddCircle(at.X, at.Y, (float)Size / 2);
            Fill(canvas, dot, ColorOr(Tones.Shade(face.Color)));
        }
    }
}

/// <summary>面の縁に沿った、内側の枠（箱のふち・扉）</summary>
public sealed record FrameMark : Mark
{
    /// <summary>縁から枠までの割合</summary>
    public double Inset { get; init; } = 0.1;
    /// <summary>太さ（画素）</summary>
    public double Width { get; init; } = 1.2;

    internal override void Draw(SKCanvas canvas, Face face, float line)
    {
        double a = Inset, b = 1 - Inset;
        using var path = Curve.Of([[a, a, 0], [b, a, 0], [b, b, 0], [a, b, 0]], true, face.Place ?? throw new DrawException("frame は、on に面を書いてください"));
        using var paint = new SKPaint { Color = ColorOr(Tones.Seam(face.Color)), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)Width, StrokeJoin = SKStrokeJoin.Round };
        canvas.DrawPath(path, paint);
    }
}
