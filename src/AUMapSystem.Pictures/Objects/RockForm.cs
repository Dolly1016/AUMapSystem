using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>岩。大きさと種を書けば、山の重なり・影・くぼみまで決まる</summary>
public sealed record RockForm : Form
{
    /// <summary>[左, 上, 横, 縦]。外形線の中心まで</summary>
    public required double[] Box { get; init; }
    /// <summary>山の数（1〜4）。奥の高い山の手前に、低い山が重なる</summary>
    public int Lumps { get; init; } = 2;
    /// <summary>雪の積もる量（0: 無し、1: 半分ほど）</summary>
    public double Snow { get; init; }
    /// <summary>形の種。変えると、別の岩になる</summary>
    public int Seed { get; init; } = 1;

    static readonly SKColor SnowColor = new(0xCD, 0xDF, 0xEC), SnowEdge = new(0x4F, 0x7F, 0x95);

    internal override bool Layered => true;

    internal override IEnumerable<Face> Faces(Side light)
    {
        if (Lumps is < 1 or > 4 || Snow is < 0 or > 1) throw new DrawException("lumps は 1〜4、snow は 0〜1 です");
        var box = BoxOf(Box);
        var random = new Random(Seed);
        float Any(float from, float to) => from + (to - from) * random.NextSingle();
        // 影は、光の反対側の下から付く
        var from = new Side(-0.5 * light.X + Any(-0.35f, 0.35f), 1);
        bool leftFirst = random.Next(2) == 0;
        for (int i = 0; i < Lumps; i++)
        {
            // 奥の山がいちばん高く、手前の山は、左右交互に、低く、少し下に置く
            float share = i == 0 ? (Lumps == 1 ? 1 : 0.78f) : Any(0.5f, 0.62f) - 0.06f * (i - 1), tall = i == 0 ? 1 : Any(0.5f, 0.66f) - 0.08f * (i - 1);
            bool left = i % 2 == 0 == leftFirst;
            float width = box.Width * share, x = left ? box.Left : box.Right - width, bottom = box.Bottom - (Lumps - 1 - i) * 0.07f * box.Height;
            var lump = SKRect.Create(x, i == 0 ? box.Top : bottom - box.Height * tall, width, i == 0 ? bottom - box.Top : box.Height * tall);
            var points = Dome(lump, Any);
            var shape = Curve.Of(points, true);
            yield return new("front", shape, Base, ShadesOr(new Shade { From = from, Depth = lump.Height * 0.24 }));
            for (int k = 0; k < 2 + (int)(lump.Width * lump.Height / 2500); k++) yield return Dent(lump, Any);
            if (Snow > 0 && lump.Top < box.Top + box.Height * 0.3f) yield return Cap(lump, points, Any);
        }
    }

    /// <summary>ふもとの広い山の輪郭（左のふもとから、頂を通って、右のふもとへ）</summary>
    static List<double[]> Dome(SKRect r, Func<float, float, float> any)
    {
        float peak = any(0.36f, 0.64f);
        // [横の位置, 高さ]。どちらも割合
        (float X, float Y)[] side = [(0.02f, 0.2f), (0.1f, 0.52f), (0.4f, 0.8f), (0.72f, 0.97f)];
        var points = new List<double[]>();
        void Add(float x, float y) => points.Add([r.Left + x * r.Width, r.Bottom - y * r.Height]);
        foreach (var (x, y) in side) Add(x * peak * any(0.85f, 1.15f), y * any(0.93f, 1.03f));
        Add(peak, 1);
        foreach (var (x, y) in side.Reverse()) Add(1 - x * (1 - peak) * any(0.85f, 1.15f), y * any(0.93f, 1.03f));
        Add(0.9f, 0.05f);
        Add(0.5f, 0);
        Add(0.1f, 0.06f);
        return points;
    }

    Face Dent(SKRect r, Func<float, float, float> any)
    {
        var dot = new SKPath();
        float x = r.Left + r.Width * any(0.18f, 0.82f), y = r.Top + r.Height * any(0.42f, 0.86f);
        dot.AddOval(new(x - any(0.7f, 1.4f), y - any(0.8f, 1.5f), x + any(0.7f, 1.4f), y + any(0.8f, 1.5f)));
        return new("dent", dot, Tones.Shade(Tones.Shade(Base)), []) { Edge = new Edge(default, 0, false) };
    }

    /// <summary>頂の雪。上は山の輪郭に沿い、下はぎざぎざに垂れる</summary>
    Face Cap(SKRect r, List<double[]> dome, Func<float, float, float> any)
    {
        double low = r.Top + r.Height * (0.14 + 0.36 * Snow);
        // 山の輪郭が low の高さを横切る所から、頂を越えて、反対側の同じ高さまで
        var side = dome.Take(9).ToList();
        int first = side.FindIndex(p => p[1] < low), last = side.FindLastIndex(p => p[1] < low);
        double[] Cross(double[] p, double[] q) => [p[0] + (q[0] - p[0]) * (low - p[1]) / (q[1] - p[1]), low, 1];
        double[] start = Cross(side[Math.Max(first - 1, 0)], side[first]), end = Cross(side[Math.Min(last + 1, side.Count - 1)], side[last]);
        List<double[]> points = [start, .. side[first..(last + 1)], end];
        // 下の端は、幅も長さもまちまちに垂れる
        int teeth = Math.Clamp((int)((end[0] - start[0]) / 14), 2, 6);
        double step = (end[0] - start[0]) / (teeth * 2);
        for (int i = teeth * 2 - 1; i > 0; i--)
        {
            double hang = i % 2 == 1 ? any(0.06f, 0.26f) : any(-0.08f, 0.03f);
            points.Add([start[0] + step * (i + any(-0.45f, 0.45f)), low + r.Height * hang * (0.5 + Snow / 2), 1.5]);
        }
        return new("snow", Curve.Of(points, true), SnowColor, [new Shade { From = new Side(-0.7, 0.7), Depth = r.Height * 0.05, Color = "#b4c9e6" }]) { Edge = new Edge(SnowEdge, 0.9f, false) };
    }
}
