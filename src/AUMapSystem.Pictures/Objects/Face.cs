using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>形の 1 つの面。Place は、面の上の位置（左上が 0、右下が 1）を画像の位置へ移す（無ければ、模様は画像の画素で書く）</summary>
sealed record Face(string Name, SKPath Shape, SKColor Color, IReadOnlyList<Shade> Shades, Func<SKPoint, SKPoint>? Place = null)
{
    /// <summary>この面だけの線。省略すると、形の外形線と同じ</summary>
    public Edge? Edge { get; init; }
    /// <summary>この面だけの材質（岩に積もった雪）</summary>
    public Surface? Finish { get; init; }
    /// <summary>この面の姿勢。画像の画素で書いた模様も、面と一緒に動く</summary>
    public Posture? Posture { get; init; }
    /// <summary>画像の画素で書いた位置を、姿勢に合わせて動かす</summary>
    public SKPoint Moved(SKPoint p) => Posture?.Of(p) ?? p;
    /// <summary>筒のように丸い面か</summary>
    public bool Round { get; init; }
    /// <summary>つやの通る線（面の上の割合）。無ければ、光の側の縁に沿う</summary>
    public List<double[]>? Bright { get; init; }
    /// <summary>擦れの付く線（面の上の割合）</summary>
    public List<double[]>? Worn { get; init; }
    /// <summary>外形線と同じ線で描く割れ目（画像の位置）</summary>
    public IReadOnlyList<SKPath> Cracks { get; init; } = [];
    /// <summary>面の中の、外形線と同じ太さのままの線（側面の稜線）</summary>
    public IReadOnlyList<SKPath> Edges { get; init; } = [];
    /// <summary>面の中の、色の違う範囲（立体の影）。書いた順に塗る</summary>
    public IReadOnlyList<(SKPath Area, SKColor Color)> Tints { get; init; } = [];
    /// <summary>木目が、面の縦に沿うか（枝・脚・樽）</summary>
    public bool Upright { get; init; }
    /// <summary>葉の根元と先（画像の位置）。無ければ、輪郭から決める</summary>
    public (SKPoint Root, SKPoint Tip)? Axis { get; init; }
    /// <summary>形に固有の凹凸（箱の縁の枠・筒の明暗の帯）</summary>
    public Action<Brush, Face>? Relief { get; init; }

    /// <summary>面の、縦の長さ（画素）</summary>
    public float Tall => SKPoint.Distance(At(new(0.5f, 0)), At(new(0.5f, 1)));

    /// <summary>面の上の割合を、画像の位置へ移す。面の傾きが決まっていない形は、囲む四角の中の割合</summary>
    public SKPoint At(SKPoint p)
    {
        if (Place != null) return Moved(Place(p));
        var box = Shape.TightBounds;
        return new(box.Left + p.X * box.Width, box.Top + p.Y * box.Height);
    }

    public SKPath On(List<double[]> points, bool closed = false) => Curve.Of(points, closed, At);

    /// <summary>つやの通る線</summary>
    /// <param name="share">縁の長さのうち、線にする割合</param>
    public SKPath Shine(Brush brush, float share)
    {
        if (Bright != null) return On(Bright);
        var rim = Rim();
        SKPoint to = new((float)brush.Shine.X, (float)brush.Shine.Y);
        int best = Enumerable.Range(0, rim.Length).MaxBy(i => rim[i].Out.X * to.X + rim[i].Out.Y * to.Y), half = (int)(rim.Length * share / 2);
        var box = Shape.TightBounds;
        float deep = Math.Min(box.Width, box.Height) * 0.17f;
        var line = new SKPath();
        line.AddPoly([.. Enumerable.Range(best - half, 2 * half + 1).Select(i => rim[(i + rim.Length) % rim.Length]).Select(r => new SKPoint(r.At.X - r.Out.X * deep, r.At.Y - r.Out.Y * deep))], false);
        return line;
    }

    /// <summary>光の側の縁の上の位置（0〜1）。上から光が来るなら、口や肩のあたり</summary>
    /// <param name="share">光の側の縁のうち、端から何割の所か</param>
    public float Lit(float share, Side light)
    {
        var rim = Rim();
        var upper = Enumerable.Range(0, rim.Length).Where(i => rim[i].Out.X * light.X + rim[i].Out.Y * light.Y > 0.45).ToArray();
        return upper.Length == 0 ? share : (upper[Math.Min((int)(share * upper.Length), upper.Length - 1)] + 0.5f) / rim.Length;
    }

    /// <summary>縁から内側へ入る、少し曲がった線（しわ）</summary>
    /// <param name="start">縁の上の位置（0〜1）</param>
    /// <param name="depth">長さ（面の短い側に対する割合）</param>
    public SKPath Inward(Brush brush, float start, float depth)
    {
        var rim = Rim();
        var (at, outward) = rim[(int)(start * rim.Length) % rim.Length];
        var box = Shape.TightBounds;
        float length = Math.Min(box.Width, box.Height) * depth, bend = brush.Any(-0.35f, 0.35f);
        SKPoint In(float t) => new(at.X - (outward.X - outward.Y * bend * t) * length * t, at.Y - (outward.Y + outward.X * bend * t) * length * t);
        var line = new SKPath();
        line.AddPoly([In(0), In(0.35f), In(0.7f), In(1)], false);
        return line;
    }

    /// <summary>いちばん遠い 2 点を結ぶ線（葉の筋）と、幅の半分。光から遠い方を根元とする</summary>
    public (SKPoint Root, SKPoint Tip, float Half) Spine(Side light)
    {
        var points = Rim().Select(r => r.At).ToArray();
        var (a, b) = Axis ?? points.SelectMany(p => points.Select(q => (p, q))).MaxBy(x => SKPoint.Distance(x.p, x.q));
        if (Axis == null && a.X * light.X + a.Y * light.Y > b.X * light.X + b.Y * light.Y) (a, b) = (b, a);
        float l = Math.Max(SKPoint.Distance(a, b), 1e-3f);
        return (a, b, points.Max(p => Math.Abs((p.X - a.X) * (b.Y - a.Y) - (p.Y - a.Y) * (b.X - a.X)) / l));
    }

    /// <summary>輪郭の点と、外への向き</summary>
    (SKPoint At, SKPoint Out)[] Rim()
    {
        var points = Curve.Lines(Shape, 160).First().Points[..^1];
        int n = points.Length;
        float area = 0;
        for (int i = 0; i < n; i++) area += points[i].X * points[(i + 1) % n].Y - points[(i + 1) % n].X * points[i].Y;
        return [.. points.Select((p, i) =>
        {
            var (a, b) = (points[(i + n - 3) % n], points[(i + 3) % n]);
            float l = Math.Max(SKPoint.Distance(a, b), 1e-4f) * MathF.Sign(area);
            return (p, new SKPoint((b.Y - a.Y) / l, -(b.X - a.X) / l));
        })];
    }
}

/// <summary>面だけの線の色と、太さ（外形線に対する割合）。Under なら、ほかの面の外形線の下に隠れる</summary>
readonly record struct Edge(SKColor Color, float Width, bool Under);
