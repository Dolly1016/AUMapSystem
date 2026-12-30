using System.Text.Json.Serialization;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>形。種類ごとに、面の並びを作る</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "form")]
[JsonDerivedType(typeof(FreeForm), "free")]
[JsonDerivedType(typeof(PanelForm), "panel")]
[JsonDerivedType(typeof(RockForm), "rock")]
[JsonDerivedType(typeof(OvalForm), "oval")]
[JsonDerivedType(typeof(BoxForm), "box")]
[JsonDerivedType(typeof(CanForm), "can")]
[JsonDerivedType(typeof(TubeForm), "tube")]
public abstract record Form
{
    /// <summary>面の色（いちばん明るく見える面の色）</summary>
    public required string Color { get; init; }
    /// <summary>材質: metal・wood・leather・cloth・rock・glass・snow・plain。描き込みと、影の境目の形が決まる。省略すると、形の種類に合う物</summary>
    public string? Material { get; init; }
    /// <summary>描き込みの量（0: 少ない、1: 多い）</summary>
    public double Detail { get; init; } = 0.5;
    /// <summary>影。省略すると、光の反対側に 1 つ付く。[] なら付けない</summary>
    public List<Shade>? Shades { get; init; }
    /// <summary>外形線の色。省略すると、画像全体と同じ</summary>
    public string? Ink { get; init; }
    /// <summary>外形線の太さ。0 なら引かない</summary>
    public double? Line { get; init; }
    /// <summary>面の上の模様。書いた順に重ねる</summary>
    public List<Mark>? Marks { get; init; }

    protected SKColor Base => Palette.Get(Color);
    internal abstract IEnumerable<Face> Faces(Side light);
    /// <summary>material を省略したときの材質</summary>
    internal virtual string UsualMaterial => "leather";
    /// <summary>面どうしが前後に重なる形か。重なる形は、面ごとに線まで描き、後ろの面の線が前の面に出ないようにする</summary>
    internal virtual bool Layered => false;

    protected static SKRect BoxOf(double[] box) => box is [var x, var y, > 0 and var w, > 0 and var h] ? SKRect.Create((float)x, (float)y, (float)w, (float)h) : throw new DrawException("box は [左, 上, 横, 縦] です");
    protected static SKColor ColorOr(string? name, SKColor usual) => name == null ? usual : Palette.Get(name);
    protected static SKPoint Point(double[] p, string name) => p is [var x, var y] ? new((float)x, (float)y) : throw new DrawException($"{name} は [x, y] です");
    /// <summary>省略したときの影</summary>
    protected IReadOnlyList<Shade> ShadesOr(params Shade[] usual) => Shades ?? (IReadOnlyList<Shade>)usual;
}

/// <summary>自由な形（岩・布・クッション・平らな板）。輪郭の点だけを書く</summary>
public sealed record FreeForm : Form
{
    /// <summary>輪郭の点。[x, y] は滑らかに通る点、[x, y, 丸み] は角</summary>
    public required List<double[]> Outline { get; init; }

    internal override IEnumerable<Face> Faces(Side light) => [new("front", Curve.Of(Outline, true), Base, ShadesOr(new Shade()))];
}

/// <summary>正面を向いた四角（棚・扉・画面・看板）。模様は on: front で、割合で置ける</summary>
public sealed record PanelForm : Form
{
    /// <summary>[左, 上, 横, 縦]</summary>
    public required double[] Box { get; init; }
    /// <summary>角の丸み（画素）</summary>
    public double Corner { get; init; } = 3;

    internal override string UsualMaterial => "metal";

    internal override IEnumerable<Face> Faces(Side light)
    {
        var box = BoxOf(Box);
        var shape = new SKPath();
        shape.AddRoundRect(box, (float)Corner, (float)Corner);
        yield return new("front", shape, Base, ShadesOr(new Shade { Depth = 0.12 * box.Height }), p => new(box.Left + p.X * box.Width, box.Top + p.Y * box.Height))
        {
            Bright = [[0.14, 0.13], [0.5, 0.12]], Worn = [[0.55, 0.92], [0.88, 0.92]],
        };
    }
}

/// <summary>楕円（座面・ふた・床に落ちる影）</summary>
public sealed record OvalForm : Form
{
    /// <summary>中心</summary>
    public required double[] Center { get; init; }
    /// <summary>[横, 縦] の半径</summary>
    public required double[] Radius { get; init; }
    /// <summary>傾き（度。時計回り）</summary>
    public double Turn { get; init; }

    internal override IEnumerable<Face> Faces(Side light)
    {
        var (c, r) = (Point(Center, "center"), Point(Radius, "radius"));
        var shape = new SKPath();
        shape.AddOval(new(c.X - r.X, c.Y - r.Y, c.X + r.X, c.Y + r.Y));
        shape.Transform(SKMatrix.CreateRotationDegrees((float)Turn, c.X, c.Y));
        yield return new("front", shape, Base, ShadesOr(new Shade()));
    }
}

/// <summary>斜め上から見た箱。3 つの面は、手前の上の角と、そこから出る 3 本の辺で決まる</summary>
public sealed record BoxForm : Form
{
    /// <summary>手前の上の角（3 つの面が集まる点）</summary>
    public required double[] Corner { get; init; }
    /// <summary>角から、左の奥への辺</summary>
    public required double[] Left { get; init; }
    /// <summary>角から、右の奥への辺</summary>
    public required double[] Right { get; init; }
    /// <summary>角から、下への辺</summary>
    public required double[] Down { get; init; }
    /// <summary>奥の辺の長さの割合。1 なら平行、小さいほど奥が縮む</summary>
    public double Far { get; init; } = 1;
    /// <summary>上・左・右の面の色。省略すると、光の向きで決まる</summary>
    public string[]? Colors { get; init; }

    internal override string UsualMaterial => "metal";

    internal override IEnumerable<Face> Faces(Side light)
    {
        var (o, l, r, d) = (Point(Corner, "corner"), Point(Left, "left"), Point(Right, "right"), Point(Down, "down"));
        var mid = Tones.Turned(Base);
        var dark = Tones.Turned(mid);
        // 光の来る側の面がいちばん明るい。上の面は、横から光が来ても 2 番目に明るい
        var (top, left, right) = Colors switch
        {
            null => light.X > 0.5 ? (mid, dark, Base) : light.X < -0.5 ? (mid, Base, dark) : (Base, mid, dark),
            [var a, var b, var c] => (Palette.Get(a), Palette.Get(b), Palette.Get(c)),
            _ => throw new DrawException("colors は、上・左・右の 3 色です"),
        };
        if (Far is < 0.3 or > 1.5) throw new DrawException("far は 0.3〜1.5 です");
        SKPoint Scale(SKPoint p) => new(p.X * (float)Far, p.Y * (float)Far);
        yield return Quad("top", o + Scale(l + r), o + r, o, o + l, top) with { Bright = [[0.28, 0.84], [0.8, 0.84]], Worn = [[0.14, 0.13], [0.5, 0.13]] };
        yield return Quad("left", o + l, o, o + d, o + l + Scale(d), left) with { Bright = [[0.5, 0.8], [0.76, 0.8]] };
        yield return Quad("right", o, o + r, o + r + Scale(d), o + d, right) with { Bright = [[0.2, 0.8], [0.42, 0.8]] };
    }

    /// <summary>4 つの角の面。角は、面を正面から見たときの、左上・右上・右下・左下の順</summary>
    Face Quad(string name, SKPoint a, SKPoint b, SKPoint c, SKPoint d, SKColor color)
    {
        var shape = new SKPath();
        shape.AddPoly([a, b, c, d], true);
        Func<SKPoint, SKPoint> place = p => Mix(Mix(a, b, p.X), Mix(d, c, p.X), p.Y);
        return new(name, shape, color, ShadesOr(), place) { Relief = Rim };
        // 縁の内側に、もう 1 本の細い線
        void Rim(Brush brush)
        {
            const double In = 0.08, Out = 1 - In;
            foreach (var side in new List<double[]>[] { [[In, In], [Out, In]], [[Out, In], [Out, Out]], [[Out, Out], [In, Out]], [[In, Out], [In, In]] })
            {
                using var line = Curve.Of(side, false, place);
                brush.Crease(line, 1.9f, Tones.Seam(color));
            }
        }
        static SKPoint Mix(SKPoint p, SKPoint q, float t) => new(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t);
    }
}

/// <summary>筒（缶・びん・ごみ箱・スツール・タイヤ）。上と下の中心と、太さで決まる。傾けてもよい</summary>
public sealed record CanForm : Form
{
    /// <summary>上の円の中心</summary>
    public required double[] Top { get; init; }
    /// <summary>下の円の中心</summary>
    public required double[] Bottom { get; init; }
    /// <summary>太さ（中心からの幅）。[[上からの割合, 幅], …]。2 つ以上なら、間は滑らかにつながる</summary>
    public required List<double[]> Widths { get; init; }
    /// <summary>円のつぶれ方（幅に対する、奥行きの見える割合）。0 なら真横から</summary>
    public double Round { get; init; } = 0.35;
    /// <summary>上の面の色。省略すると、明るい色。none なら、上の面を描かない（丸い頭・ふた付き）</summary>
    public string? TopColor { get; init; }
    /// <summary>上の面の縁を、外形線ではなく、影の色の細い線にする（ビニールや水のびん）</summary>
    public bool Soft { get; init; }

    internal override string UsualMaterial => "metal";

    internal override IEnumerable<Face> Faces(Side light)
    {
        var (a, b) = (Point(Top, "top"), Point(Bottom, "bottom"));
        if (Widths.Count == 0 || Widths.Any(w => w is not [>= 0 and <= 1, > 0])) throw new DrawException("widths は [[上からの割合 0〜1, 幅], …] です");
        float length = Math.Max(SKPoint.Distance(a, b), 1e-3f), round = (float)Round;
        SKPoint down = new((b.X - a.X) / length, (b.Y - a.Y) / length), across = new(down.Y, -down.X);   // 下を向いたときの、右
        SKPoint At(float t, float angle)
        {
            float w = Width(t), x = w * MathF.Sin(angle), y = w * round * MathF.Cos(angle);
            return new(a.X + down.X * (length * t + y) + across.X * x, a.Y + down.Y * (length * t + y) + across.Y * x);
        }
        const int Steps = 40;
        var body = new List<SKPoint>();
        for (int i = 0; i <= Steps; i++) body.Add(At(i / (float)Steps, -MathF.PI / 2));
        for (int i = 1; i < Steps; i++) body.Add(At(1, -MathF.PI / 2 + MathF.PI * i / Steps));
        for (int i = Steps; i >= 0; i--) body.Add(At(i / (float)Steps, MathF.PI / 2));
        // 上は、奥の半円（上の面を描くときは、その下に隠れる）
        for (int i = 1; i < Steps; i++) body.Add(At(0, MathF.PI / 2 + MathF.PI * i / Steps));
        var side = new SKPath();
        side.AddPoly([.. body], true);
        // 影は、横から付く
        var from = light.X > 0.1 ? new Side(-across.X, -across.Y) : new Side(across.X, across.Y);
        Func<SKPoint, SKPoint> place = p => At(p.Y, (p.X - 0.5f) * MathF.PI);
        // 光の側は、左から数えて u の位置。右から光が来るときは、左右を入れ替える
        bool mirrored = light.X > 0.1;
        double U(double u) => mirrored ? 1 - u : u;
        yield return new("side", side, Base, ShadesOr(new Shade { From = from, Depth = Width(0.5f) * 0.3 }), place)
        {
            Round = true, Bright = [[U(0.36), 0.12], [U(0.36), 0.88]], Relief = Shades == null ? Bands : null,
        };
        // 筒の明暗は、はっきり分かれた縦の帯。光の側にも細い影があり、上の縁は明るい
        void Bands(Brush brush)
        {
            Band(0, 0.25, 0, 1, Tones.Turned(Base));
            Band(0.7, 0.8, 0, 1, Tones.Turned(Base));
            Band(0.04, 0.96, 0, Math.Min(0.12, 8 / length), Tones.Sheen(Base));
            void Band(double left, double right, double top, double bottom, SKColor color)
            {
                using var band = Curve.Of([[U(left), top, 0], [U(right), top, 0], [U(right), bottom, 0], [U(left), bottom, 0]], true, place);
                brush.Fill(band, color);
            }
        }
        if (TopColor == "none") yield break;
        var top = new SKPath();
        top.AddPoly([.. Enumerable.Range(0, 2 * Steps).Select(i => At(0, MathF.PI * i / Steps))], true);
        yield return new Face("top", top, ColorOr(TopColor, Tones.Gleam(Base)), [], p => { float r = MathF.Sqrt((2 * p.X - 1) * (2 * p.X - 1) + (2 * p.Y - 1) * (2 * p.Y - 1)); var q = At(0, MathF.Atan2(2 * p.X - 1, 2 * p.Y - 1)); return new(a.X + (q.X - a.X) * r, a.Y + (q.Y - a.Y) * r); })
        {
            Finish = Surface.Plain, Edge = Soft ? new Edge(Tones.Shade(Base), 0.5f, Under: true) : null,
        };
    }

    float Width(float t)
    {
        if (Widths.Count == 1) return (float)Widths[0][1];
        int i = 1;
        while (i < Widths.Count - 1 && Widths[i][0] < t) i++;
        var (p, q) = (Widths[i - 1], Widths[i]);
        float u = (float)Math.Clamp((t - p[0]) / Math.Max(q[0] - p[0], 1e-6), 0, 1);
        float Slope(int k) => k <= 0 || k >= Widths.Count - 1 ? 0 : (float)((Widths[k + 1][1] - Widths[k - 1][1]) / Math.Max(Widths[k + 1][0] - Widths[k - 1][0], 1e-6));
        float h = (float)(q[0] - p[0]), m0 = i == 1 ? (float)((q[1] - p[1]) / Math.Max(h, 1e-6f)) : Slope(i - 1), m1 = i == Widths.Count - 1 ? (float)((q[1] - p[1]) / Math.Max(h, 1e-6f)) : Slope(i);
        float u2 = u * u, u3 = u2 * u;
        return (float)((2 * u3 - 3 * u2 + 1) * p[1] + (u3 - 2 * u2 + u) * h * m0 + (-2 * u3 + 3 * u2) * q[1] + (u3 - u2) * h * m1);
    }
}

/// <summary>管（ホース・手すり・脚）。中心の線と太さで決まる</summary>
public sealed record TubeForm : Form
{
    /// <summary>中心の線の点。[x, y, 丸み] は角</summary>
    public required List<double[]> Points { get; init; }
    /// <summary>太さ（画素。外形線の中心まで）</summary>
    public required double Width { get; init; }

    internal override string UsualMaterial => "metal";

    internal override IEnumerable<Face> Faces(Side light)
    {
        using var line = Curve.Of(Points, false);
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)Width, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Butt };
        var shape = new SKPath();
        paint.GetFillPath(line, shape);
        yield return new("side", shape, Base, ShadesOr(new Shade { Depth = Width * 0.35 })) { Round = true };
    }
}
