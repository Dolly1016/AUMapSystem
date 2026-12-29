using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using SkiaSharp;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>スクリプトのパターンで、壁と床を塗る。壁は、角から角までの続いた面を 1 枚として描くので、割り付けが角・開口に合う</summary>
sealed class SurfaceScripts(Canvas cv, G openings, G low, string lineColor, double lineWidth, ScriptAssets assets, Action<DiagnosticException> failed)
{
    /// <summary>壁面の割り付けを区切る所（ドアの開口と、低い床まで続く別の壁になる所）</summary>
    readonly G breaks = Shapes.Union([openings, low]).Buffer(1e-4);

    /// <summary>続いた壁面 1 枚。面ごとに、左端からの位置（始点と終点）</summary>
    sealed record Run(double Length, double Height, string Start, string End, List<(double From, double To)> Openings, Dictionary<Shapes.Face, (double A, double B)> At);
    readonly Dictionary<(PatternSet, Run), Rgba8Image?> images = new();
    readonly Dictionary<object, List<Run>> runs = new();
    readonly HashSet<string> reported = new();
    /// <summary>通路の枠。床の割り付けは、枠でも区切る</summary>
    public IReadOnlyList<FramePlace> Frames { get; init; } = [];

    Rgba8Image? Try(Func<Rgba8Image> draw)
    {
        try { return draw(); }
        catch (DiagnosticException e) { if (reported.Add(e.Message)) failed(e); return null; }
    }

    static bool Same(Coordinate a, Coordinate b) => a.Distance(b) < 1e-6;

    List<Run> Runs(IReadOnlyList<Shapes.Face> faces, Func<Coordinate, Coordinate, double> height)
    {
        if (runs.TryGetValue(faces, out var made)) return made;
        static double Angle(Shapes.Face f) => Math.Atan2(f.B.Y - f.A.Y, f.B.X - f.A.X);
        bool Joins(Shapes.Face f, Shapes.Face g) => Same(f.B, g.A) && Math.Abs(Math.IEEERemainder(Angle(g) - Angle(f), 2 * Math.PI)) < Math.PI / 7 && Math.Abs(height(f.A, f.B) - height(g.A, g.B)) < 1e-6;
        var left = faces.ToList();
        made = new();
        while (left.Count > 0)
        {
            var chain = new LinkedList<Shapes.Face>(); chain.AddFirst(left[0]); left.RemoveAt(0);
            for (int i; (i = left.FindIndex(g => Joins(chain.Last!.Value, g))) >= 0; left.RemoveAt(i)) chain.AddLast(left[i]);
            for (int i; (i = left.FindIndex(g => Joins(g, chain.First!.Value))) >= 0; left.RemoveAt(i)) chain.AddFirst(left[i]);
            double length = chain.Sum(f => f.A.Distance(f.B)), at = 0;
            bool flip = chain.Last!.Value.B.X < chain.First!.Value.A.X;   // 見る人から左 → 右にそろえる
            var places = new Dictionary<Shapes.Face, (double, double)>();
            var open = new List<(double From, double To)>();
            foreach (var f in chain)
            {
                double len = f.A.Distance(f.B), a = flip ? length - at : at, b = flip ? length - at - len : at + len;
                places[f] = (a, b);
                var line = Shapes.F.CreateLineString([f.A, f.B]);
                var hit = line.Intersection(breaks);
                for (int k = 0; k < hit.NumGeometries; k++)
                    if (hit.GetGeometryN(k) is LineString { Length: > 0.01 } l)
                    {
                        double p = a + (b - a) * f.A.Distance(l.StartPoint.Coordinate) / len, q = a + (b - a) * f.A.Distance(l.EndPoint.Coordinate) / len;
                        open.Add((Math.Min(p, q), Math.Max(p, q)));
                    }
                at += len;
            }
            string Edge(Coordinate c, bool first) => faces.Any(g => !places.ContainsKey(g) && Same(first ? g.B : g.A, c)) ? "corner" : "side";
            var (s, e) = (Edge(chain.First!.Value.A, true), Edge(chain.Last!.Value.B, false));
            made.Add(new Run(length, height(chain.First.Value.A, chain.First.Value.B), flip ? e : s, flip ? s : e, open.OrderBy(o => o.From).ToList(), places));
        }
        return runs[faces] = made;
    }

    /// <summary>壁面 f の画素の色。faces は、f を含む壁面の一覧（続いた面を見つける）。スクリプトのパターンでなければ null</summary>
    public float[]? Wall(PixelSet m, PatternSet p, Shapes.Face f, IReadOnlyList<Shapes.Face> faces, Func<Coordinate, Coordinate, double> height, string side)
    {
        if (p.Script == null) return null;
        var run = Runs(faces, height).First(r => r.At.ContainsKey(f));
        if (!images.TryGetValue((p, run), out var im)) images[(p, run)] = im = Strip(p.Script, run.Length, run.Height, run.Start, run.End, run.Openings, side);
        var (a, b) = run.At[f];
        bool hangs = f.Quad.EnvelopeInternal.MinY < Math.Min(f.A.Y, f.B.Y) - 1e-6;   // 外に見える壁面の A・B は、上端の辺
        return Sample(m, im, f.A, f.B, a, b, hangs ? run.Height : 0, run.Height);
    }

    /// <summary>足元が a → c の、独立した 1 枚の壁面（低い床まで続く壁）</summary>
    public float[]? Single(PixelSet m, PatternSet p, Coordinate a, Coordinate c, double height)
    {
        if (p.Script == null) return null;
        if (c.X < a.X) (a, c) = (c, a);
        return Sample(m, Strip(p.Script, a.Distance(c), height, "side", "side", [], "inner"), a, c, 0, a.Distance(c), 0, height);
    }

    Rgba8Image? Strip(DrawingScript s, double length, double height, string start, string end, List<(double From, double To)> open, string side) => Try(() => s.Draw(0, 0, length, height, cv.S,
        new Dictionary<string, object?>
        {
            ["length"] = length, ["height"] = height, ["start"] = start, ["end"] = end, ["side"] = side,
            ["openings"] = open.Select(o => new Dictionary<string, object?> { ["from"] = o.From, ["to"] = o.To }).ToList(),
        }, null, lineColor, lineWidth, assets));

    float[] Sample(PixelSet m, Rgba8Image? im, Coordinate a, Coordinate c, double u0, double u1, double foot, double height)
    {
        var o = new float[m.Count * 4];
        double dx = c.X - a.X;
        for (int k = 0; k < m.Count; k++)
        {
            double x = cv.X(m.Index[k] % cv.W), y = cv.Y(m.Index[k] / cv.W), t = Math.Abs(dx) < 1e-9 ? 0 : Math.Clamp((x - a.X) / dx, 0, 1);
            Pick(im, (u0 + (u1 - u0) * t) * cv.S, (height - (y - (a.Y + (c.Y - a.Y) * t)) - foot) * cv.S, o, k * 4);
        }
        return o;
    }

    /// <summary>範囲 e に描いた画像の、画素 m の色</summary>
    public static float[] Place(Canvas cv, PixelSet m, Rgba8Image im, Envelope e)
    {
        int h = (int)Math.Ceiling(e.Height * cv.S - 1e-6);
        var o = new float[m.Count * 4];
        for (int k = 0; k < m.Count; k++) Pick(im, (cv.X(m.Index[k] % cv.W) - e.MinX) * cv.S, h - (cv.Y(m.Index[k] / cv.W) - e.MinY) * cv.S, o, k * 4);
        return o;
    }

    /// <summary>画像の (x, y) の色（隣の画素と混ぜる）。画像が無ければ（スクリプトの失敗）、目立つ色</summary>
    static void Pick(Rgba8Image? im, double x, double y, float[] o, int at)
    {
        if (im == null) { o[at] = 1; o[at + 2] = 1; o[at + 3] = 1; return; }
        x = Math.Clamp(x - 0.5, 0, im.Width - 1); y = Math.Clamp(y - 0.5, 0, im.Height - 1);
        int ix = (int)x, iy = (int)y, jx = Math.Min(ix + 1, im.Width - 1), jy = Math.Min(iy + 1, im.Height - 1);
        float fx = (float)(x - ix), fy = (float)(y - iy);
        for (int c = 0; c < 4; c++)
        {
            float P(int px, int py) => im.Data[(py * im.Width + px) * 4 + c] / 255f;
            o[at + c] = (P(ix, iy) * (1 - fx) + P(jx, iy) * fx) * (1 - fy) + (P(ix, jy) * (1 - fx) + P(jx, jy) * fx) * fy;
        }
    }

    /// <summary>床。region は床の形（ワールド座標）、open は壁の無い縁（開口・ほかの領域と続く所）</summary>
    /// <param name="values">この床で変えた、プロパティの値</param>
    public float[]? Floor(PixelSet m, PatternSet p, Dictionary<string, System.Text.Json.Nodes.JsonNode?>? values, G region, G open)
    {
        if (p.Script == null || m.Count == 0) return null;
        var e = region.EnvelopeInternal;
        var solid = open.Buffer(1e-3);
        var im = Try(() => p.Script.Draw(e.MinX, e.MinY, e.MaxX, e.MaxY, cv.S, new Dictionary<string, object?>
        {
            ["x"] = e.MinX, ["y"] = e.MinY, ["width"] = e.Width, ["height"] = e.Height, ["region"] = ScriptPath.Of(region), ["columns"] = Lines(region, false), ["rows"] = Lines(region, true), ["frames"] = Inside(region).Select(f => new Dictionary<string, object?> { ["path"] = new ScriptLine([(f.From.X, f.From.Y), (f.To.X, f.To.Y)]), ["upright"] = f.Upright, ["end"] = f.End }).ToList(), ["edges"] = (Func<double, ScriptPath[]>)(d => Edges(region, solid, d, false)), ["sides"] = (Func<double, ScriptPath[]>)(d => Edges(region, solid, d, true)),
            ["band"] = (Func<double, double?, Dictionary<string, object?>>)((width, lower) =>
            {
                var band = FloorBand.Of(region, solid, width, lower ?? 0);
                return new() { ["shape"] = ScriptPath.Of(band.Shape), ["sides"] = band.Sides, ["corners"] = band.Corners.Select(c => new Dictionary<string, object?> { ["x"] = c.X, ["y"] = c.Y }).ToList() };
            }),
        }, values, lineColor, lineWidth, assets));
        int h = (int)Math.Ceiling(e.Height * cv.S - 1e-6);
        var o = new float[m.Count * 4];
        for (int k = 0; k < m.Count; k++) Pick(im, (cv.X(m.Index[k] % cv.W) - e.MinX) * cv.S, h - (cv.Y(m.Index[k] / cv.W) - e.MinY) * cv.S, o, k * 4);
        return o;
    }

    /// <summary>
    /// 壁に沿う縁（床の内側へ d だけ入った線）。壁の無い所は除く。sides なら、角ごとに分ける。d が違っても、切れる所は同じ（壁の端の真横）
    /// </summary>
    static ScriptPath[] Edges(G region, G open, double d, bool sides)
    {
        var merger = new NetTopologySuite.Operation.Linemerge.LineMerger();
        merger.Add(region.Boundary.Difference(open));
        var walls = Shapes.F.BuildGeometry(merger.GetMergedLineStrings());
        G rest = walls;
        if (d > 0)
        {
            var near = walls.Buffer(d + 1e-3, new NetTopologySuite.Operation.Buffer.BufferParameters(8, NetTopologySuite.Operation.Buffer.EndCapStyle.Flat, NetTopologySuite.Operation.Buffer.JoinStyle.Mitre, 5));
            merger = new();
            merger.Add(Shapes.BufferMitre(region, -d).Boundary.Intersection(near));
            rest = Shapes.F.BuildGeometry(merger.GetMergedLineStrings());
        }
        var o = new List<ScriptPath>();
        for (int k = 0; k < rest.NumGeometries; k++)
        {
            if (rest.GetGeometryN(k) is not LineString { Length: > 0.02 } l) continue;
            var c = l.Coordinates;
            if (l.IsClosed && Enumerable.Range(1, c.Length - 2).FirstOrDefault(i => Corner(c[i - 1], c[i], c[i + 1])) is > 0 and var first)
                c = [.. c[first..], .. c[1..(first + 1)]];   // 輪は、角から始める
            var p = new SKPath();
            p.MoveTo((float)c[0].X, (float)c[0].Y);
            for (int i = 1; i < c.Length; i++)
            {
                p.LineTo((float)c[i].X, (float)c[i].Y);
                if (i + 1 < c.Length && !(sides && Corner(c[i - 1], c[i], c[i + 1]))) continue;
                if (!sides && l.IsClosed) p.Close();
                o.Add(new(p));
                p = new SKPath(); p.MoveTo((float)c[i].X, (float)c[i].Y);
            }
        }
        return [.. o];
        static bool Corner(Coordinate a, Coordinate b, Coordinate e) =>
            Math.Abs(Math.IEEERemainder(Math.Atan2(e.Y - b.Y, e.X - b.X) - Math.Atan2(b.Y - a.Y, b.X - a.X), 2 * Math.PI)) > Math.PI / 7;
    }

    IEnumerable<FramePlace> Inside(G region) =>
        Frames.Where(f => region.Distance(Shapes.F.CreatePoint(new Coordinate((f.From.X + f.To.X) / 2, (f.From.Y + f.To.Y) / 2))) < 1e-6);

    /// <summary>割り付けの基準の線: 横（縦）の壁のある座標と、床の端。近すぎる物は除く</summary>
    double[] Lines(G region, bool rows)
    {
        var e = region.EnvelopeInternal;
        var (lo, hi) = rows ? (e.MinY, e.MaxY) : (e.MinX, e.MaxX);
        var at = new SortedSet<double>();
        foreach (var q in Shapes.Polys(region))
            foreach (var ring in q.Holes.Prepend(q.Shell))
                for (int i = 0; i + 1 < ring.NumPoints; i++)
                {
                    var (a, b) = (ring.GetCoordinateN(i), ring.GetCoordinateN(i + 1));
                    if (Math.Abs(rows ? a.Y - b.Y : a.X - b.X) < 1e-6 && a.Distance(b) > 0.3) at.Add(Math.Round(rows ? a.Y : a.X, 6));
                }
        // 枠のある所を先に決めて、壁の線はその間に入れる
        var o = new SortedSet<double> { lo, hi };
        foreach (var v in Inside(region).Where(f => f.Upright != rows).Select(f => Math.Round(rows ? f.From.Y : f.From.X, 6)).Order().Concat(at))
            if (o.All(x => Math.Abs(x - v) > 0.35)) o.Add(v);
        return [.. o];
    }
}
