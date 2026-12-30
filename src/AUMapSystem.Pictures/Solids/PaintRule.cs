using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>写真のように細かい色を、少ない色の塗り分けにする決まり</summary>
/// <param name="Tones">色の数</param>
/// <param name="Vivid">鮮やかさの倍率</param>
/// <param name="Speck">これより小さいむらを消す（画素）</param>
/// <param name="Paints">使う色。空なら、元の色から決める</param>
sealed record PaintRule(int Tones, float Vivid, float Speck, IReadOnlyList<SKColor> Paints)
{
    /// <summary>これより近い 2 色は、同じ色にする（Lab の距離）</summary>
    const float Alike = 11;
    const int Samples = 6000, Rounds = 12;

    /// <summary>塗る色の一覧と、元の色から塗る色の番号を求める物</summary>
    public (SKColor[] Colors, Func<SKColor, int> Of) Choose(IReadOnlyList<SKColor> seen)
    {
        if (Paints.Count > 0)
        {
            var labs = Paints.Select(Lab).ToArray();
            return ([.. Paints], c => Nearest(labs, Lab(Enliven(c))));
        }
        var points = Enumerable.Range(0, Math.Min(Samples, seen.Count)).Select(i => Lab(seen[(int)((long)i * seen.Count / Math.Min(Samples, seen.Count))])).ToArray();
        var centers = new List<(float L, float A, float B)> { points[points.Length / 2] };
        while (centers.Count < Tones && points.MaxBy(p => centers.Min(c => Distance(c, p))) is var far && centers.Min(c => Distance(c, far)) > Alike) centers.Add(far);
        for (int round = 0; round < Rounds; round++)
        {
            var groups = points.GroupBy(p => Nearest(centers, p)).ToDictionary(g => g.Key, g => g.ToList());
            centers = [.. centers.Select((c, i) => groups.TryGetValue(i, out var g) ? (g.Average(p => p.L), g.Average(p => p.A), g.Average(p => p.B)) : c)];
        }
        // 似た色は 1 つにまとめる
        var kept = new List<(float L, float A, float B)>();
        foreach (var c in centers.OrderByDescending(c => points.Count(p => Distance(c, p) < Alike))) if (kept.All(k => Distance(k, c) > Alike)) kept.Add(c);
        return ([.. kept.Select(c => Enliven(Rgb(c)))], c => Nearest(kept, Lab(c)));
    }

    /// <summary>暗く沈んだ色を、鮮やかに、明るくする</summary>
    SKColor Enliven(SKColor c)
    {
        c.ToHsv(out float h, out float s, out float v);
        return SKColor.FromHsv(h, Math.Min(100, s * Vivid), 100 * MathF.Pow(v / 100, 1 / MathF.Sqrt(Math.Max(Vivid, 0.25f))));
    }

    static int Nearest(IReadOnlyList<(float L, float A, float B)> centers, (float L, float A, float B) p)
    {
        int best = 0;
        for (int i = 1; i < centers.Count; i++) if (Distance(centers[i], p) < Distance(centers[best], p)) best = i;
        return best;
    }

    static float Distance((float L, float A, float B) p, (float L, float A, float B) q) => MathF.Sqrt((p.L - q.L) * (p.L - q.L) + (p.A - q.A) * (p.A - q.A) + (p.B - q.B) * (p.B - q.B));

    static (float L, float A, float B) Lab(SKColor c)
    {
        static float Linear(byte v) => v / 255f is var x && x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);
        static float F(float t) => t > 0.008856f ? MathF.Cbrt(t) : 7.787f * t + 16 / 116f;
        var (r, g, b) = (Linear(c.Red), Linear(c.Green), Linear(c.Blue));
        float x = F((0.4124f * r + 0.3576f * g + 0.1805f * b) / 0.9505f), y = F(0.2126f * r + 0.7152f * g + 0.0722f * b), z = F((0.0193f * r + 0.1192f * g + 0.9505f * b) / 1.089f);
        return (116 * y - 16, 500 * (x - y), 200 * (y - z));
    }

    static SKColor Rgb((float L, float A, float B) c)
    {
        static float F(float t) => t * t * t is var cube && cube > 0.008856f ? cube : (t - 16 / 116f) / 7.787f;
        float y = (c.L + 16) / 116, X = 0.9505f * F(y + c.A / 500), Y = F(y), Z = 1.089f * F(y - c.B / 200);
        return new(GltfFile.Srgb(3.2406f * X - 1.5372f * Y - 0.4986f * Z), GltfFile.Srgb(-0.9689f * X + 1.8758f * Y + 0.0415f * Z), GltfFile.Srgb(0.0557f * X - 0.204f * Y + 1.057f * Z));
    }
}
