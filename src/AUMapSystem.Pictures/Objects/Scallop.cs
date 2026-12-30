using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>影の境目の食い込み。明るい側は丸くふくらみ、影は、その間に尖って入り込む</summary>
static class Scallop
{
    /// <param name="lit">明るい範囲</param>
    /// <param name="from">影の付く側</param>
    /// <param name="depth">いちばん深い食い込みの長さ（画素）</param>
    public static SKPath Bite(SKPath lit, Side from, float depth, Brush brush)
    {
        SKPoint down = new((float)from.X, (float)from.Y), across = new(down.Y, -down.X);
        var points = Curve.Lines(lit).First().Points;
        float Along(SKPoint p) => p.X * across.X + p.Y * across.Y;
        float left = points.Min(Along), wide = points.Max(Along) - left;
        // 幅も深さもまちまちの、ふくらみの並び
        var cuts = new List<(float At, float Deep)> { (left, brush.Any(0, 0.5f)) };
        while (cuts[^1].At < left + wide) cuts.Add((cuts[^1].At + wide * brush.Any(0.16f, 0.42f), brush.Chance(0.3f) ? brush.Any(0.05f, 0.25f) : brush.Any(0.4f, 1)));
        float Deep(float at)
        {
            int i = Math.Clamp(cuts.FindIndex(c => c.At > at), 1, cuts.Count - 1);
            var (a, b) = (cuts[i - 1], cuts[i]);
            float t = Math.Clamp((at - a.At) / (b.At - a.At), 0, 1);
            return a.Deep * MathF.Pow(1 - t, 3.2f) + b.Deep * MathF.Pow(t, 2.4f);
        }
        int n = points.Length;
        var bitten = new SKPath();
        bitten.AddPoly([.. points.Select((p, i) =>
        {
            float ahead = Along(points[Math.Min(i + 2, n - 1)]) - Along(points[Math.Max(i - 2, 0)]), step = Math.Max(SKPoint.Distance(points[Math.Min(i + 2, n - 1)], points[Math.Max(i - 2, 0)]), 1e-4f);
            var middle = lit.TightBounds;
            bool facing = (p.X - middle.MidX) * down.X + (p.Y - middle.MidY) * down.Y > 0;
            float move = facing ? depth * Deep(Along(p)) * Math.Abs(ahead) / step : 0;
            return new SKPoint(p.X - down.X * move, p.Y - down.Y * move);
        })], true);
        return bitten;
    }
}
