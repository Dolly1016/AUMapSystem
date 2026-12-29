using AUMapSystem.Imaging;
using AUMapSystem.Drawing;

namespace AUMapSystem.Game;

/// <summary>
/// 床・壁のメディア（つながるパターン）を、部屋の画像から切り出す。
///   床  範囲の中で、横と縦の繰り返しの周期を測り、周期ごとの領域を重ねた中央値で 1 枚のパターンにする
///       （領域の一部に乗った小物・影・汚れは、中央値で消える）。周期が無い軸は、端を外側の画素と混ぜて（cross-fade）つながるようにする
///   壁  壁面（天井の縁の下から床の線まで）の横の周期を測り、横に重ねた中央値で 1 枚にする（高さは壁面の高さのまま）
/// 計算は Python（numpy・scipy・Pillow）に合わせる: 画素は float32、ぼかしは scipy の gaussian_filter（端は reflect、半径 4σ）、
/// 中央値・百分位は numpy、拡大縮小は Pillow の BICUBIC、丸めは偶数丸め
/// </summary>
public static class SurfaceTiles
{
    /// <summary>float の RGBA の画像（上の行から。1 画素 4 つ）</summary>
    public sealed class FImage(int w, int h, float[] d)
    {
        public int W { get; } = w;
        public int H { get; } = h;
        public float[] D { get; } = d;
        public FImage(int w, int h) : this(w, h, new float[w * h * 4]) { }

        public static FImage From(Rgba8Image im) => new(im.Width, im.Height, im.Data.Select(b => (float)b).ToArray());

        public Rgba8Image ToRgba8() => new(W, H, D.Select(v => (byte)Math.Clamp(Math.Round(v, MidpointRounding.ToEven), 0, 255)).ToArray());

        /// <summary>a[y0:y1, x0:x1]（numpy の切り出しと同じく、範囲の外は詰める）</summary>
        public FImage Crop(int x0, int y0, int x1, int y1)
        {
            x0 = Math.Clamp(x0, 0, W); x1 = Math.Clamp(x1, x0, W); y0 = Math.Clamp(y0, 0, H); y1 = Math.Clamp(y1, y0, H);
            var o = new FImage(x1 - x0, y1 - y0);
            for (int y = y0; y < y1; y++) Array.Copy(D, (y * W + x0) * 4, o.D, ((y - y0) * o.W) * 4, o.W * 4);
            return o;
        }

        public FImage Clone() => new(W, H, (float[])D.Clone());
    }

    // ---------------------------------------------------------------- 明るさ・パターンの線

    static float[] Gray(FImage a)
    {
        var g = new float[a.W * a.H];
        for (int i = 0; i < g.Length; i++) g[i] = a.D[i * 4] * 0.299f + a.D[i * 4 + 1] * 0.587f + a.D[i * 4 + 2] * 0.114f;
        return g;
    }

    /// <summary>scipy.ndimage.gaussian_filter（float32、端は reflect、truncate 4）。軸 0（縦）→ 軸 1（横）の順</summary>
    static float[] Gaussian(float[] g, int w, int h, double sigma)
    {
        int r = (int)(4.0 * sigma + 0.5);
        var k = new double[2 * r + 1];
        double sum = 0;
        for (int i = -r; i <= r; i++) { k[i + r] = Math.Exp(-0.5 / (sigma * sigma) * i * i); sum += k[i + r]; }
        for (int i = 0; i < k.Length; i++) k[i] /= sum;
        static int Reflect(int i, int n)
        {
            if (n == 1) return 0;
            int p = 2 * n;
            i %= p; if (i < 0) i += p;
            return i < n ? i : p - 1 - i;
        }
        var tmp = new float[g.Length];
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                double s = 0;
                for (int j = -r; j <= r; j++) s += k[j + r] * g[Reflect(y + j, h) * w + x];
                tmp[y * w + x] = (float)s;
            }
        var outp = new float[g.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double s = 0;
                for (int j = -r; j <= r; j++) s += k[j + r] * tmp[y * w + Reflect(x + j, w)];
                outp[y * w + x] = (float)s;
            }
        return outp;
    }

    /// <summary>明るさのゆるやかな変化（部屋の影・照明）を除いた、パターンの線だけの画像</summary>
    static float[] Highpass(FImage a, double sigma)
    {
        var g = Gray(a);
        var b = Gaussian(g, a.W, a.H, sigma);
        for (int i = 0; i < g.Length; i++) g[i] -= b[i];
        return g;
    }

    /// <summary>np.percentile（線形の補間）</summary>
    static double Percentile(float[] v, double q)
    {
        var s = v.Select(x => (double)x).ToArray();
        Array.Sort(s);
        double pos = q / 100.0 * (s.Length - 1);
        int lo = (int)Math.Floor(pos), hi = Math.Min(lo + 1, s.Length - 1);
        return s[lo] + (s[hi] - s[lo]) * (pos - lo);
    }

    /// <summary>ずらした差を測るための、パターンの線の画像と、強い線のしきい（1 枚の画像に何度も使うので覚えておく）</summary>
    sealed class Lines
    {
        public readonly float[] G, E;
        public readonly double Thr;
        public readonly int W, H;
        public Lines(FImage a)
        {
            W = a.W; H = a.H;
            G = Highpass(a, 10);
            E = G.Select(Math.Abs).ToArray();
            Thr = Percentile(E, 80);   // パターンの線（強い所）だけで比べる（平らな所は、どうずらしても差が無い）
        }

        /// <summary>(dx, dy) ずらした差（パターンの線の所だけ。平均）</summary>
        public double EdgeDiff(int dx, int dy)
        {
            int x0 = dx >= 0 ? dx : 0, x1 = dx >= 0 ? W : W + dx, y0 = dy >= 0 ? dy : 0, y1 = dy >= 0 ? H : H + dy;
            double s = 0; long n = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int i = y * W + x, j = (y - dy) * W + (x - dx);
                    if (E[i] > Thr || E[j] > Thr) { s += Math.Abs(G[i] - G[j]); n++; }
                }
            return n > 0 ? s / n : 1e9;
        }
    }

    /// <summary>
    /// 小数の周期: 範囲の長さの 6 割ほどの、周期の N 倍のずらしで、一番合うずらし S を探し、S / N（1 周期の誤差が N 分の 1 になる）。
    /// 手描きの画像の周期は画素の整数にならない（25.6 画素など）ので、整数の周期で何十も重ねると線がずれてぼける
    /// </summary>
    static double PrecisePeriod(FImage a, bool horizontal, double guess, double spread = 0.08)
    {
        var l = new Lines(a);
        int n = horizontal ? a.W : a.H;
        double D(int q) => horizontal ? l.EdgeDiff(q, 0) : l.EdgeDiff(0, q);
        static int ArgMin(int lo, int hi, Func<int, double> f)
        {
            int best = lo; double bv = f(lo);
            for (int q = lo + 1; q <= hi; q++) { var v = f(q); if (v < bv) { bv = v; best = q; } }
            return best;
        }
        int lo = Math.Max(2, (int)(guess * (1 - spread))), hi = (int)(guess * (1 + spread)) + 1;
        int one = ArgMin(lo, hi, D);
        int N = Math.Max(1, (int)(n * 0.6 / one));
        int lo2 = (int)(N * one * 0.97) - 1, hi2 = (int)(N * one * 1.03) + 1;
        int S = ArgMin(Math.Max(2, lo2), Math.Min(n - 2, hi2), D);
        return (double)S / N;
    }

    /// <summary>範囲を横 sx・縦 sy 倍にする（Pillow の BICUBIC。8 ビットに丸めてから）</summary>
    static FImage Rescale(FImage a, double sx, double sy)
    {
        int W = Math.Max(1, (int)Math.Round(a.W * sx, MidpointRounding.ToEven)), H = Math.Max(1, (int)Math.Round(a.H * sy, MidpointRounding.ToEven));
        return FImage.From(Raster.ResizeBicubic(a.ToRgba8(), W, H));
    }

    static FImage Scaled(FImage a, double scale) => scale == 1 ? a : Rescale(a, scale, scale);

    /// <summary>画素ごとの中央値（np.median。数が偶数なら真ん中の 2 つの平均）</summary>
    static FImage Median(IReadOnlyList<FImage> cells)
    {
        var o = new FImage(cells[0].W, cells[0].H);
        var v = new float[cells.Count];
        int m = cells.Count / 2;
        for (int i = 0; i < o.D.Length; i++)
        {
            for (int c = 0; c < cells.Count; c++) v[c] = cells[c].D[i];
            Array.Sort(v);
            o.D[i] = cells.Count % 2 == 1 ? v[m] : (v[m - 1] + v[m]) / 2f;
        }
        return o;
    }

    /// <summary>範囲 a を (px, py) の領域に分け（端の余りは使わない）、画素ごとの中央値の 1 枚にする。py が 0 なら縦は分けない</summary>
    static (FImage T, int N) Stack(FImage a, int px, int py, int ox = 0, int oy = 0)
    {
        if (py == 0) py = a.H;
        var cells = new List<FImage>();
        for (int y = oy; y <= a.H - py; y += py)
            for (int x = ox; x <= a.W - px; x += px)
                cells.Add(a.Crop(x, y, x + px, y + py));
        if (cells.Count == 0) throw new InvalidOperationException("range smaller than period");
        return (Median(cells), cells.Count);
    }

    /// <summary>つながり方: 端の差 ÷ 中の隣り合う列（行）の差の平均。1 に近いほど継ぎ目が見えない</summary>
    public static double Seam(FImage t, bool horizontal)
    {
        var g = Gray(t);
        double inner = 0, edge = 0; long ni = 0;
        if (horizontal)
        {
            for (int y = 0; y < t.H; y++)
            {
                for (int x = 0; x + 1 < t.W; x++) { inner += Math.Abs(g[y * t.W + x + 1] - g[y * t.W + x]); ni++; }
                edge += Math.Abs(g[y * t.W] - g[y * t.W + t.W - 1]);
            }
            edge /= t.H;
        }
        else
        {
            for (int y = 0; y + 1 < t.H; y++)
                for (int x = 0; x < t.W; x++) { inner += Math.Abs(g[(y + 1) * t.W + x] - g[y * t.W + x]); ni++; }
            for (int x = 0; x < t.W; x++) edge += Math.Abs(g[x] - g[(t.H - 1) * t.W + x]);
            edge /= t.W;
        }
        inner = ni > 0 ? inner / ni : 0;
        return edge / Math.Max(inner, 1e-6);
    }

    /// <summary>領域の切り始め（周期の中の位置）: 継ぎ目が目立たない所（パターンの線の上で切らない）</summary>
    static (int Ox, int Oy) BestOffset(FImage a, int px, int py)
    {
        (double S, int Ox, int Oy)? best = null;
        var oys = py == 0 ? new[] { 0 } : Enumerable.Range(0, py).Where(o => o % Math.Max(1, py / 8) == 0);
        foreach (var oy in oys)
            for (int ox = 0; ox < px; ox += Math.Max(1, px / 8))
            {
                FImage t;
                try { t = Stack(a, px, py, ox, oy).T; } catch (InvalidOperationException) { continue; }
                double s = Seam(t, true) + (py != 0 ? Seam(t, false) : 0);
                if (best == null || s < best.Value.S) best = (s, ox, oy);
            }
        return (best!.Value.Ox, best.Value.Oy);
    }

    /// <summary>np.linspace(1, 0, n, dtype=float32)</summary>
    static float[] Ramp(int n) => Enumerable.Range(0, n).Select(i => (float)(n == 1 ? 1.0 : 1.0 - (double)i / (n - 1))).ToArray();

    /// <summary>
    /// 周期の無い物: 範囲の左上から (sizeX, sizeY) を切り、右・下の外側の画素と、端の近くで混ぜて、つながるようにする
    /// （範囲は size の (1 + fade) 倍が要る）
    /// </summary>
    static FImage Crossfade(FImage a, int sizeX, int sizeY, double fade = 0.25, double? fadeY = null)
    {
        int fx = (int)(sizeX * fade), fy = (int)(sizeY * (fadeY ?? fade));
        var t = a.Crop(0, 0, sizeX, sizeY);
        if (fx > 0)
        {
            var w = Ramp(fx);
            for (int y = 0; y < t.H; y++)
                for (int x = 0; x < fx; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        float ext = a.D[(y * a.W + sizeX + x) * 4 + c];   // 右の外側: 左端と混ぜる（左端の続きに見える）
                        int i = (y * t.W + x) * 4 + c;
                        t.D[i] = ext * w[x] + t.D[i] * (1f - w[x]);
                    }
        }
        if (fy > 0)
        {
            var w = Ramp(fy);
            for (int y = 0; y < fy; y++)
                for (int x = 0; x < t.W; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        float ext = a.D[((sizeY + y) * a.W + x) * 4 + c];
                        int i = (y * t.W + x) * 4 + c;
                        t.D[i] = ext * w[y] + t.D[i] * (1f - w[y]);
                    }
        }
        return t;
    }

    /// <summary>
    /// 範囲 a から、つながるパターンを作る。period = (横の周期, 縦の周期)（null の軸は周期無し）。refine なら近くで測り直す（小数の周期）。
    /// size = 周期の無い軸の大きさ（無ければ範囲の 1 / 1.25。端を混ぜるのに残りを使う）
    /// </summary>
    static FImage MakeTile(FImage a, double? periodX, double? periodY, (int W, int H)? size, bool refine, double fade = 0.25)
    {
        double? fx = null, fy = null;
        if (periodX is { } gx && refine) fx = PrecisePeriod(a, true, gx);
        else if (periodX is { } ex && ex != Math.Floor(ex)) fx = ex;   // 測った小数の周期（測り直さない）
        if (periodY is { } gy && refine) fy = PrecisePeriod(a, false, gy);
        else if (periodY is { } ey && ey != Math.Floor(ey)) fy = ey;
        int px = periodX is { } ppx ? (int)ppx : 0, py = periodY is { } ppy ? (int)ppy : 0;
        if (fx != null || fy != null)
        {
            // 周期を整数の画素にそろえる（少しだけ伸び縮みさせる）
            double sx = fx is { } a1 ? Math.Round(a1, MidpointRounding.ToEven) / a1 : 1.0;
            double sy = fy is { } a2 ? Math.Round(a2, MidpointRounding.ToEven) / a2 : 1.0;
            a = Rescale(a, sx, sy);
            if (fx is { } b1) px = (int)Math.Round(b1, MidpointRounding.ToEven);
            if (fy is { } b2) py = (int)Math.Round(b2, MidpointRounding.ToEven);
        }
        int sizeX = px > 0 ? px : size?.W ?? (int)(a.W / (1 + fade));
        int sizeY = py > 0 ? py : size?.H ?? (int)(a.H / (1 + fade));
        if (px > 0 && py > 0)
        {
            var (ox, oy) = BestOffset(a, px, py);
            return Stack(a, px, py, ox, oy).T;
        }
        if (px > 0)
        {
            var cells = new List<FImage>();
            for (int x = 0; x <= a.W - px; x += px) cells.Add(a.Crop(x, 0, x + px, a.H));
            return Crossfade(Median(cells), px, sizeY, fade: 0, fadeY: fade);
        }
        if (py > 0)
        {
            var cells = new List<FImage>();
            for (int y = 0; y <= a.H - py; y += py) cells.Add(a.Crop(0, y, a.W, y + py));
            return Crossfade(Median(cells), sizeX, py, fade: fade, fadeY: 0);
        }
        return Crossfade(a, sizeX, sizeY, fade: fade);
    }

    /// <summary>
    /// 床のパターン: rect = (x0, y0, x1, y1)。exact なら周期を測り直さない（線の位置から測った値）。
    /// scale は縮尺（範囲・周期・大きさは元の画像の画素で書き、先に画像を縮めてから切り出す）
    /// </summary>
    public static FImage FloorTile(Rgba8Image src, int[] rect, double? periodX, double? periodY, (int W, int H)? size, bool exact, double scale)
    {
        var a = Scaled(FImage.From(src).Crop(rect[0], rect[1], rect[2], rect[3]), scale);
        (int, int)? sz = size is { } s ? ((int)Math.Round(s.W * scale, MidpointRounding.ToEven), (int)Math.Round(s.H * scale, MidpointRounding.ToEven)) : null;
        return MakeTile(a, periodX * scale, periodY * scale, sz, refine: !exact);
    }

    /// <summary>壁のパターン: rect は壁面（上 = 天井の縁の下、下 = 床の線）。縦は壁面の高さのまま（縦にはつなげない）</summary>
    public static FImage WallTile(Rgba8Image src, int[] rect, double? px, int? width, double scale)
    {
        var a = Scaled(FImage.From(src).Crop(rect[0], rect[1], rect[2], rect[3]), scale);
        if (px is { } p)
        {
            double fx = PrecisePeriod(a, true, p * scale);
            a = Rescale(a, Math.Round(fx, MidpointRounding.ToEven) / fx, 1.0);
            int ip = (int)Math.Round(fx, MidpointRounding.ToEven);
            (double S, FImage T)? best = null;
            for (int ox = 0; ox < ip; ox += Math.Max(1, ip / 8))
            {
                var cs = new List<FImage>();
                for (int x = ox; x <= a.W - ip; x += ip) cs.Add(a.Crop(x, 0, x + ip, a.H));
                var tt = Median(cs);
                double sc = Seam(tt, true);
                if (best == null || sc < best.Value.S) best = (sc, tt);
            }
            return best!.Value.T;
        }
        int sx = width is { } w ? (int)Math.Round(w * scale, MidpointRounding.ToEven) : (int)(a.W / 1.25);
        return Crossfade(a, sx, a.H, fade: 0.25, fadeY: 0);
    }

    /// <summary>半透明の画素（ウィンドウのガラスなど）を、後ろの色 color の上に重ねて不透明にする（エディタの壁は後ろを描かないので、その色を焼き込む）</summary>
    public static FImage Flatten(FImage t, float[] color)
    {
        var o = t.Clone();
        for (int i = 0; i < o.D.Length; i += 4)
        {
            float a = t.D[i + 3] / 255f;
            for (int c = 0; c < 3; c++) o.D[i + c] = t.D[i + c] * a + color[c] * (1 - a);
            o.D[i + 3] = 255;
        }
        return o;
    }

    /// <summary>影の差分: 色に掛ける（透明度はそのまま）</summary>
    public static FImage Shade(FImage t, float[] mul)
    {
        var o = t.Clone();
        for (int i = 0; i < o.D.Length; i += 4)
            for (int c = 0; c < 3; c++) o.D[i + c] = t.D[i + c] * mul[c];
        return o;
    }
}
