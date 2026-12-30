using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>
/// 物の姿勢。左右対称に書いた形を、傾け、片側へふくらませて、対称でなくする。
/// 場所で決まるずれなので、同じ姿勢の形どうしは離れない。地面に着く下の端は、動かない
/// </summary>
sealed class Posture
{
    readonly SKRect area;
    readonly float lean, bend, bulge, tilt, turn;

    /// <param name="area">画像の範囲</param>
    /// <param name="amount">崩す量（0〜1）</param>
    /// <param name="turn">斜めから見る量（-1〜1）。縦の線はまっすぐのまま、横の線だけが傾く</param>
    /// <param name="seed">1 つの画像の中では同じ</param>
    public Posture(SKRect area, float amount, float turn, int seed)
    {
        var random = new Random(seed * 7 + 3);
        // どれも 0 に近い値にはしない。崩すと決めた物が、たまたま対称に見えないように
        float Some(float most) => (random.Next(2) == 0 ? 1 : -1) * most * (0.55f + 0.45f * random.NextSingle()) * amount;
        (this.area, lean, bend, bulge, tilt, this.turn) = (area, Some(0.2f), Some(0.1f), Some(0.34f), Some(0.34f), turn * 0.3f);
    }

    public SKPoint Of(SKPoint p)
    {
        float u = (p.X - area.MidX) / area.Width, v = (area.Bottom - p.Y) / area.Height, up = Math.Max(v, 0);
        float x = u + lean * MathF.Pow(up, 1.4f) + bend * MathF.Sin(MathF.PI * Math.Clamp(v, 0, 1)) + bulge * (u * u - 0.12f) * MathF.Sin(MathF.PI * Math.Clamp(v, 0, 1));
        float y = v + tilt * u * up + turn * u;
        return new(area.MidX + x * area.Width, area.Bottom - y * area.Height);
    }

    public SKPath Of(SKPath path)
    {
        var moved = new SKPath { FillType = path.FillType };
        foreach (var (points, closed) in Curve.Lines(path)) moved.AddPoly([.. points.Select(Of)], closed);
        return moved;
    }
}
