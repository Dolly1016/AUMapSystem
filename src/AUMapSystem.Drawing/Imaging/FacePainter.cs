using NetTopologySuite.Geometries;

namespace AUMapSystem.Drawing;

/// <summary>面の色</summary>
public static class FacePainter
{
    /// <summary>
    /// 壁面 1 枚ぶんの色。辺 a→b の直線を基準に、そこから上（外壁は下）への距離で縦の位置を決める（斜めの辺ではパターンが斜めにずれる）。
    /// 縦はパターンの高さを壁面の高さ h に合わせ、横は同じ縮尺で繰り返す（引き延ばす範囲があるパターンは、範囲だけを縦に伸ばす）。layers（X, Y, t → 重みの上書き。t は足元からの高さの割合）で差分を混ぜる
    /// </summary>
    public static float[] Face(Canvas cv, PixelSet m, PatternSet pattern, Coordinate a, Coordinate b, double h, bool downward,
        Func<double[], double[], double[], List<WeightLayer>>? layers, double? u0 = null, double lineHalf = 0)
    {
        int n = m.Count;
        double across = pattern.Across(h);
        // パターンの横は、壁の長さに沿って並べる。a での位置が u0。水平な壁では、これまでどおり x と同じ
        double dxAll = b.X - a.X;
        double stretch = Math.Abs(dxAll) < Geometry.Shapes.Eps ? 1 : Math.Sqrt(dxAll * dxAll + (b.Y - a.Y) * (b.Y - a.Y)) / Math.Abs(dxAll);
        double ua = u0 ?? a.X;
        // 縦の始端・終端: 足元と上端の縁の線（太さ 2 × lineHalf、線に垂直に測る）は、傾き m の辺では縦に lineHalf × √(1+m²) を覆う。
        // 水平な辺より多く隠れる分 e だけ、パターンの下端を上へ、上端を下へずらして、線に隠れるパターンの画素の数を水平な壁と同じにする
        double e = lineHalf * (stretch - 1);
        if (e > h * 0.4) e = h * 0.4;
        if (u0 == null) stretch = 1;   // u0 が無ければ前の描き方（横を x で決める）
        var X = new double[n]; var Y = new double[n]; var t = new double[n]; var u = new double[n]; var v = new double[n];
        for (int k = 0; k < n; k++)
        {
            int i = m.Index[k];
            X[k] = cv.X(i % cv.W); Y[k] = cv.Y(i / cv.W);
            double yb = a.Y + (X[k] - a.X) * (b.Y - a.Y) / (b.X - a.X);
            double dist = downward ? yb - Y[k] : Y[k] - yb;
            t[k] = Math.Clamp((dist - e) / (h - 2 * e), 0, 0.9999);
            v[k] = pattern.Stretch == null ? (downward ? t[k] : 1 - t[k]) * pattern.Height : Math.Clamp(pattern.Row(downward ? 1 - t[k] : t[k], h), 0, pattern.Height - 1e-3);
            u[k] = (ua + (X[k] - a.X) * stretch) * across;
        }
        var coord = pattern.Default;
        var W = PatternSet.Weights(n, coord);
        if (layers != null)
            foreach (var ly in layers(X, Y, t)) PatternSet.Apply(W, coord, ly.Dim, ly.Value, ly.BlendArr, ly.Blend, ly.Mask, ly.Alpha);
        var outp = new float[n * 4];
        pattern.Compose(u, v, W, outp);
        return outp;
    }

    /// <summary>床 1 領域ぶんの色。パターンはワールド座標に固定して繰り返す。coord は差分の座標</summary>
    public static float[] Surface(Canvas cv, PixelSet m, PatternSet pattern, List<string> coord, double patPpu,
        Func<double[], double[], List<WeightLayer>> layers)
    {
        int n = m.Count;
        var X = new double[n]; var Y = new double[n]; var u = new double[n]; var v = new double[n];
        for (int k = 0; k < n; k++)
        {
            int i = m.Index[k];
            X[k] = cv.X(i % cv.W); Y[k] = cv.Y(i / cv.W);
            u[k] = X[k] * patPpu; v[k] = -Y[k] * patPpu;
        }
        var W = PatternSet.Weights(n, coord);
        foreach (var ly in layers(X, Y)) PatternSet.Apply(W, coord, ly.Dim, ly.Value, ly.BlendArr, ly.Blend, ly.Mask, ly.Alpha);
        var outp = new float[n * 4];
        pattern.Compose(u, v, W, outp);
        return outp;
    }

    /// <summary>
    /// 壁面ごとの、始まり（A）での壁の長さに沿った位置。端がつながる壁面（曲がった壁を分けた辺など）は、
    /// 前の壁面の終わりの位置から続ける（継ぎ目でパターンがずれない）。つながりの最初の壁面は A.X から。
    /// 同じ辺を分けた壁面（A・B が同じ）は、同じ位置
    /// </summary>
    public static Dictionary<(Coordinate A, Coordinate B), double> AlongStarts(IEnumerable<Geometry.Shapes.Face> faces)
    {
        static (long, long) K(Coordinate c) => ((long)Math.Round(c.X * 1e6), (long)Math.Round(c.Y * 1e6));
        var edges = faces.Select(f => (f.A, f.B)).DistinctBy(e => (K(e.A), K(e.B))).ToList();
        var byStart = new Dictionary<(long, long), (Coordinate A, Coordinate B)>();
        foreach (var e in edges) byStart.TryAdd(K(e.A), e);
        var ends = edges.Select(e => K(e.B)).ToHashSet();
        var outp = new Dictionary<(Coordinate A, Coordinate B), double>(new EdgeCmp());
        void Walk((Coordinate A, Coordinate B) e)
        {
            double u = e.A.X;
            while (!outp.ContainsKey(e))
            {
                outp[e] = u;
                double dx = e.B.X - e.A.X, len = e.A.Distance(e.B);
                u += Math.Abs(dx) < Geometry.Shapes.Eps ? 0 : Math.Sign(dx) * len;
                if (!byStart.TryGetValue(K(e.B), out var next)) break;
                e = next;
            }
        }
        foreach (var e in edges.Where(e => !ends.Contains(K(e.A)))) Walk(e);
        foreach (var e in edges) if (!outp.ContainsKey(e)) Walk(e);   // 輪になったつながり
        return outp;
    }

    sealed class EdgeCmp : IEqualityComparer<(Coordinate A, Coordinate B)>
    {
        public bool Equals((Coordinate A, Coordinate B) x, (Coordinate A, Coordinate B) y) => x.A.Equals2D(y.A, 1e-6) && x.B.Equals2D(y.B, 1e-6);
        public int GetHashCode((Coordinate A, Coordinate B) e) => HashCode.Combine(Math.Round(e.A.X * 1e5), Math.Round(e.A.Y * 1e5), Math.Round(e.B.X * 1e5), Math.Round(e.B.Y * 1e5));
    }

    /// <summary>辺 a → b の直線の、x = X での y（壁面の足元）</summary>
    public static double[] EdgeY(Coordinate a, Coordinate b, double[] X) =>
        Math.Abs(b.X - a.X) < Geometry.Shapes.Eps ? X.Select(_ => (a.Y + b.Y) / 2).ToArray()
                                                  : X.Select(x => a.Y + (x - a.X) * (b.Y - a.Y) / (b.X - a.X)).ToArray();
}
