namespace AUMapSystem.Drawing;

/// <summary>
/// Pillow（12）と同じ規則の描き方。
///   多角形の塗り   頂点を整数に切り捨て、走査線ごとに辺との交点を丸めて、両端を含めて塗る（Draw.c の polygon_generic）
///   太い線         線分ごとに、太さの分だけ広げた四角形を塗る（ImagingDrawWideLine）。曲がり角は小さな円で埋める（ImageDraw.line の joint="curve"）
///   縮小           LANCZOS（Resample.c）。アルファを乗算した RGBa にして縮め、戻す（Image.resize）
///   拡大縮小       NEAREST（画素の中心で最も近い元の画素）
/// </summary>
public static class Raster
{
    const int PrecisionBits = 32 - 8 - 2;

    /// <summary>横の線を塗る（x0〜x1、両端を含む。y は行）</summary>
    public delegate void HLine(int x0, int y, int x1);

    struct Edge
    {
        public int X0, Y0, XMin, XMax, YMin, YMax;
        public float Dx;
    }

    static Edge MakeEdge(int x0, int y0, int x1, int y1)
    {
        var e = new Edge { XMin = Math.Min(x0, x1), XMax = Math.Max(x0, x1), YMin = Math.Min(y0, y1), YMax = Math.Max(y0, y1), X0 = x0, Y0 = y0 };
        e.Dx = y0 == y1 ? 0f : (float)(x1 - x0) / (y1 - y0);
        return e;
    }

    static int RoundUp(float f) => (int)(f >= 0 ? Math.Floor(f + 0.5f) : -Math.Floor(Math.Abs(f) + 0.5f));
    static int RoundDown(float f) => (int)(f >= 0 ? Math.Ceiling(f - 0.5f) : -Math.Ceiling(Math.Abs(f) - 0.5f));
    static int RoundUpD(double f) => (int)(f >= 0 ? Math.Floor(f + 0.5) : -Math.Floor(Math.Abs(f) + 0.5));
    static int RoundDownD(double f) => (int)(f >= 0 ? Math.Ceiling(f - 0.5) : -Math.Ceiling(Math.Abs(f) - 0.5));

    /// <summary>多角形を塗る（ImageDraw.polygon(xy, fill)）。点は画素の座標（float）。閉じていてもいなくてもよい</summary>
    public static void FillPolygon(IReadOnlyList<(double X, double Y)> xy, int height, HLine hline)
    {
        int count = xy.Count;
        if (count == 0) return;
        var ix = new int[count]; var iy = new int[count];
        for (int i = 0; i < count; i++) { ix[i] = (int)xy[i].X; iy[i] = (int)xy[i].Y; }
        var edges = new List<Edge>(count + 1);
        for (int i = 0; i < count - 1; i++) edges.Add(MakeEdge(ix[i], iy[i], ix[i + 1], iy[i + 1]));
        if (ix[count - 1] != ix[0] || iy[count - 1] != iy[0]) edges.Add(MakeEdge(ix[count - 1], iy[count - 1], ix[0], iy[0]));
        Fill(edges, height, hline);
    }

    static void Fill(List<Edge> e, int height, HLine hline)
    {
        if (e.Count == 0) return;
        int ymin = height - 1, ymax = 0;
        var table = new List<Edge>(e.Count);
        foreach (var ed in e)
        {
            if (ymin > ed.YMin) ymin = ed.YMin;
            if (ymax < ed.YMax) ymax = ed.YMax;
            if (ed.YMin == ed.YMax) { hline(ed.XMin, ed.YMin, ed.XMax); continue; }
            table.Add(ed);
        }
        if (ymin < 0) ymin = 0;
        if (ymax > height) ymax = height;
        var xx = new float[e.Count * 2];
        for (; ymin <= ymax; ymin++)
        {
            int j = 0;
            foreach (var cur in table)
            {
                if (ymin >= cur.YMin && ymin <= cur.YMax)
                {
                    xx[j++] = (ymin - cur.Y0) * cur.Dx + cur.X0;
                    if (ymin == cur.YMax && ymin < ymax) { xx[j] = xx[j - 1]; j++; }
                }
            }
            Array.Sort(xx, 0, j);
            for (int i = 1; i < j; i += 2)
            {
                int xs = RoundUp(xx[i - 1]), xe = RoundDown(xx[i]);
                if (xe < xs) continue;
                hline(xs, ymin, xe);
            }
        }
    }

    /// <summary>太さ width の折れ線（ImageDraw.line(xy, width=width, joint="curve")）</summary>
    public static void WideLine(IReadOnlyList<(double X, double Y)> pts, int width, int height, HLine hline, Action<int, int> point)
    {
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            int x0 = (int)pts[i].X, y0 = (int)pts[i].Y, x1 = (int)pts[i + 1].X, y1 = (int)pts[i + 1].Y;
            if (width <= 1) { Bresenham(x0, y0, x1, y1, point); continue; }
            int dx = x1 - x0, dy = y1 - y0;
            if (dx == 0 && dy == 0) { point(x0, y0); continue; }
            double big = Math.Sqrt((double)dx * dx + (double)dy * dy);
            double small = (width - 1) / 2.0;
            double rmax = RoundUpD(small) / big, rmin = RoundDownD(small) / big;
            int dxmin = RoundDownD(rmin * dy), dxmax = RoundDownD(rmax * dy), dymin = RoundDownD(rmin * dx), dymax = RoundDownD(rmax * dx);
            var v = new (int X, int Y)[] { (x0 - dxmin, y0 + dymax), (x1 - dxmin, y1 + dymax), (x1 + dxmax, y1 - dymin), (x0 + dxmax, y0 - dymin) };
            var es = new List<Edge>(4);
            for (int k = 0; k < 4; k++) es.Add(MakeEdge(v[k].X, v[k].Y, v[(k + 1) % 4].X, v[(k + 1) % 4].Y));
            Fill(es, height, hline);
        }
        if (width <= 4) return;
        // 曲がり角: Pillow は角の外側の扇形（直径 width − 2）を塗る。ここでは同じ箱の円で埋める（線の太さの内側に収まる）
        for (int i = 1; i + 1 < pts.Count; i++)
        {
            var (px, py) = pts[i];
            double a0 = Angle(pts[i - 1], pts[i]), a1 = Angle(pts[i], pts[i + 1]);
            if (a0 == a1) continue;
            Disk(px - width / 2.0 + 1, py - width / 2.0 + 1, px + width / 2.0 - 1, py + width / 2.0 - 1, hline);
        }
    }

    static double Angle((double X, double Y) s, (double X, double Y) e)
    {
        double d = Math.Atan2(e.X - s.X, s.Y - e.Y) * 180 / Math.PI;
        return ((d % 360) + 360) % 360;
    }

    /// <summary>塗った楕円（ImageDraw.ellipse(bbox, fill)。箱の中の楕円を、画素の位置で塗る近似）</summary>
    public static void Ellipse(double bx0, double by0, double bx1, double by1, HLine hline) => Disk(bx0, by0, bx1, by1, hline);

    static void Disk(double bx0, double by0, double bx1, double by1, HLine hline)
    {
        int x0 = (int)bx0, y0 = (int)by0, x1 = (int)bx1, y1 = (int)by1;
        double cx = (x0 + x1) / 2.0, cy = (y0 + y1) / 2.0, rx = (x1 - x0) / 2.0, ry = (y1 - y0) / 2.0;
        if (rx <= 0 || ry <= 0) return;
        for (int y = y0; y <= y1; y++)
        {
            double t = (y - cy) / ry;
            if (t * t > 1) continue;
            double hw = rx * Math.Sqrt(1 - t * t);
            int xs = (int)Math.Ceiling(cx - hw - 1e-9), xe = (int)Math.Floor(cx + hw + 1e-9);
            if (xe >= xs) hline(xs, y, xe);
        }
    }

    static void Bresenham(int x0, int y0, int x1, int y1, Action<int, int> point)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            point(x0, y0);
            if (x0 == x1 && y0 == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    // ---------------------------------------------------------------- 縮小（LANCZOS）

    static double Sinc(double x) { if (x == 0.0) return 1.0; x *= Math.PI; return Math.Sin(x) / x; }
    static double Lanczos(double x) => -3.0 <= x && x < 3.0 ? Sinc(x) * Sinc(x / 3) : 0.0;

    /// <summary>PIL の bilinear（三角形、支え 1）。負の値が無いので、縮めても元の色の間に収まる</summary>
    static double Triangle(double x) { if (x < 0.0) x = -x; return x < 1.0 ? 1.0 - x : 0.0; }

    /// <summary>PIL の bicubic（a = −0.5、支え 2）</summary>
    static double Bicubic(double x)
    {
        const double a = -0.5;
        if (x < 0.0) x = -x;
        if (x < 1.0) return ((a + 2.0) * x - (a + 3.0)) * x * x + 1;
        if (x < 2.0) return (((x - 5) * x + 8) * x - 4) * a;
        return 0.0;
    }

    static (int[] Bounds, int[] K, int KSize) Coeffs(int inSize, int outSize, Func<double, double> filter, double filterSupport)
    {
        double scale = (double)inSize / outSize, filterscale = Math.Max(scale, 1.0);
        double support = filterSupport * filterscale;
        int ksize = (int)Math.Ceiling(support) * 2 + 1;
        var bounds = new int[outSize * 2];
        var kk = new int[outSize * ksize];
        var k = new double[ksize];
        for (int xx = 0; xx < outSize; xx++)
        {
            double center = (xx + 0.5) * scale, ww = 0, ss = 1.0 / filterscale;
            int xmin = (int)(center - support + 0.5);
            if (xmin < 0) xmin = 0;
            int xmax = (int)(center + support + 0.5);
            if (xmax > inSize) xmax = inSize;
            xmax -= xmin;
            for (int x = 0; x < xmax; x++) { double w = filter((x + xmin - center + 0.5) * ss); k[x] = w; ww += w; }
            for (int x = 0; x < ksize; x++)
            {
                double v = x < xmax ? (ww != 0 ? k[x] / ww : k[x]) : 0;
                kk[xx * ksize + x] = v < 0 ? (int)(-0.5 + v * (1 << PrecisionBits)) : (int)(0.5 + v * (1 << PrecisionBits));
            }
            bounds[xx * 2] = xmin; bounds[xx * 2 + 1] = xmax;
        }
        return (bounds, kk, ksize);
    }

    static byte Clip8(int v) => v >= 0 ? (v >= 1 << (PrecisionBits + 8) ? (byte)255 : (byte)(v >> PrecisionBits)) : (byte)0;

    static byte MulDiv255(int a, int b) { int t = a * b + 128; return (byte)(((t >> 8) + t) >> 8); }

    /// <summary>Image.resize((w, h), LANCZOS)（RGBA）</summary>
    public static Rgba8Image ResizeLanczos(Rgba8Image src, int outW, int outH) => Resize(src, outW, outH, Lanczos, 3.0);

    /// <summary>Image.resize((w, h), BILINEAR)（RGBA。建物の画像を縮める。縁の両側に行き過ぎた色を作らない）</summary>
    public static Rgba8Image ResizeBilinear(Rgba8Image src, int outW, int outH) => Resize(src, outW, outH, Triangle, 1.0);

    /// <summary>Image.resize((w, h), BICUBIC)（RGBA。床・壁の素材の切り出しで、周期を整数の画素にそろえる）</summary>
    public static Rgba8Image ResizeBicubic(Rgba8Image src, int outW, int outH) => Resize(src, outW, outH, Bicubic, 2.0);

    /// <summary>アルファを掛ける表（[a × 256 + c] = MulDiv255(c, a)）</summary>
    static readonly byte[] PremulTable = MakeTable((c, a) => MulDiv255(c, a));
    /// <summary>アルファで割り戻す表（[a × 256 + c] = min(255, 255 × c / a)。a = 0 は使わない）</summary>
    static readonly byte[] UnpremulTable = MakeTable((c, a) => a == 0 ? (byte)c : (byte)Math.Min(255, 255 * c / a));

    static byte[] MakeTable(Func<int, int, byte> f)
    {
        var t = new byte[256 * 256];
        for (int a = 0; a < 256; a++)
            for (int c = 0; c < 256; c++) t[a * 256 + c] = f(c, a);
        return t;
    }

    /// <summary>
    /// 縮める・伸ばす（Pillow の resize と同じ整数の計算）。行どうしは独立なので、横・縦の各段を行ごとに並列にする。
    /// アルファを掛ける・割り戻すのは表で引く（式と同じ値）
    /// </summary>
    static Rgba8Image Resize(Rgba8Image src, int outW, int outH, Func<double, double> filter, double support)
    {
        int w = src.Width, h = src.Height;
        var opt = new ParallelOptions { MaxDegreeOfParallelism = (long)w * h < 1 << 16 ? 1 : -1 };   // 小さな画像は並列にしない
        // RGBA → RGBa（アルファを乗算）
        var pre = new byte[src.Data.Length];
        var sd = src.Data;
        Parallel.For(0, h, opt, y =>
        {
            for (int i = y * w * 4, e = i + w * 4; i < e; i += 4)
            {
                int a = sd[i + 3], row = a * 256;
                pre[i] = PremulTable[row + sd[i]]; pre[i + 1] = PremulTable[row + sd[i + 1]]; pre[i + 2] = PremulTable[row + sd[i + 2]]; pre[i + 3] = (byte)a;
            }
        });
        // 横
        byte[] tmp = pre; int tw = w;
        if (outW != w)
        {
            var (b, k, ks) = Coeffs(w, outW, filter, support);
            var t = new byte[outW * h * 4]; tw = outW;
            Parallel.For(0, h, opt, y =>
            {
                for (int xx = 0; xx < outW; xx++)
                {
                    int xmin = b[xx * 2], xmax = b[xx * 2 + 1];
                    int s0 = 1 << (PrecisionBits - 1), s1 = s0, s2 = s0, s3 = s0;
                    for (int x = 0; x < xmax; x++)
                    {
                        int kv = k[xx * ks + x], o = (y * w + x + xmin) * 4;
                        s0 += pre[o] * kv; s1 += pre[o + 1] * kv; s2 += pre[o + 2] * kv; s3 += pre[o + 3] * kv;
                    }
                    int q = (y * outW + xx) * 4;
                    t[q] = Clip8(s0); t[q + 1] = Clip8(s1); t[q + 2] = Clip8(s2); t[q + 3] = Clip8(s3);
                }
            });
            tmp = t;
        }
        // 縦
        byte[] outp = tmp;
        if (outH != h)
        {
            var (b, k, ks) = Coeffs(h, outH, filter, support);
            var o2 = new byte[tw * outH * 4];
            var tin = tmp; int tww = tw;
            Parallel.For(0, outH, opt, yy =>
            {
                int ymin = b[yy * 2], ymax = b[yy * 2 + 1];
                for (int xx = 0; xx < tww; xx++)
                {
                    int s0 = 1 << (PrecisionBits - 1), s1 = s0, s2 = s0, s3 = s0;
                    for (int y = 0; y < ymax; y++)
                    {
                        int kv = k[yy * ks + y], o = ((y + ymin) * tww + xx) * 4;
                        s0 += tin[o] * kv; s1 += tin[o + 1] * kv; s2 += tin[o + 2] * kv; s3 += tin[o + 3] * kv;
                    }
                    int q = (yy * tww + xx) * 4;
                    o2[q] = Clip8(s0); o2[q + 1] = Clip8(s1); o2[q + 2] = Clip8(s2); o2[q + 3] = Clip8(s3);
                }
            });
            outp = o2;
        }
        // RGBa → RGBA
        int rows = outH, rowLen = tw * 4;
        var fin = outp;
        Parallel.For(0, rows, opt, y =>
        {
            for (int i = y * rowLen, e = i + rowLen; i < e; i += 4)
            {
                int a = fin[i + 3];
                if (a == 255 || a == 0) continue;
                int row = a * 256;
                fin[i] = UnpremulTable[row + fin[i]]; fin[i + 1] = UnpremulTable[row + fin[i + 1]]; fin[i + 2] = UnpremulTable[row + fin[i + 2]];
            }
        });
        return new Rgba8Image(tw, outH, outp);
    }

    /// <summary>Image.resize((w, h), NEAREST)</summary>
    public static Rgba8Image ResizeNearest(Rgba8Image src, int outW, int outH)
    {
        var o = new Rgba8Image(outW, outH);
        double sx = (double)src.Width / outW, sy = (double)src.Height / outH;
        for (int y = 0; y < outH; y++)
        {
            int yi = Math.Min(src.Height - 1, (int)((y + 0.5) * sy));
            for (int x = 0; x < outW; x++)
            {
                int xi = Math.Min(src.Width - 1, (int)((x + 0.5) * sx));
                Buffer.BlockCopy(src.Data, (yi * src.Width + xi) * 4, o.Data, (y * outW + x) * 4, 4);
            }
        }
        return o;
    }
}
