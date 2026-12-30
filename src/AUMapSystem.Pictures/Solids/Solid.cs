using System.Numerics;
using System.Text.Json.Serialization;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>立体。種類ごとに、面の並びを作る</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "solid")]
[JsonDerivedType(typeof(BoxSolid), "box")]
[JsonDerivedType(typeof(LatheSolid), "lathe")]
[JsonDerivedType(typeof(BallSolid), "ball")]
[JsonDerivedType(typeof(PrismSolid), "prism")]
[JsonDerivedType(typeof(PipeSolid), "pipe")]
[JsonDerivedType(typeof(LeafSolid), "leaf")]
[JsonDerivedType(typeof(MeshSolid), "mesh")]
public abstract record Solid : Skin
{
    /// <summary>置く位置 [横, 高さ, 手前]。立体の底の中心を、ここに置く</summary>
    public double[] At { get; init; } = [0, 0, 0];
    /// <summary>回す角度（度）[手前へ倒す, 縦の軸で回す, 左へ倒す]。底の中心を軸に回る</summary>
    public double[] Rotate { get; init; } = [0, 0, 0];
    /// <summary>同じ物を、ずらして並べる位置 [横, 高さ, 手前] の並び（机の脚など）。1 つ目は、at の位置に置く</summary>
    public List<double[]>? Copies { get; init; }

    /// <summary>つなげる名前。同じ名前の立体は、ひと続きの物として描く。つなぎ目に線を引かない（幹と枝・胴と腕）</summary>
    public string? Join { get; init; }

    internal override string UsualMaterial => "metal";
    /// <summary>ファイルのパスを、指定のあるディレクトリから読む</summary>
    internal virtual Solid Within(string directory) => this;
    /// <summary>面ごとに違う色を、塗る色にまとめる決まり</summary>
    internal virtual PaintRule? PaintRule => null;
    /// <summary>底の中心を原点にした面</summary>
    internal abstract IEnumerable<Patch> Patches();

    /// <summary>置いた位置の面。1 つ目は、写しも含めた 1 個ごと</summary>
    internal IEnumerable<IReadOnlyList<Patch>> Placed()
    {
        var spin = Spin(Rotate);
        var patches = Patches().ToList();
        foreach (var by in new[] { Vector3.Zero }.Concat((Copies ?? []).Select(c => Vector(c, "copies"))))
        {
            var at = Vector(At, "at") + by;
            yield return [.. patches.Select(p => p.Moved(v => Vector3.Transform(v, spin) + at, v => Vector3.Transform(v, spin)))];
        }
    }

    /// <summary>rotate の角度（度）の回し方</summary>
    internal static Quaternion Spin(double[] rotate)
    {
        var turn = Vector(rotate, "rotate") * (MathF.PI / 180);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn.Z) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, turn.X);
    }

    private protected static Vector3 Vector(double[] p, string name) => p is [var x, var y, var z] ? new((float)x, (float)y, (float)z) : throw new DrawException($"{name} は [横, 高さ, 手前] の 3 つの数です");
    /// <summary>点の並びを、なめらかな線や角にした位置</summary>
    private protected static (Vector2 At, bool Corner)[] Outline(List<double[]> points, bool closed)
    {
        using var path = Curve.Of(points, closed);
        var line = Curve.Lines(path).First().Points;
        if (closed) line = line[..^1];
        // 細かすぎる点を間引き、向きが急に変わる所を角とする
        const int Skip = 3, Reach = 2;
        var kept = line.Where((_, i) => i % Skip == 0 || !closed && i == line.Length - 1).Select(p => new Vector2(p.X, p.Y)).ToArray();
        int n = kept.Length;
        float Bend(int i)
        {
            if (!closed && (i < Reach || i >= n - Reach)) return 0;
            var (a, b, c) = (kept[((i - Reach) % n + n) % n], kept[(i % n + n) % n], kept[(i + Reach) % n]);
            var (u, v) = (b - a, c - b);
            return MathF.Abs(MathF.Atan2(u.X * v.Y - u.Y * v.X, Vector2.Dot(u, v)));
        }
        const float Sharp = 0.6f;
        return [.. kept.Select((p, i) => (p, Bend(i) is > Sharp and var b && b >= Bend(i - 1) && b > Bend(i + 1)))];
    }
}

/// <summary>箱。面の名前は top・front・back・left・right・bottom</summary>
public sealed record BoxSolid : Solid
{
    /// <summary>[横, 高さ, 奥行き]</summary>
    public required double[] Size { get; init; }
    /// <summary>上の面の、横と奥行きの割合。1 なら同じ、小さいほど上がすぼむ</summary>
    public double[] Top { get; init; } = [1, 1];
    /// <summary>上の面をずらす量 [横, 手前]。操作盤のように、前や後ろへ傾いた箱になる</summary>
    public double[] Shift { get; init; } = [0, 0];
    /// <summary>手前の面の上の高さを下げる量。上の面が、手前へ傾く</summary>
    public double Slope { get; init; }

    internal override IEnumerable<Patch> Patches()
    {
        var size = Vector(Size, "size");
        if (Top is not [> 0 and var tx, > 0 and var tz] || Shift is not [var sx, var sz]) throw new DrawException("top と shift は、2 つの数です");
        var (x, z) = (size.X / 2, size.Z / 2);
        var (u, v) = (x * (float)tx, z * (float)tz);
        // 下の 4 つと、上の 4 つ（左奥・右奥・右手前・左手前）
        Vector3[] low = [new(-x, 0, -z), new(x, 0, -z), new(x, 0, z), new(-x, 0, z)];
        Vector3[] high = [.. new[] { new Vector3(-u, size.Y, -v), new(u, size.Y, -v), new(u, size.Y - (float)Slope, v), new(-u, size.Y - (float)Slope, v) }.Select(p => p + new Vector3((float)sx, 0, (float)sz))];
        yield return Quad("top", high[0], high[1], high[2], high[3]) with { Bright = [[0.28, 0.84], [0.8, 0.84]] };
        yield return Quad("front", high[3], high[2], low[2], low[3]);
        yield return Quad("back", high[1], high[0], low[0], low[1]);
        yield return Quad("left", high[0], high[3], low[3], low[0]);
        yield return Quad("right", high[2], high[1], low[1], low[2]);
        yield return Quad("bottom", low[3], low[2], low[1], low[0]);
    }

    /// <summary>外から見て、左上・右上・右下・左下</summary>
    static Patch Quad(string name, Vector3 a, Vector3 b, Vector3 c, Vector3 d) => new(name, [a, b, c, d], [.. Enumerable.Repeat(Patch.Unit(Vector3.Cross(d - a, b - a)), 4)], [0, 3, 1, 1, 3, 2])
    {
        Place = p => Vector3.Lerp(Vector3.Lerp(a, b, p.X), Vector3.Lerp(d, c, p.X), p.Y), Relief = Relief.Frame, Bright = [[0.5, 0.8], [0.76, 0.8]],
    };
}

/// <summary>回転体（缶・びん・鉢・皿・車輪）。断面の線を、縦の軸で回す。面の名前は、外側が side（角で分かれれば、広い順に side・side2…）、器の中が inside、上の面が top</summary>
public sealed record LatheSolid : Solid
{
    /// <summary>断面の線。[中心からの幅, 高さ] の並びを、底から上へ書く。[幅, 高さ, 丸み] は角。器なら、口から中へ折り返して、中の底まで書く</summary>
    public required List<double[]> Profile { get; init; }
    /// <summary>上の面と、器の中の色。省略すると、色と同じ</summary>
    public string? InnerColor { get; init; }

    internal override IEnumerable<Patch> Patches()
    {
        if (Profile.Any(p => p.Length < 2 || p[0] < 0)) throw new DrawException("profile は [[中心からの幅（0 以上）, 高さ], …] です");
        var line = Outline(Profile, false);
        var runs = new List<Vector2[]>();
        for (int from = 0, i = 1; i < line.Length; i++)
            if (line[i].Corner || i == line.Length - 1) { runs.Add([.. line[from..(i + 1)].Select(p => p.At)]); from = i; }
        SKColor? inner = InnerColor == null ? null : Palette.Get(InnerColor);
        int outside = 0;
        // 広い面から順に名前を付ける
        foreach (var run in runs.OrderByDescending(r => MathF.Abs(r[^1].Y - r[0].Y)))
        {
            // 外向きなら、下から上へ進む。上へ向く面は、内側へ進む
            var way = run[^1] - run[0];
            bool inside = way.Y < -0.5f && MathF.Abs(way.Y) > MathF.Abs(way.X) * 0.3f, top = !inside && way.X < 0 && MathF.Abs(way.X) > MathF.Abs(way.Y) * 3;
            string name = inside ? "inside" : top ? "top" : ++outside == 1 ? "side" : $"side{outside}";
            yield return Ring(name, run) with { Color = inside || top ? inner : null, Bare = inside, Round = !inside && !top, Relief = inside || top ? null : Relief.Lip, Curved = !top };
        }
        if (line[0].At.X > 0.5f) yield return Disc("bottom", line[0].At, -1);
        if (line[^1].At.X > 0.5f) yield return Disc("top", line[^1].At, 1) with { Color = inner };
    }

    const int Around = 72;

    static Patch Ring(string name, Vector2[] run)
    {
        Vector3 At(float turn, float t)
        {
            // t は、上から下へ
            float at = Math.Clamp(1 - t, 0, 1) * (run.Length - 1);
            int i = Math.Min((int)at, run.Length - 2);
            var p = Vector2.Lerp(run[i], run[i + 1], at - i);
            float angle = turn * MathF.Tau;
            // 手前から、右へ回る
            return new(p.X * MathF.Sin(angle), p.Y, p.X * MathF.Cos(angle));
        }
        // 模様は、手前の半分に置く
        return Patch.Grid(name, Around, run.Length - 1, (u, v) => At(u, v), true) with { Place = p => At((p.X - 0.5f) / 2, p.Y) };
    }

    static Patch Disc(string name, Vector2 edge, int up) => Patch.Flat(name, [.. Enumerable.Range(0, Around).Select(i => i * MathF.Tau / Around).Select(a => new Vector3(edge.X * MathF.Sin(a), edge.Y, edge.X * MathF.Cos(a)))], Vector3.UnitY * up,
        p => new((p.X * 2 - 1) * edge.X, edge.Y, (p.Y * 2 - 1) * edge.X));
}

/// <summary>球・だ円の球・でこぼこの塊（果物・頭・岩・葉の茂み）。面の名前は side</summary>
public sealed record BallSolid : Solid
{
    /// <summary>[横, 高さ, 奥行き]</summary>
    public required double[] Size { get; init; }
    /// <summary>でこぼこの大きさ（0〜1）</summary>
    public double Lumps { get; init; }
    /// <summary>でこぼこの形の種</summary>
    public int Shape { get; init; } = 1;
    /// <summary>平らに削った面の数。岩や宝石のように、ごつごつする（6〜20 くらい）</summary>
    public int Cuts { get; init; }
    /// <summary>角張り（0: 丸い、1: 箱に近い）。クッションや、角の丸い機械に使う</summary>
    public double Square { get; init; }

    internal override string UsualMaterial => "leather";

    internal override IEnumerable<Patch> Patches()
    {
        if (Lumps is < 0 or > 1 || Square is < 0 or > 1 || Cuts is < 0 or > 60) throw new DrawException("lumps と square は 0〜1、cuts は 0〜60 です");
        var half = Vector(Size, "size") / 2;
        var noise = new SmoothNoise(Shape);
        float power = 2 + (float)Square * 6;
        // まんべんなく散らした向きに、深さの違う平らな面
        var random = new Random(Shape);
        var planes = Enumerable.Range(0, Cuts).Select(i =>
        {
            float y = 1 - (i + 0.5f) * 2 / Cuts, around = i * 2.4f + random.NextSingle() * 0.7f, flat = MathF.Sqrt(1 - y * y);
            return (Out: new Vector3(flat * MathF.Sin(around), y, flat * MathF.Cos(around)), Far: 0.72f + 0.24f * random.NextSingle());
        }).ToArray();
        Vector3 At(float u, float v)
        {
            float around = u * MathF.Tau, down = v * MathF.PI;
            var n = new Vector3(MathF.Sin(down) * MathF.Sin(around), MathF.Cos(down), MathF.Sin(down) * MathF.Cos(around));
            float far = 1 / MathF.Pow(MathF.Pow(MathF.Abs(n.X), power) + MathF.Pow(MathF.Abs(n.Y), power) + MathF.Pow(MathF.Abs(n.Z), power), 1 / power);
            float Bump(float x, float y, int channel) => noise.At(new(x * 10 + 50, y * 10 + 50), channel, 9);
            far *= 1 + (float)Lumps * 0.45f * (Bump(n.X, n.Y, 0) + Bump(n.Y, n.Z, 1) + Bump(n.Z, n.X, 2)) / 2;
            foreach (var (outward, reach) in planes)
                if (Vector3.Dot(n, outward) is > 0.05f and var along) far = Math.Min(far, reach / along);
            return n * far * half + new Vector3(0, half.Y, 0);
        }
        yield return Patch.Grid("side", 72, 36, At, true) with { Place = p => At((p.X - 0.5f) / 2, p.Y) };
    }
}

/// <summary>輪郭を、奥へ厚くした物（看板・歯車・椅子の側面・本）。面の名前は front・back・side（角で分かれれば、広い順に side・side2…）</summary>
public sealed record PrismSolid : Solid
{
    /// <summary>正面から見た輪郭。[横, 高さ] は滑らかに通る点、[横, 高さ, 丸み] は角</summary>
    public required List<double[]> Shape { get; init; }
    /// <summary>厚み</summary>
    public required double Thick { get; init; }
    /// <summary>側面の色。省略すると、色と同じ</summary>
    public string? SideColor { get; init; }

    internal override IEnumerable<Patch> Patches()
    {
        var line = Outline(Shape, true);
        float area = 0, z = (float)Thick / 2;
        for (int i = 0; i < line.Length; i++) area += line[i].At.X * line[(i + 1) % line.Length].At.Y - line[(i + 1) % line.Length].At.X * line[i].At.Y;
        if (area < 0) Array.Reverse(line);
        var (min, max) = (line.Select(p => p.At).Aggregate(Vector2.Min), line.Select(p => p.At).Aggregate(Vector2.Max));
        SKColor? side = SideColor == null ? null : Palette.Get(SideColor);
        yield return Patch.Flat("front", [.. line.Select(p => new Vector3(p.At, z))], Vector3.UnitZ, p => new(min.X + p.X * (max.X - min.X), max.Y - p.Y * (max.Y - min.Y), z));
        yield return Patch.Flat("back", [.. line.Select(p => new Vector3(p.At, -z))], -Vector3.UnitZ, p => new(max.X - p.X * (max.X - min.X), max.Y - p.Y * (max.Y - min.Y), -z));
        int start = Math.Max(0, Array.FindIndex(line, p => p.Corner)), n = line.Length;
        var runs = new List<List<Vector2>> { new() { line[start].At } };
        for (int k = 1; k <= n; k++)
        {
            var p = line[(start + k) % n];
            runs[^1].Add(p.At);
            if (p.Corner && k < n) runs.Add([p.At]);
        }
        int named = 0;
        foreach (var run in runs.OrderByDescending(r => Vector2.Distance(r[0], r[^1])))
        {
            Vector3 At(float u, float v)
            {
                float at = Math.Clamp(u, 0, 1) * (run.Count - 1);
                int i = Math.Min((int)at, run.Count - 2);
                return new(Vector2.Lerp(run[i], run[i + 1], at - i), z - v * 2 * z);
            }
            yield return Patch.Grid(++named == 1 ? "side" : $"side{named}", run.Count - 1, 1, At, false) with { Color = side, Place = Facing(run[^1] - run[0]) is var facing ? p => At(facing(p).X, facing(p).Y) : null, Curved = runs.Count == 1 || Bent(run) };
        }
    }

    /// <summary>外から見たときの、左から右・上から下の割合を、輪郭の上の割合と、手前からの奥行きに直す</summary>
    static Func<SKPoint, SKPoint> Facing(Vector2 way) => MathF.Abs(way.Y) > MathF.Abs(way.X)
        ? way.Y > 0 ? p => new(1 - p.Y, p.X) : p => new(p.Y, 1 - p.X)
        : way.X < 0 ? p => new(1 - p.X, 1 - p.Y) : p => p;

    static bool Bent(List<Vector2> run)
    {
        var way = run[^1] - run[0];
        return run.Any(p => MathF.Abs((p.X - run[0].X) * way.Y - (p.Y - run[0].Y) * way.X) > way.Length() * 0.6f);
    }
}

/// <summary>管（脚・手すり・配線・取っ手）。面の名前は side・start・end</summary>
public sealed record PipeSolid : Solid
{
    /// <summary>中心の線の点 [横, 高さ, 手前]。3 つ以上なら、滑らかに通る</summary>
    public required List<double[]> Points { get; init; }
    /// <summary>太さの並び。[太さ] なら同じ太さ、[始まり, …, 終わり] なら、間は滑らかに変わる</summary>
    public required double[] Width { get; init; }
    /// <summary>端を丸くする（生き物の体・指・クッション）</summary>
    public bool Round { get; init; }
    /// <summary>折れ線にする（滑らかに曲げない）</summary>
    public bool Straight { get; init; }

    internal override IEnumerable<Patch> Patches()
    {
        if (Points.Count < 2) throw new DrawException("points は 2 つ以上必要です");
        var line = Spline.Of([.. Points.Select(p => Vector(p, "points"))], Straight);
        var frames = Spline.Frames(line);
        const int Around = 24;
        if (Width.Length == 0 || Width.Any(w => w <= 0)) throw new DrawException("width は、0 より大きい数の並びです");
        float length = line.Zip(line.Skip(1), Vector3.Distance).Sum();
        float Wide(float t)
        {
            float at = t * (Width.Length - 1);
            int i = Math.Min((int)at, Math.Max(Width.Length - 2, 0));
            float u = at - i, wide = (float)(Width.Length == 1 ? Width[0] : Width[i] + (Width[i + 1] - Width[i]) * (Width.Length > 2 ? u * u * (3 - 2 * u) : u)) / 2;
            float left = Math.Min(t, 1 - t) * length;
            return Round && left < wide ? MathF.Sqrt(Math.Max(1 - (wide - left) * (wide - left) / (wide * wide), 0.001f)) * wide : wide;
        }
        Vector3 At(float u, float v)
        {
            int i = (int)MathF.Round(v * (line.Length - 1));
            var (side, up) = frames[i];
            float a = u * MathF.Tau;
            return line[i] + (side * MathF.Sin(a) + up * MathF.Cos(a)) * Wide(v);
        }
        var body = Patch.Grid("side", Around, line.Length - 1, At, true);
        // 面の表が外を向くようにそろえる
        if (Vector3.Dot(body.Normals[0], body.Points[0] - line[0]) < 0)
        {
            var flipped = body.Triangles.Chunk(3).SelectMany(t => new[] { t[0], t[2], t[1] }).ToArray();
            body = body with { Triangles = flipped, Normals = [.. body.Normals.Select(n => -n)] };
        }
        // 模様は、手前の半分に、左から右・上から下へ置く
        bool mirrored = frames[line.Length / 2].Side.X < 0, rising = line[^1].Y > line[0].Y;
        yield return body with { Round = true, Place = p => At((p.X - 0.5f) / (mirrored ? -2 : 2), Math.Clamp(rising ? 1 - p.Y : p.Y, 0, 1)) };
        yield return Patch.Flat("start", [.. Enumerable.Range(0, Around).Select(i => At((float)i / Around, 0))], Patch.Unit(line[0] - line[1])) with { Bare = true };
        yield return Patch.Flat("end", [.. Enumerable.Range(0, Around).Select(i => At((float)i / Around, 1))], Patch.Unit(line[^1] - line[^2])) with { Bare = true };
    }
}

/// <summary>葉・草・ひれ。根元から先へ曲がる、薄い面。面の名前は front</summary>
public sealed record LeafSolid : Solid
{
    /// <summary>まん中の筋の点 [横, 高さ, 手前] を、根元から先へ</summary>
    public required List<double[]> Points { get; init; }
    /// <summary>いちばん広い所の幅</summary>
    public required double Width { get; init; }
    /// <summary>いちばん広い所（0: 根元、1: 先）</summary>
    public double Widest { get; init; } = 0.45;
    /// <summary>まん中の筋で折れる深さ（0: 平ら、1: 深い）</summary>
    public double Fold { get; init; } = 0.3;

    internal override string UsualMaterial => "leaf";

    internal override IEnumerable<Patch> Patches()
    {
        if (Points.Count < 2) throw new DrawException("points は 2 つ以上必要です");
        if (Widest is <= 0 or >= 1) throw new DrawException("widest は 0〜1 の間です");
        var line = Spline.Of([.. Points.Select(p => Vector(p, "points"))], false);
        // 幅の向きは、葉の伸びる向きに対して水平
        var way = line[^1] - line[0];
        var flat = new Vector3(way.X, 0, way.Z);
        var aside = flat.Length() > way.Length() * 0.05f ? Patch.Unit(Vector3.Cross(Vector3.UnitY, flat)) : Vector3.UnitX;
        float power = MathF.Log(0.5f) / MathF.Log((float)Widest);
        Vector3 At(float u, float v)
        {
            int i = (int)MathF.Round(v * (line.Length - 1));
            var forward = Patch.Unit(line[Math.Min(i + 1, line.Length - 1)] - line[Math.Max(i - 1, 0)]);
            float wide = (float)Width / 2 * MathF.Pow(MathF.Sin(MathF.PI * MathF.Pow(v, power)), 0.8f), side = u * 2 - 1;
            if (v is 0 or 1) wide = 0;
            var up = Vector3.Cross(forward, aside);
            if (up.Y < 0) up = -up;
            return line[i] + aside * side * wide + up * MathF.Abs(side) * wide * (float)Fold;
        }
        yield return Patch.Grid("front", 8, line.Length - 1, At, false) with { Thin = true, Axis = (line[0], line[^1]), Place = p => At(p.X, Math.Clamp(p.Y, 0, 1)) };
    }
}
