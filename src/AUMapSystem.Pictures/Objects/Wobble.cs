using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>
/// 手描きの線の揺れ。揺れるのは、斜めの線と曲線だけ。縦と横の線は、マップの壁や床と並ぶので、まっすぐのまま。
/// ゲームの画像でも、縦横の線の 8 割は傾きが 0.25 度以内で、斜めの線だけが 0.15 画素ほど揺れている
/// </summary>
sealed class Wobble(float hand, int seed)
{
    /// <summary>揺れの大きさと、うねりの長さ（画素）</summary>
    const float Shift = 0.9f, Wave = 17, Fine = 6, FineShare = 0.35f;
    /// <summary>この傾き（度）までは、まっすぐと見なす。Free より大きく傾けば、そのまま揺れる</summary>
    const float Still = 1.5f, Free = 8;
    readonly SmoothNoise noise = new(seed);

    public SKPath Of(SKPath path)
    {
        if (hand == 0) return new SKPath(path);
        var shaken = new SKPath { FillType = path.FillType };
        foreach (var (points, closed) in Curve.Lines(path)) shaken.AddPoly(Move(points, closed), closed);
        return shaken;
    }

    SKPoint[] Move(SKPoint[] points, bool closed)
    {
        int n = closed ? points.Length - 1 : points.Length;
        SKPoint P(int i) => points[closed ? (i % n + n) % n : Math.Clamp(i, 0, n - 1)];
        const int Reach = 5;
        return [.. Enumerable.Range(0, n).Select(i =>
        {
            var (a, b, p) = (P(i - Reach), P(i + Reach), P(i));
            float turn = MathF.Abs(MathF.Atan2(b.Y - a.Y, b.X - a.X)) * 180 / MathF.PI, off = MathF.Min(MathF.Min(turn, 180 - turn), MathF.Abs(turn - 90));
            float much = Math.Clamp((off - Still) / (Free - Still), 0, 1) * Shift * hand;
            float By(int channel) => (noise.At(p, channel, Wave) + noise.At(p, channel + 2, Fine) * FineShare) * much;
            return new SKPoint(p.X + By(0), p.Y + By(1));
        })];
    }
}
