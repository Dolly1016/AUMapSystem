using NetTopologySuite.Algorithm.Locate;
using NetTopologySuite.Geometries;
using NetTopologySuite.LinearReferencing;
using AUMapSystem.Geometry;
using G = NetTopologySuite.Geometries.Geometry;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>差分の重みの上書き 1 つ（パターンの次元 Dim を値 Value に、画素 Mask で blend だけ。alpha があれば強さ）</summary>
public sealed record WeightLayer(int Dim, string Value, float[]? BlendArr, float Blend, bool[] Mask, float[]? Alpha);

/// <summary>
/// 輪郭の線に沿った区間。from の頂点から to の頂点まで、頂点の番号が増える向き（回り込んでよい。同じなら一周）。
/// 位置は区間の始点からの、輪郭の線に沿った長さの割合
/// </summary>
public sealed class OutlineSpan
{
    public LineString Loop { get; }
    public double L { get; }
    readonly double sa, d;
    readonly bool forward;

    public OutlineSpan(LineString loop, Coordinate from, Coordinate next, Coordinate to, bool whole)
    {
        Loop = loop; L = loop.Length;
        var lil = new LengthIndexedLine(loop);
        sa = lil.Project(from);
        double sb = lil.Project(to), nxt = lil.Project(next);
        forward = Mod(nxt - sa) < L / 2;
        d = whole ? L : forward ? Mod(sb - sa) : Mod(sa - sb);
    }

    double Mod(double x) => ((x % L) + L) % L;

    /// <summary>輪の始点からの長さ s の、区間の中の割合。区間の外は 1 より大きい</summary>
    public double Frac(double s) => (forward ? Mod(s - sa) : Mod(sa - s)) / Math.Max(d, Shapes.Eps);
}

/// <summary>
/// 内壁の差分のブレンド。層ごとに、輪郭の区間で、壁面の上端から profile の深さまでの、
/// 壁のパターンの次元を値に blend だけ上書きする。層は書いた順に上書きする
/// </summary>
public sealed class WallShading
{
    public sealed record Layer(OutlineSpan Span, float Blend, Func<double, double> Profile, List<(int Dim, string Value)> Sets);

    readonly List<Layer> layers;
    readonly LineString? loop;

    public WallShading(List<Layer> layers, LineString? loop)
    {
        this.layers = layers; this.loop = loop;
    }

    /// <summary>
    /// 区間の位置 %（0〜100）→ 上からの深さ %（0〜100）。最初の点より前・最後の点より後は端の値。
    /// smooth は 3 点以上で PCHIP（点の間で行き過ぎない滑らかな補間）
    /// </summary>
    public static Func<double, double> Profile(List<(double X, double Y)> pts, bool smooth)
    {
        var xs = pts.Select(p => p.X).ToArray(); var ys = pts.Select(p => p.Y).ToArray();
        if (smooth && pts.Count >= 3 && xs.Zip(xs.Skip(1)).All(p => p.Second > p.First))
        {
            var m = PchipSlopes(xs, ys);
            return u =>
            {
                u = Math.Clamp(u, xs[0], xs[^1]);
                int k = Math.Max(0, Array.FindLastIndex(xs, x => x <= u));
                if (k >= xs.Length - 1) return Math.Clamp(ys[^1], 0, 100);
                double h = xs[k + 1] - xs[k], t = (u - xs[k]) / h;
                double h00 = (1 + 2 * t) * (1 - t) * (1 - t), h10 = t * (1 - t) * (1 - t), h01 = t * t * (3 - 2 * t), h11 = t * t * (t - 1);
                return Math.Clamp(h00 * ys[k] + h10 * h * m[k] + h01 * ys[k + 1] + h11 * h * m[k + 1], 0, 100);
            };
        }
        return u => Interp(u, xs, ys);
    }

    /// <summary>np.interp と同じ（端の外は端の値）</summary>
    public static double Interp(double u, double[] xs, double[] ys)
    {
        if (u <= xs[0]) return ys[0];
        if (u >= xs[^1]) return ys[^1];
        int k = Array.FindLastIndex(xs, x => x <= u);
        if (k < 0) return ys[0];
        if (k >= xs.Length - 1) return ys[^1];
        double dx = xs[k + 1] - xs[k];
        return dx == 0 ? ys[k + 1] : ys[k] + (ys[k + 1] - ys[k]) * (u - xs[k]) / dx;
    }

    /// <summary>scipy の PchipInterpolator の傾き（Fritsch–Carlson。端は 3 点の式）</summary>
    static double[] PchipSlopes(double[] x, double[] y)
    {
        int n = x.Length;
        var h = new double[n - 1]; var del = new double[n - 1];
        for (int k = 0; k < n - 1; k++) { h[k] = x[k + 1] - x[k]; del[k] = (y[k + 1] - y[k]) / h[k]; }
        var d = new double[n];
        for (int k = 1; k < n - 1; k++)
        {
            if (del[k - 1] * del[k] <= 0) { d[k] = 0; continue; }
            double w1 = 2 * h[k] + h[k - 1], w2 = h[k] + 2 * h[k - 1];
            d[k] = (w1 + w2) / (w1 / del[k - 1] + w2 / del[k]);
        }
        double End(double h0, double h1, double m0, double m1)
        {
            double dd = ((2 * h0 + h1) * m0 - h0 * m1) / (h0 + h1);
            if (Math.Sign(dd) != Math.Sign(m0)) return 0;
            if (Math.Sign(m0) != Math.Sign(m1) && Math.Abs(dd) > Math.Abs(3 * m0)) return 3 * m0;
            return dd;
        }
        d[0] = End(h[0], h[1], del[0], del[1]);
        d[n - 1] = End(h[n - 2], h[n - 3], del[n - 2], del[n - 3]);
        return d;
    }

    /// <summary>
    /// 足元の辺 a → b の壁面の画素（x 座標 X、足元からの高さの割合 t）に掛かる層。辺が輪郭の上に無ければ（部屋の中の壁など）空
    /// </summary>
    public List<WeightLayer> Masks(Coordinate a, Coordinate b, double[] X, double[] t)
    {
        var outp = new List<WeightLayer>();
        if (layers.Count == 0 || loop == null) return outp;
        if (loop.Distance(Shapes.F.CreatePoint(a)) > 1e-6 || loop.Distance(Shapes.F.CreatePoint(b)) > 1e-6) return outp;
        var lil = new LengthIndexedLine(loop);
        double L = loop.Length, sA = lil.Project(a), ds = lil.Project(b) - sA;
        if (ds > L / 2) ds -= L; else if (ds < -L / 2) ds += L;
        int n = X.Length;
        var s = new double[n]; var depth = new double[n];
        for (int p = 0; p < n; p++)
        {
            double f = Math.Abs(b.X - a.X) > Shapes.Eps ? Math.Clamp((X[p] - a.X) / (b.X - a.X), 0, 1) : 0;
            s[p] = (((sA + ds * f) % L) + L) % L;
            depth[p] = (1.0 - t[p]) * 100.0;
        }
        foreach (var ly in layers)
        {
            var m = new bool[n];
            for (int p = 0; p < n; p++)
            {
                double r = ly.Span.Frac(s[p]);
                m[p] = r <= 1.0 + 1e-9 && depth[p] <= ly.Profile(Math.Clamp(r, 0, 1) * 100.0);
            }
            foreach (var (di, val) in ly.Sets) outp.Add(new WeightLayer(di, val, null, ly.Blend, m, null));
        }
        return outp;
    }
}

/// <summary>
/// マスク画像による差分のブレンド。レイヤーごとに名前「次元=値」で上書きする次元と値を決め、
///   上書きの強さ（alpha） = 画素の不透明度 × レイヤーの不透明度
///   blend               = 画素の明るさ（白 = 1、黒 = 0）
/// で、その画素の差分の重みを上書きする。効かせる面（targets）と領域（regions）を選べる
/// </summary>
public sealed class MaskImages
{
    public sealed class Layer
    {
        public required int MaskIndex { get; init; }
        public required string MaskId { get; init; }
        public required string Name { get; init; }
        public required string DimName { get; init; }
        public required string ValueName { get; init; }
        public required double X0 { get; init; }
        public required double Y1 { get; init; }
        public required double Ppu { get; init; }
        public required int W { get; init; }
        public required int H { get; init; }
        public required float[] Alpha { get; init; }
        public required float[] Blend { get; init; }
        public required HashSet<string> TargetSet { get; init; }
        /// <summary>領域の番号の集合（null なら建物全体）</summary>
        public HashSet<int>? Areas { get; init; }
        public bool Used { get; set; }
        /// <summary>次元はあるのに値が無いパターンに出会った（診断を 1 回だけ出す）</summary>
        public bool ValueMissingReported { get; set; }
    }

    public List<Layer> Layers { get; } = new();
    readonly List<G> parts;
    readonly Dictionary<string, IPointOnGeometryLocator> region = new();
    IPointOnGeometryLocator? all;

    public MaskImages(List<G> parts) { this.parts = parts; }

    /// <summary>レイヤーの画像（画像全体の大きさ）から、alpha と blend の配列を作る</summary>
    public static (float[] Alpha, float[] Blend) Channels(FloatImage rgba, double opacity)
    {
        int n = rgba.Width * rgba.Height;
        var a = new float[n]; var b = new float[n];
        float op = (float)opacity;
        for (int i = 0; i < n; i++)
        {
            a[i] = rgba.Data[i * 4 + 3] * op;
            b[i] = 0.299f * rgba.Data[i * 4] + 0.587f * rgba.Data[i * 4 + 1] + 0.114f * rgba.Data[i * 4 + 2];
        }
        return (a, b);
    }

    /// <summary>点が領域の番号の集合 idx の中か。どの領域にも入らない点は、一番近い領域で決める</summary>
    bool InAreas(HashSet<int> idx, double x, double y)
    {
        var key = string.Join(",", idx.OrderBy(i => i));
        if (!region.TryGetValue(key, out var loc))
            region[key] = loc = new IndexedPointInAreaLocator(Shapes.Union(idx.Select(i => parts[i])).Buffer(1e-6));
        var c = new Coordinate(x, y);
        if (loc.Locate(c) == Location.Interior) return true;
        all ??= new IndexedPointInAreaLocator(Shapes.Union(parts).Buffer(1e-6));
        if (all.Locate(c) == Location.Interior) return false;
        var pt = Shapes.F.CreatePoint(c);
        int best = 0; double bd = double.PositiveInfinity;
        for (int i = 0; i < parts.Count; i++) { double d = parts[i].Distance(pt); if (d < bd) { bd = d; best = i; } }
        return idx.Contains(best);
    }

    /// <summary>
    /// 画素（ワールド座標 X, Y）に掛かるレイヤー。パターン pset に次元が無いレイヤーは飛ばす。
    /// foot は X → 画素の足元の手前の点（壁・柱・領域の境界の壁・外壁。regions で領域を決めるとき）。床では画素の位置
    /// </summary>
    public List<WeightLayer> LayersAt(double[] X, double[] Y, PatternSet pset, string target, Func<double[], (double[] X, double[] Y)>? foot,
        Action<Layer, DiagnosticException> valueMissing)
    {
        var outp = new List<WeightLayer>();
        if (Layers.Count == 0 || pset.Dims.Count == 0) return outp;
        int n = X.Length;
        foreach (var ly in Layers)
        {
            if (!ly.TargetSet.Contains(target)) continue;
            int di = pset.Dim(ly.DimName);
            if (di < 0) continue;
            string val;
            try { val = pset.Value(di, ly.ValueName); }
            catch (DiagnosticException e) { valueMissing(ly, e); continue; }
            ly.Used = true;
            bool[]? inArea = null;
            if (ly.Areas != null)
            {
                var (fx, fy) = foot != null ? foot(X) : (X, Y);
                inArea = new bool[n];
                for (int p = 0; p < n; p++) inArea[p] = InAreas(ly.Areas, fx[p], fy[p]);
            }
            var a = new float[n]; var b = new float[n]; var m = new bool[n];
            for (int p = 0; p < n; p++)
            {
                int col = (int)Math.Floor((X[p] - ly.X0) * ly.Ppu), row = (int)Math.Floor((ly.Y1 - Y[p]) * ly.Ppu);
                if (col >= 0 && col < ly.W && row >= 0 && row < ly.H)
                {
                    a[p] = ly.Alpha[row * ly.W + col];
                    b[p] = ly.Blend[row * ly.W + col];
                }
                m[p] = a[p] > 0 && (inArea == null || inArea[p]);
            }
            outp.Add(new WeightLayer(di, val, b, 0, m, a));
        }
        return outp;
    }
}
