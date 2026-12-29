using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 画素の集まり（行ごとに並んだ画素の番号。番号 = 行 × 幅 + 列）
/// （大きなキャンバスで面ごとに全体の配列を作らないため）。番号は小さい順
/// </summary>
public sealed class PixelSet
{
    public int[] Index { get; }
    public int Count => Index.Length;
    public PixelSet(int[] index) { Index = index; }
    public static readonly PixelSet Empty = new(Array.Empty<int>());

    public PixelSet And(PixelSet o)
    {
        var r = new List<int>(Math.Min(Count, o.Count));
        int i = 0, j = 0;
        while (i < Count && j < o.Count)
        {
            if (Index[i] == o.Index[j]) { r.Add(Index[i]); i++; j++; }
            else if (Index[i] < o.Index[j]) i++;
            else j++;
        }
        return new PixelSet(r.ToArray());
    }
}

/// <summary>
/// 部屋の画像を描くキャンバス。出力の SS 倍で描き、最後に縮める。
/// 値は 0〜1 の float の RGBA。線を引くときは、一度 8 ビットにして引き、float に戻す
/// </summary>
public sealed class Canvas
{
    public const int SS = 2;
    public double MinX { get; }
    public double MinY { get; }
    public double MaxX { get; }
    public double MaxY { get; }
    public double S { get; }
    public int W { get; }
    public int H { get; }
    /// <summary>画素。外から書き換えられるので、取り出したら全体をまだ丸めていない物として扱う</summary>
    public float[] Rgba { get { dirtyFrom = 0; dirtyTo = H; return data; } }
    readonly float[] data;
    /// <summary>最後に 8 ビットの値にそろえてから、塗った行の範囲（Draw）</summary>
    int dirtyFrom = int.MaxValue, dirtyTo;

    void Touch(int fromRow, int toRow) { dirtyFrom = Math.Min(dirtyFrom, fromRow); dirtyTo = Math.Max(dirtyTo, toRow); }
    void Touch(PixelSet m) { if (m.Count > 0) Touch(m.Index[0] / W, m.Index[^1] / W + 1); }

    /// <param name="pixels">false なら画素を持たない（Mask だけに使う）</param>
    public Canvas(double minx, double miny, double maxx, double maxy, double ppu, bool pixels = true)
    {
        MinX = minx; MinY = miny; MaxX = maxx; MaxY = maxy;
        S = ppu * SS;
        W = (int)Math.Ceiling((maxx - minx) * S);
        H = (int)Math.Ceiling((maxy - miny) * S);
        data = pixels ? new float[W * H * 4] : Array.Empty<float>();
    }

    /// <summary>
    /// 出力の画像（左上 (minX, maxY)・w × h・1 単位 ppu 画素）の、region に掛かる画素の番号
    /// （SS 倍の画素が 1 つでも region の中。縮めるときに region の外へにじむ所も含む）
    /// </summary>
    public static IEnumerable<int> Cover(G region, double minX, double maxY, int w, int h, double ppu)
    {
        var c = new Canvas(minX, maxY - h / ppu, minX + w / ppu, maxY, ppu, pixels: false);
        var seen = new HashSet<int>();
        foreach (var i in c.Mask(region).Index)
        {
            int x = i % c.W / SS, y = i / c.W / SS;
            if (x < w && y < h && seen.Add(y * w + x)) yield return y * w + x;
        }
    }

    /// <summary>画素の中心のワールド座標</summary>
    public double X(int col) => MinX + (col + 0.5) / S;
    public double Y(int row) => MaxY - (row + 0.5) / S;

    public (double X, double Y) Px(Coordinate p) => ((p.X - MinX) * S, (MaxY - p.Y) * S);

    /// <summary>形の画素（Pillow の多角形の塗りと同じ規則。外周を塗り、穴を抜く）</summary>
    public PixelSet Mask(G geom)
    {
        // 大きい順に塗る: くり抜きを消した後に、その中の島（外壁とつながらない厚い壁の上面など）を塗る
        var polys = Geometry.Shapes.Polys(geom).OrderByDescending(p => p.EnvelopeInternal.Area).ToList();
        if (polys.Count == 0) return PixelSet.Empty;
        var env = geom.EnvelopeInternal;
        var (ex0, ey0) = Px(new Coordinate(env.MinX, env.MaxY));
        var (ex1, ey1) = Px(new Coordinate(env.MaxX, env.MinY));
        int bx0 = Math.Max(0, (int)Math.Floor(ex0) - 2), by0 = Math.Max(0, (int)Math.Floor(ey0) - 2);
        int bx1 = Math.Min(W - 1, (int)Math.Ceiling(ex1) + 2), by1 = Math.Min(H - 1, (int)Math.Ceiling(ey1) + 2);
        if (bx1 < bx0 || by1 < by0) return PixelSet.Empty;
        int bw = bx1 - bx0 + 1, bh = by1 - by0 + 1;
        var buf = new bool[bw * bh];
        foreach (var p in polys)
        {
            Fill(p.Shell.Coordinates, true);
            foreach (var h in p.Holes) Fill(h.Coordinates, false);
        }
        void Fill(Coordinate[] ring, bool v)
        {
            var pts = ring.Select(Px).ToList();
            Raster.FillPolygon(pts, H, (x0, y, x1) =>
            {
                if (y < by0 || y > by1) return;
                x0 = Math.Max(x0, bx0); x1 = Math.Min(x1, bx1);
                for (int x = x0; x <= x1; x++) buf[(y - by0) * bw + x - bx0] = v;
            });
        }
        var idx = new List<int>();
        for (int y = 0; y < bh; y++)
            for (int x = 0; x < bw; x++)
                if (buf[y * bw + x]) idx.Add((y + by0) * W + x + bx0);
        return new PixelSet(idx.ToArray());
    }

    /// <summary>画素 m に、m の並びの色（RGBA が 4 つずつ）を塗る</summary>
    public void Paint(PixelSet m, float[] colors)
    {
        Touch(m);
        for (int k = 0; k < m.Count; k++)
            Array.Copy(colors, k * 4, data, m.Index[k] * 4, 4);
    }

    /// <summary>画素 m を 1 色で塗る</summary>
    public void PaintColor(PixelSet m, float[] color)
    {
        Touch(m);
        foreach (var i in m.Index) Array.Copy(color, 0, data, i * 4, 4);
    }

    /// <summary>画像（0〜1 の RGBA）をワールド座標の矩形 (xmin, ymin, xmax, ymax) に伸縮して重ねる（NEAREST。アルファで重ねる）</summary>
    public void Blit(FloatImage img, double[] rect)
    {
        var (x0, y0) = Px(new Coordinate(rect[0], rect[3]));
        var (x1, y1) = Px(new Coordinate(rect[2], rect[1]));
        int ix0 = (int)Math.Round(x0), iy0 = (int)Math.Round(y0), ix1 = (int)Math.Round(x1), iy1 = (int)Math.Round(y1);
        if (ix1 <= ix0 || iy1 <= iy0) return;
        var src = Raster.ResizeNearest(img.ToBytes(), ix1 - ix0, iy1 - iy0);
        int cx0 = Math.Max(ix0, 0), cy0 = Math.Max(iy0, 0), cx1 = Math.Min(ix1, W), cy1 = Math.Min(iy1, H);
        if (cy1 > cy0) Touch(cy0, cy1);
        for (int y = cy0; y < cy1; y++)
            for (int x = cx0; x < cx1; x++)
            {
                int s = ((y - iy0) * src.Width + x - ix0) * 4, d = (y * W + x) * 4;
                float a = src.Data[s + 3] / 255f;
                for (int c = 0; c < 3; c++) data[d + c] = src.Data[s + c] / 255f * a + data[d + c] * (1 - a);
                data[d + 3] = a + data[d + 3] * (1 - a);
            }
    }

    /// <summary>画像を、縮めずに (col, row) から重ねる。area の中だけ</summary>
    public void Overlay(Rgba8Image image, int col, int row, PixelSet area)
    {
        Touch(area);
        foreach (int i in area.Index)
        {
            int x = i % W - col, y = i / W - row;
            if (x < 0 || y < 0 || x >= image.Width || y >= image.Height) continue;
            int s = (y * image.Width + x) * 4, d = i * 4;
            float a = image.Data[s + 3] / 255f;
            for (int c = 0; c < 3; c++) data[d + c] = image.Data[s + c] / 255f * a + data[d + c] * (1 - a);
            data[d + 3] = a + data[d + 3] * (1 - a);
        }
    }

    /// <summary>折れ線を引く（太さは画素）</summary>
    public void Lines(G geom, byte[] color, int widthPx, G? except = null)
    {
        var lines = new List<Coordinate[]>();
        Collect(geom);
        void Collect(G g)
        {
            if (g is LineString l) { if (l.NumPoints >= 2) lines.Add(l.Coordinates); }
            else if (g is GeometryCollection gc) foreach (var x in gc.Geometries) Collect(x);
        }
        Draw(lines, color, widthPx, except == null || except.IsEmpty ? null : Mask(except));
    }

    /// <summary>形の外周と穴の縁を引く。except の中の画素には引かない（線の太さの、その形の側だけを残す）</summary>
    public void Outline(G geom, byte[] color, int widthPx, G? except = null)
    {
        var rings = new List<Coordinate[]>();
        foreach (var p in Geometry.Shapes.Polys(geom))
        {
            rings.Add(p.Shell.Coordinates);
            foreach (var h in p.Holes) rings.Add(h.Coordinates);
        }
        Draw(rings, color, widthPx, except == null || except.IsEmpty ? null : Mask(except));
    }

    void Draw(List<Coordinate[]> lines, byte[] color, int widthPx, PixelSet? except = null)
    {
        HashSet<int>? skip = except == null || except.Count == 0 ? null : new HashSet<int>(except.Index);
        // 8 ビットの画像にして線を引き、float に戻す（値が k / 255 にそろう）。そろえた値はもう一度そろえても同じなので、前にそろえてから塗った行だけ
        if (dirtyTo > dirtyFrom) for (int i = dirtyFrom * W * 4, end = dirtyTo * W * 4; i < end; i++) data[i] = FloatImage.Quantize(data[i]) / 255f;
        (dirtyFrom, dirtyTo) = (int.MaxValue, 0);
        var col = color.Select(c => c / 255f).ToArray();
        void Set(int x, int y)
        {
            if (x < 0 || x >= W || y < 0 || y >= H) return;
            if (skip != null && skip.Contains(y * W + x)) return;
            Array.Copy(col, 0, data, (y * W + x) * 4, 4);
        }
        foreach (var l in lines)
            Raster.WideLine(l.Select(Px).ToList(), widthPx, H, (x0, y, x1) =>
            {
                if (y < 0 || y >= H) return;
                for (int x = Math.Max(x0, 0); x <= Math.Min(x1, W - 1); x++) Set(x, y);
            }, Set);
    }

    /// <summary>
    /// 出力の画像（8 ビットにして、1 / SS に BILINEAR（三角形のフィルタ）で縮める）。
    /// LANCZOS は縁の両側に、どちらの色よりも明るい・暗い画素を作る。三角形のフィルタは負の値が無いので、元の色の間に収まる。
    /// </summary>
    public Rgba8Image Image()
    {
        var b = new FloatImage(W, H, data).ToBytes();
        return Raster.ResizeBilinear(b, W / SS, H / SS);
    }
}
