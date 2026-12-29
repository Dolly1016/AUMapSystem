using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 窓を、描いた壁面の上に描く。窓の画像の透き通る所（ガラス）は壁を抜いて、後ろの物が見えるようにする。
/// 画像の外側の透明な所（丸い窓の四隅など）は、壁のまま残す
/// </summary>
static class WindowPainter
{
    const float Clear = 0.02f;

    /// <param name="exterior">外壁の見えている所</param>
    /// <param name="hidden">窓を描かない所（上面とドアの開口）</param>
    public static void Paint(Canvas cv, MapProject project, RoomBuildResult r, G exterior, G hidden, ScriptAssets assets, string lineColor, double lineWidth, string file, DiagnosticLog diags)
    {
        foreach (var same in r.Windows.Where(w => w.Partition == null && w.Pieces.Count > 0).GroupBy(Alike))
        {
            if (Picture(cv, project, same.First(), assets, lineColor, lineWidth, file, diags) is not { } image) continue;
            var around = Around(image);
            foreach (var w in same)
                foreach (var p in w.Pieces)
                {
                    var area = p.Outer ? p.Quad.Intersection(exterior) : p.Quad;
                    Piece(cv, image, around, p, w.Style.Height, cv.Mask(area.Difference(hidden)));
                }
        }
    }

    /// <summary>領域の境界の壁の窓の所の、壁を描く前の画素（ガラスの後ろに見える物）</summary>
    public sealed record Backdrop(WindowShape Window, WindowPiece Piece, PixelSet Pixels, float[] Rgba);

    /// <param name="hidden">窓を描かない所（上面）</param>
    public static List<Backdrop> Behind(Canvas cv, RoomBuildResult r, G hidden) =>
        r.Windows.Where(w => w.Partition != null).SelectMany(w => w.Pieces.Select(p =>
        {
            var m = cv.Mask(p.Quad.Difference(hidden));
            return new Backdrop(w, p, m, Under(cv, m));
        })).ToList();

    /// <summary>領域の境界の壁の窓を、描いた壁面の上に描く。ガラスの後ろには、壁の後ろの床や壁が見える</summary>
    public static void PaintPartitions(Canvas cv, MapProject project, List<Backdrop> windows, ScriptAssets assets, string lineColor, double lineWidth, string file, DiagnosticLog diags)
    {
        foreach (var same in windows.GroupBy(b => Alike(b.Window)))
        {
            if (Picture(cv, project, same.First().Window, assets, lineColor, lineWidth, file, diags) is not { } image) continue;
            var around = Around(image);
            foreach (var b in same) Piece(cv, image, around, b.Piece, b.Window.Style.Height, b.Pixels, b.Rgba);
        }
    }

    /// <summary>半透明な壁を描く。後ろに、描いてある床や壁が見える</summary>
    /// <param name="shown">外壁の見えている所（領域の境界の壁なら null）</param>
    /// <param name="hidden">描かない所（ふつうの壁の上面と、ドアの所）</param>
    public static void Glass(Canvas cv, MapProject project, GlassWall g, IReadOnlyDictionary<Shapes.Face, G>? shown, G hidden, ScriptAssets assets, byte[] line, int linePx, double lineWidth, string file, DiagnosticLog diags)
    {
        if (project.Asset(WindowStyle.Section, g.Window.Type) is not { } asset) return;
        var lineColor = $"#{line[0]:X2}{line[1]:X2}{line[2]:X2}";
        G Seen(Shapes.Face f, G quad) => shown != null && shown.TryGetValue(f, out var s) ? Shapes.SolidIntersection(quad, s) : quad;
        try
        {
            (PixelSet, float[])? flatPixels = null;
            // 壁の上面と、壁の端の面
            var sided = g.Sides.SelectMany(s => s.Pieces).Select(p => p.Face).ToHashSet();
            var flat = Shapes.SolidDifference(Shapes.Union([g.Cap, .. g.Faces.Where(f => !sided.Contains(f)).Select(f => Seen(f, f.Quad))]), hidden);
            if (!flat.IsEmpty)
            {
                var e = flat.EnvelopeInternal;
                var top = Draw(asset.Pack, asset.Item, new(e.Width, e.Height, g.Height, g.Height, "top", g.Style.Shadow, ScriptPath.Of(Shapes.Translate(flat, -e.MinX, -e.MinY))) { Curves = new(g.Place, (x, y) => (x - e.MinX, y - e.MinY), e) }, g.Window.Values, cv.S, assets, lineColor, lineWidth);
                var m = cv.Mask(flat);
                flatPixels = (m, SurfaceScripts.Place(cv, m, top, e));
            }
            // 隣り合う面の境目の画素を 2 回塗らないように、後ろの画素を先に写しておく
            var under = g.Sides.SelectMany(s => s.Pieces).ToDictionary(x => x, x => cv.Mask(Shapes.SolidDifference(Seen(x.Face, x.Piece.Quad), hidden)) is var m ? (Mask: m, Pixels: Under(cv, m)) : default);
            if (flatPixels is var (whole, painted))
                flatPixels = Filled(cv, whole, painted, under.Values.SelectMany(u => u.Mask.Index).ToHashSet(), cv.Mask(Shapes.SolidDifference(Shapes.BufferMitre(Shapes.Union([flat, .. under.Keys.Select(x => Seen(x.Face, x.Piece.Quad))]).Buffer(0.01), -0.01), hidden)));
            foreach (var side in g.Sides)
            {
                var ends = side.Top.Prepend((-1, side.Top[0].H)).Append((side.Length + 1, side.Top[^1].H)).ToList();
                var shape = new ScriptPath().move(-1, -1);
                foreach (var (u, h) in ends) shape.line(u, h);
                shape.line(side.Length + 1, -1).close();
                var image = Draw(asset.Pack, asset.Item, new(side.Length, side.Height, 0, g.Height, side.Outer ? "outer" : "inner", g.Style.Shadow, shape, new(ends), new([(0, 0), (side.Length, 0)]), side.Joined, g.Style.InnerLines) { Curves = Unrolled(side, g.Place) }, g.Window.Values, cv.S, assets, lineColor, lineWidth);
                var around = new bool[image.Width * image.Height];
                foreach (var x in side.Pieces) Piece(cv, image, around, x.Piece, side.Height, under[x].Mask, under[x].Pixels);
            }
            if (flatPixels is var (cap, colors)) Over(cv, under.Values.SelectMany(u => u.Mask.Index).ToHashSet(), cap, colors);
        }
        catch (DiagnosticException e) { diags.Add(e, file, g.Pointer + "/type"); return; }
        var color = LineColor(project, g.Window.Type) ?? line;
        var parts = RoomRenderer.SmoothGroups(g.Faces).Select(x => shown == null ? x : Shapes.SolidIntersection(x, Shapes.Union([.. g.Faces.Select(f => Seen(f, f.Quad))]))).Append(g.Cap);
        foreach (var part in g.Style.InnerLines ? parts : [Shapes.Union(parts.Select(p => p.Buffer(1e-4)))])
            cv.Outline(Shapes.SolidDifference(part, hidden), color, linePx);
    }

    static float[] Under(Canvas cv, PixelSet m)
    {
        var under = new float[m.Count * 4];
        for (int k = 0; k < m.Count; k++) Array.Copy(cv.Rgba, m.Index[k] * 4, under, k * 4, 4);
        return under;
    }

    /// <summary>曲がった壁で、上面にも壁面にも入らない境目の画素を、隣の上面の色で埋める</summary>
    static (PixelSet, float[]) Filled(Canvas cv, PixelSet flat, float[] colors, HashSet<int> faces, PixelSet all)
    {
        var at = new Dictionary<int, int>(flat.Count);
        for (int k = 0; k < flat.Count; k++) at[flat.Index[k]] = k;
        var from = new SortedDictionary<int, int>(at);
        foreach (int i in all.Index)
        {
            if (at.ContainsKey(i) || faces.Contains(i)) continue;
            foreach (int next in new[] { i - cv.W, i + cv.W, i - 1, i + 1 })
                if (at.TryGetValue(next, out int k)) { from[i] = k; break; }
        }
        if (from.Count == flat.Count) return (flat, colors);
        var filled = new float[from.Count * 4];
        int n = 0;
        foreach (int k in from.Values) Array.Copy(colors, k * 4, filled, n++ * 4, 4);
        return (new([.. from.Keys]), filled);
    }

    /// <summary>描いてある画素の上に重ねる</summary>
    /// <param name="skip">重ねない画素（ほかの面で塗った所）</param>
    static void Over(Canvas cv, IReadOnlySet<int> skip, PixelSet m, float[] colors)
    {
        for (int k = 0; k < m.Count; k++)
        {
            if (skip.Contains(m.Index[k])) { Array.Copy(cv.Rgba, m.Index[k] * 4, colors, k * 4, 4); continue; }
            int at = m.Index[k] * 4;
            float a = colors[k * 4 + 3], back = cv.Rgba[at + 3] * (1 - a), alpha = a + back;
            for (int i = 0; i < 3; i++) colors[k * 4 + i] = alpha > 0 ? (colors[k * 4 + i] * a + cv.Rgba[at + i] * back) / alpha : 0;
            colors[k * 4 + 3] = alpha;
        }
        cv.Paint(m, colors);
    }

    /// <summary>並べた窓は、同じ画像を使う</summary>
    static (string, double, bool?) Alike(WindowShape w) => (w.Pointer, w.WallHeight, w.Pieces.FirstOrDefault()?.Outer);

    static Rgba8Image? Picture(Canvas cv, MapProject project, WindowShape w, ScriptAssets assets, string lineColor, double lineWidth, string file, DiagnosticLog diags)
    {
        if (project.Asset(WindowStyle.Section, w.Window.Type) is not { } asset) return null;
        var s = w.Style;
        try { return Draw(asset.Pack, asset.Item, new(s.Width, s.Height, s.Bottom, w.WallHeight, w.Pieces[0].Outer ? "outer" : "inner", s.Shadow, ShapeOf(s)), w.Window.Values, cv.S, assets, lineColor, lineWidth); }
        catch (DiagnosticException e) { diags.Add(e, file, w.Pointer + "/type"); return null; }
    }

    /// <summary>窓の形（四角でない窓）</summary>
    static ScriptPath? ShapeOf(WindowStyle s)
    {
        if (s.Shape is not { } points) return null;
        var path = new ScriptPath();
        foreach (var (p, i) in points.Select((p, i) => (p, i))) { if (i == 0) path.move(p.X * s.Width, p.Y * s.Height); else path.line(p.X * s.Width, p.Y * s.Height); }
        return path.close();
    }

    /// <summary>曲線の天井に載せる面 1 枚の画像（area の範囲）</summary>
    public static Rgba8Image? Pane(MapProject project, CeilingShape c, G area, double scale, ScriptAssets assets, string lineColor, double lineWidth, string file, DiagnosticLog diags)
    {
        if (project.Asset(WindowStyle.Section, c.Ceiling.Window) is not { } asset || area.IsEmpty) return null;
        var e = c.Area.EnvelopeInternal;
        G At(G g) => Shapes.Translate(g, -e.MinX, -e.MinY);
        ScriptLine Line(IEnumerable<NetTopologySuite.Geometries.Coordinate> points) => new(points.Select(p => (p.X - e.MinX, p.Y - e.MinY)));
        var top = Line(c.Top);
        var foot = Line(c.Faces.SelectMany(f => f.A.X < f.B.X ? new[] { f.A, f.B } : [f.B, f.A]).OrderBy(p => p.X).DistinctBy(p => (Math.Round(p.X, 6), Math.Round(p.Y, 6))));
        try { return Draw(asset.Pack, asset.Item, new(e.Width, e.Height, c.Faces.Count == 0 ? 0 : c.Lifts[0], c.Lifts[0] + c.Height, "ceiling", c.Cap, ScriptPath.Of(At(area)), top, foot), c.Ceiling.Values, scale, assets, lineColor, lineWidth); }
        catch (DiagnosticException x) { diags.Add(x, file, $"/ceilings/{c.Index}/window"); return null; }
    }

    /// <summary>アセットに書いた輪郭線の色</summary>
    public static byte[]? LineColor(MapProject project, string? reference) =>
        project.AssetType(WindowStyle.Section, reference)?.Def["lineColor"].Text() is { } written && MapColor.TryParse(written, out var c) ? c.Select(v => (byte)Math.Round(v * 255)).ToArray() : null;

    /// <summary>描く板。Shape が無ければ、長さ × 高さの四角。Top・Foot は、曲線の天井に載せる面と、壁の全体に広げた窓の、上と下の線。Joined は、左と右で同じ窓へ続くか。InnerLines は、上の線を引くか</summary>
    sealed record Board(double Length, double Height, double Bottom, double WallHeight, string Side, bool Shadow, ScriptPath? Shape = null, ScriptLine? Top = null, ScriptLine? Foot = null, (bool Left, bool Right) Joined = default, bool InnerLines = true)
    {
        /// <summary>描いた線の置き方（書かなければ、板の全体に対する割合）</summary>
        public CurveBoard? Curves { get; init; }
    }

    /// <summary>壁面の片側を 1 枚に広げた板で、描いた線を置く所。Piece の逆</summary>
    static CurveBoard Unrolled(GlassSide side, Func<RoomPoint, RoomPoint> place)
    {
        var pieces = side.Pieces.Select(p => p.Piece).OrderBy(p => p.A.X).ToList();
        var area = Shapes.Union(pieces.Select(p => p.Quad)).EnvelopeInternal;
        return new(place, (x, y) =>
        {
            var p = pieces.LastOrDefault(p => p.A.X <= x) ?? pieces[0];
            double t = (x - p.A.X) / (p.B.X - p.A.X), on = Math.Clamp(t, 0, 1);
            // 壁面の外は、同じ高さのまま横へ延ばす
            return (p.From + (p.To - p.From) * on + (t - on) * (p.B.X - p.A.X), y - (p.A.Y + (p.B.Y - p.A.Y) * on));
        }, area);
    }

    /// <summary>窓 1 つの画像</summary>
    static Rgba8Image Draw(AssetPack pack, AssetItem item, Board w, Dictionary<string, JsonNode?>? values, double scale, ScriptAssets assets, string lineColor, double lineWidth)
    {
        var def = item.Def;
        double length = w.Length, height = w.Height;
        lineColor = ScriptProperties.LineColor(def) ?? lineColor;
        // 標準の描き方の値。スクリプトでも、同じ名前のプロパティは標準の描き方に効く
        var curves = w.Curves ?? CurveBoard.Of(0, 0, length, height);
        var look = WindowStyle.Standard.Merge(WindowStyle.Standard.Known(ScriptProperties.Of(pack, WindowStyle.Section, def).Merge(def["values"] as JsonObject)), WindowStyle.Standard.Known(values));
        var standard = new ScriptWindow(length, height, look, lineColor, lineWidth, w.Shape, w.Top) { Tone = ScriptCurve.Of(look["tone"], curves), Flat = w.Side == "top", Joined = w.Joined, InnerLines = w.InnerLines };
        if (DrawingScript.Of(pack, def, $"{pack.Id}/{item.Name}") is { } script)
            return script.Draw(0, 0, length, height, scale, new Dictionary<string, object?>
            {
                ["length"] = length, ["height"] = height, ["bottom"] = w.Bottom, ["wallHeight"] = w.WallHeight, ["side"] = w.Side, ["shadow"] = w.Shadow, ["window"] = standard,
                ["shape"] = w.Shape ?? standard.Rectangle(), ["top"] = w.Top, ["foot"] = w.Foot,
            }, values, lineColor, lineWidth, assets, g => standard.Canvas = g, curves);
        using var g = new ScriptCanvas(0, 0, length, height, scale, pack.Read, lineColor, lineWidth);
        standard.Canvas = g;
        if (!standard.Flat && def["image"].Text() is { } picture)
        {
            if (pack.Read(picture) == null) throw new DiagnosticException(DiagnosticCode.AssetImageMissing, new { pack = pack.Id, image = picture });
            if (w.Shape != null) g.clip(w.Shape, () => g.image(picture, 0, 0, length, height)); else g.image(picture, 0, 0, length, height);
        }
        else standard.draw();
        return g.Image();
    }

    /// <summary>窓の形の外: 画像の縁とつながった透明な所と、そこから不透明になっていく縁の画素</summary>
    static bool[] Around(Rgba8Image im)
    {
        int w = im.Width, h = im.Height;
        var seen = new bool[w * h];
        var next = new Queue<(int At, int Alpha, int Left)>();
        const int Soft = 3, Rise = 4;
        void Visit(int x, int y, int from, int left)
        {
            if (x < 0 || y < 0 || x >= w || y >= h || seen[y * w + x]) return;
            int alpha = im.Data[(y * w + x) * 4 + 3];
            bool clear = alpha <= Clear * 255;
            if (!clear && (left == 0 || alpha < from + Rise)) return;
            seen[y * w + x] = true;
            next.Enqueue((y * w + x, alpha, clear ? Soft : left - 1));
        }
        for (int x = 0; x < w; x++) { Visit(x, 0, 0, Soft); Visit(x, h - 1, 0, Soft); }
        for (int y = 0; y < h; y++) { Visit(0, y, 0, Soft); Visit(w - 1, y, 0, Soft); }
        while (next.TryDequeue(out var q))
        {
            int x = q.At % w, y = q.At / w;
            Visit(x - 1, y, q.Alpha, q.Left); Visit(x + 1, y, q.Alpha, q.Left); Visit(x, y - 1, q.Alpha, q.Left); Visit(x, y + 1, q.Alpha, q.Left);
        }
        return seen;
    }

    /// <param name="behind">ガラスの後ろに見える画素（null なら、ガラスは透き通ったまま）</param>
    static void Piece(Canvas cv, Rgba8Image im, bool[] around, WindowPiece p, double height, PixelSet m, float[]? behind = null)
    {
        var o = new float[m.Count * 4];
        double dx = p.B.X - p.A.X;
        Span<double> c = stackalloc double[4];
        for (int k = 0; k < m.Count; k++)
        {
            double x = cv.X(m.Index[k] % cv.W), y = cv.Y(m.Index[k] / cv.W), t = Math.Clamp((x - p.A.X) / dx, 0, 1);
            double u = Math.Clamp((p.From + (p.To - p.From) * t) * cv.S - 0.5, 0, im.Width - 1), v = Math.Clamp((height - (y - (p.A.Y + (p.B.Y - p.A.Y) * t))) * cv.S - 0.5, 0, im.Height - 1);
            int ix = (int)u, iy = (int)v;
            double fx = u - ix, fy = v - iy;
            c.Clear();
            foreach (var (jx, jy, share) in new[] { (ix, iy, (1 - fx) * (1 - fy)), (ix + 1, iy, fx * (1 - fy)), (ix, iy + 1, (1 - fx) * fy), (ix + 1, iy + 1, fx * fy) })
            {
                if (share <= 0) continue;
                int at = (Math.Min(jy, im.Height - 1) * im.Width + Math.Min(jx, im.Width - 1)) * 4;
                double a = im.Data[at + 3] / 255.0 * share;
                for (int i = 0; i < 3; i++) c[i] += im.Data[at + i] / 255.0 * a;
                c[3] += a;
            }
            bool blend = around[(int)Math.Round(v) * im.Width + (int)Math.Round(u)];
            for (int i = 0; i < 3; i++)
                o[k * 4 + i] = blend ? (float)(c[i] + cv.Rgba[m.Index[k] * 4 + i] * (1 - c[3])) : c[3] > 0 ? (float)(c[i] / c[3]) : 0;
            if (!blend && behind != null)
            {
                double back = behind[k * 4 + 3] * (1 - c[3]), alpha = c[3] + back;
                for (int i = 0; i < 3; i++) o[k * 4 + i] = alpha > 0 ? (float)((c[i] + behind[k * 4 + i] * back) / alpha) : 0;
                o[k * 4 + 3] = (float)alpha;
                continue;
            }
            o[k * 4 + 3] = blend ? (float)(c[3] + cv.Rgba[m.Index[k] * 4 + 3] * (1 - c[3])) : (float)c[3];
        }
        cv.Paint(m, o);
    }
}
