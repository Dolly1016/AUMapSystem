using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>岩。大きさと種を書けば、山の重なり・割れ目・影の食い込み・小石まで決まる</summary>
public sealed record RockForm : Form
{
    /// <summary>[左, 上, 横, 縦]。外形線の中心まで</summary>
    public required double[] Box { get; init; }
    /// <summary>山の数（1〜4）。奥の高い山の手前に、低い山が重なる</summary>
    public int Lumps { get; init; } = 2;
    /// <summary>雪の積もる量（0: 無し、1: 半分ほど）</summary>
    public double Snow { get; init; }
    /// <summary>裾の小石の数（0〜4）</summary>
    public int Pebbles { get; init; } = 1;
    /// <summary>形の種。変えると、別の岩になる</summary>
    public int Seed { get; init; } = 1;

    static readonly SKColor SnowColor = new(0xCD, 0xDF, 0xEC), SnowEdge = new(0x4F, 0x7F, 0x95);

    internal override string UsualMaterial => "rock";
    internal override bool Layered => true;

    internal override IEnumerable<Face> Faces(Setting setting)
    {
        if (Lumps is < 1 or > 4 || Snow is < 0 or > 1 || Pebbles is < 0 or > 4) throw new DrawException("lumps は 1〜4、snow は 0〜1、pebbles は 0〜4 です");
        var box = BoxOf(Box);
        var random = new Random(Seed);
        float Any(float from, float to) => from + (to - from) * random.NextSingle();
        bool leftFirst = random.Next(2) == 0;
        // 小石がはみ出す分だけ、岩を狭くする
        float room = box.Width * 0.05f, near = Pebbles > 0 ? room : 0, far = Pebbles > 1 ? room : 0;
        var body = new SKRect(box.Left + (leftFirst ? far : near), box.Top, box.Right - (leftFirst ? near : far), box.Bottom);
        for (int i = 0; i < Lumps; i++)
        {
            // 奥の山がいちばん高く、手前の山は、左右交互に、低く、少し下に置く
            float share = i == 0 ? (Lumps == 1 ? 1 : 0.8f) : Any(0.42f, 0.58f) - 0.05f * (i - 1), tall = i == 0 ? 1 : Any(0.46f, 0.64f) - 0.07f * (i - 1);
            bool left = i % 2 == 0 == leftFirst;
            float width = body.Width * share, x = left ? body.Left : body.Right - width, bottom = box.Bottom - (Lumps - 1 - i) * 0.03f * box.Height;
            var lump = new Lump(SKRect.Create(x, i == 0 ? box.Top : bottom - box.Height * tall, width, i == 0 ? bottom - box.Top : box.Height * tall), setting.Light, Any);
            yield return lump.Face(Base, Shades);
            if (Snow > 0 && lump.Box.Top < box.Top + box.Height * 0.3f) yield return Cap(lump, Any);
        }
        for (int i = 0; i < Pebbles; i++)
        {
            // 小石は、左右の裾から少しはみ出して転がる
            float size = Math.Min(box.Width, box.Height * 1.4f) * Any(0.055f, 0.095f);
            float at = i % 2 == 0 == leftFirst ? box.Right - size * (1 + i * 0.8f) : box.Left + size * (1 + i * 0.8f);
            yield return Pebble(at, box.Bottom + size * 0.2f, size, Any);
        }
    }

    Face Pebble(float x, float bottom, float size, Func<float, float, float> any)
    {
        float tall = size * any(1.1f, 1.6f), y = bottom;
        var shape = Curve.Of([[x - size, y - tall * 0.3], [x - size * any(0.6f, 0.8f), y - tall * 0.85], [x + size * any(-0.2f, 0.3f), y - tall], [x + size * 0.85, y - tall * any(0.5f, 0.7f)], [x + size, y - tall * 0.1, 1], [x - size * 0.7, y, 2]], true);
        return new("pebble", shape, Base, [new Shade { Area = [[x - size - 2, y - tall * 0.42], [x, y - tall * any(0.35f, 0.5f)], [x + size + 2, y - tall * any(0.5f, 0.75f)], [x + size + 2, y + 3, 0], [x - size - 2, y + 3, 0]] }]);
    }

    /// <summary>頂の雪。上は山の輪郭に沿い、下は、丸い谷の間に、尖った先が不ぞろいに垂れる</summary>
    Face Cap(Lump lump, Func<float, float, float> any)
    {
        var r = lump.Box;
        double low = r.Top + r.Height * (0.12 + 0.3 * Snow);
        // 山の輪郭が low の高さを横切る所から、頂を越えて、反対側の同じ高さまで
        var side = lump.Side;
        int first = side.FindIndex(p => p[1] < low), last = side.FindLastIndex(p => p[1] < low);
        double[] Cross(double[] p, double[] q) => [p[0] + (q[0] - p[0]) * (low - p[1]) / (q[1] - p[1]), low, 0.5];
        double[] start = Cross(side[Math.Max(first - 1, 0)], side[first]), end = Cross(side[Math.Min(last + 1, side.Count - 1)], side[last]);
        double wide = end[0] - start[0];
        var hem = new List<double[]>();   // 右から左へ
        double x = end[0], hang = r.Height * (0.1 + 0.24 * Snow);
        while (true)
        {
            double step = wide * any(0.17f, 0.36f), tip = x - step * any(0.1f, 0.45f);
            if (x - step < start[0] + wide * 0.08) break;
            hem.Add([tip, low + hang * any(0.45f, 1.15f), 0]);
            hem.Add([x - step * any(0.6f, 0.75f), low - hang * any(-0.05f, 0.2f)]);
            hem.Add([x - step, low - hang * any(-0.2f, 0.35f)]);
            x -= step;
        }
        List<double[]> outline = [start, .. side[first..(last + 1)], end, .. hem];
        // 雪の影は、下の端に沿う帯
        List<double[]> shade = [[start[0] - 4, low - hang * 0.25], .. hem.AsEnumerable().Reverse().Select(p => new[] { p[0] - 1, p[1] - hang * any(0.28f, 0.5f) }), [end[0] - wide * 0.05, low - hang * 0.7], [end[0] + 5, r.Top + r.Height * 0.05, 0], [end[0] + 5, r.Bottom, 0], [start[0] - 5, r.Bottom, 0]];
        return new("snow", Curve.Of(outline, true), SnowColor, [new Shade { Area = shade, Color = "#b4c9e6" }]) { Edge = new Edge(SnowEdge, 0.95f, false), Finish = Surface.Snow };
    }

    /// <summary>山 1 つ。輪郭・割れ目・影の境目</summary>
    sealed class Lump
    {
        public SKRect Box { get; }
        /// <summary>左のふもとから頂を通って右のふもとまでの点</summary>
        public List<double[]> Side { get; } = [];
        readonly List<double[]> outline;
        readonly List<double[]> shade = [];
        readonly List<SKPath> cracks = [];

        public Lump(SKRect box, Side light, Func<float, float, float> any)
        {
            Box = box;
            float X(double x) => (float)(box.Left + x * box.Width);
            float Y(double y) => (float)(box.Bottom - y * box.Height);
            float peak = any(0.34f, 0.64f);
            // 斜面は、急な所と、肩の段が交じる
            void Slope(bool left)
            {
                float reach = left ? peak : 1 - peak;
                List<(float X, float Y, bool Kink)> way = [(0, any(0.08f, 0.16f), false), (any(0.02f, 0.07f), any(0.24f, 0.36f), false), (any(0.17f, 0.3f), any(0.5f, 0.64f), any(0, 1) < 0.5f), (any(0.42f, 0.55f), any(0.72f, 0.8f), any(0, 1) < 0.6f), (any(0.66f, 0.8f), any(0.92f, 0.99f), false)];
                foreach (var (x, y, kink) in left ? way : way.AsEnumerable().Reverse())
                {
                    double at = X(left ? x * reach : 1 - x * reach);
                    Side.Add(kink ? [at, Y(y), 2] : [at, Y(y)]);
                }
            }
            Slope(true);
            Side.Add([X(peak), Y(1)]);
            Slope(false);

            // 裾は、割れ目ごとに区切られた、ゆるい弧
            int count = box.Width < 34 ? 0 : box.Width < 70 ? 1 : any(0, 1) < 0.5f ? 1 : 2;
            var feet = Enumerable.Range(0, count).Select(i => (i + any(0.72f, 1.28f)) / (count + 1)).ToList();
            List<float> stops = [0.03f, .. feet, 0.97f];
            var hem = new List<double[]>();
            for (int i = stops.Count - 2; i >= 0; i--)
            {
                float a = stops[i], b = stops[i + 1], low = any(-0.01f, 0.035f);
                hem.Add([X(b - (b - a) * 0.12), Y(low + 0.035)]);
                hem.Add([X((a + b) / 2 + any(-0.05f, 0.05f)), Y(low)]);
                hem.Add([X(a + (b - a) * 0.1), Y(low + 0.03)]);
                if (i > 0) hem.Add([X(a), Y(any(0.05f, 0.09f)), 0]);
            }
            outline = [.. Side, .. hem];

            // 肩の段: 斜面から内側へ入る短い割れ目
            if (box.Width > 60 && any(0, 1) < 0.6f)
            {
                bool left = peak > 0.5f;
                float y = any(0.5f, 0.62f), into = any(0.14f, 0.24f);
                float edge = EdgeAt(Y(y), left);
                cracks.Add(Curve.Of([[edge, Y(y)], [edge + (left ? 1 : -1) * into * 0.5 * box.Width, Y(y - 0.015)], [edge + (left ? 1 : -1) * into * box.Width, Y(y + any(0.03f, 0.07f))]], false));
            }

            // 影の境目: 丸いふくらみの間に、割れ目に沿った高い食い込みと、小さな食い込みが入る
            bool rises = light.X == 0 ? any(0, 1) < 0.5f : light.X < 0;   // 右の斜面に、影が高く上がる
            shade.Add([X(-0.05), Y(rises ? any(0.3f, 0.4f) : any(0.52f, 0.7f))]);
            float from = 0;
            foreach (float foot in feet.Append(1.0f))
            {
                float wide = foot - from, floor = any(0.16f, 0.42f);
                shade.Add([X(from + wide * 0.13), Y(floor + 0.09)]);
                shade.Add([X(from + wide * 0.3), Y(floor)]);
                if (wide > 0.36f && box.Width > 60)
                {
                    // 途中の小さな食い込み
                    float bite = from + wide * any(0.44f, 0.6f), high = floor + any(0.1f, 0.26f);
                    shade.Add([X(bite - wide * 0.1), Y(floor + 0.015)]);
                    shade.Add([X(bite - wide * 0.02), Y(high), 0]);
                    shade.Add([X(bite + wide * 0.03), Y(high - 0.05)]);
                    floor = Math.Clamp(floor + any(-0.2f, 0.16f), 0.15f, 0.42f);
                }
                shade.Add([X(from + wide * 0.7), Y(floor - 0.01)]);
                shade.Add([X(from + wide * 0.85), Y(floor + 0.03)]);
                if (foot >= 1) break;
                float tip = any(0.46f, 0.8f), lean = any(-0.05f, 0.12f);
                shade.Add([X(foot - 0.035), Y(floor + 0.13)]);
                shade.Add([X(foot + lean), Y(tip), 0]);
                shade.Add([X(foot + lean * 0.75 + 0.025), Y(tip * 0.62)]);
                // 割れ目の線は、裾から離れて始まることもある
                float base0 = any(0, 1) < 0.35f ? any(0.14f, 0.22f) : 0.045f;
                cracks.Add(Curve.Of([[X(foot + lean * 0.05), Y(base0)], [X(foot + lean * 0.1 + any(-0.012f, 0.012f)), Y(base0 + (tip - base0) * 0.4)], [X(foot + lean * 0.72), Y(base0 + (tip - base0) * any(0.62f, 0.82f))]], false));
                from = foot;
            }
            shade.Add([X(0.93), Y(rises ? 0.42 : 0.3)]);
            shade.Add([X(1.05), Y(rises ? any(0.62f, 0.8f) : any(0.32f, 0.42f))]);
            shade.Add([X(1.05), Y(-0.1), 0]);
            shade.Add([X(-0.05), Y(-0.1), 0]);
        }

        /// <summary>斜面の線が、高さ y を横切る横の位置</summary>
        float EdgeAt(double y, bool left)
        {
            var side = left ? Side : Enumerable.Reverse(Side).ToList();
            int i = Math.Max(1, side.FindIndex(p => p[1] < y));
            var (a, b) = (side[i - 1], side[i]);
            return (float)(a[0] + (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]));
        }

        public Face Face(SKColor color, List<Shade>? shades) => new("front", Curve.Of(outline, true), color, shades ?? [new Shade { Area = shade }]) { Cracks = cracks };
    }
}
