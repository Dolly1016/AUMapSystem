using AUMapSystem.Core;
using AUMapSystem.Geometry;
using Jint;
using Jint.Native;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>概形の辺の線分 1 本（曲線は折れ線にした後）。床を左手に見て A から B へ進む</summary>
/// <param name="Index">辺の番号（頂点の番号）</param>
/// <param name="Height">壁の高さ（壁なしなら 0）</param>
/// <param name="Width">壁の厚さ（壁なしなら 0）</param>
sealed record EdgeSegment(int Index, Coordinate A, Coordinate B, double Height, double Width, bool Open)
{
    double Length => A.Distance(B);
    /// <summary>外向きの法線</summary>
    public double Nx => (B.Y - A.Y) / Length;
    public double Ny => (A.X - B.X) / Length;
    public bool North => Ny > 0.02;
    public LineString Base { get; } = Shapes.F.CreateLineString([A, B]);
    /// <summary>天井の内側の縁になる線（北を向く辺は、壁の高さだけ上）</summary>
    public LineString Top => North ? Shapes.F.CreateLineString([Up(A), Up(B)]) : Base;
    public Coordinate Up(Coordinate c) => new(c.X, c.Y + Height);
}

/// <summary>同じ設定の、壁なしの辺が続く所</summary>
/// <param name="Start">始点の側の端（"wall" か "open"）</param>
sealed record EdgeRun(List<EdgeSegment> Edges, string Start, string End)
{
    public Coordinate[] Line => [.. Edges.Select(e => e.A), Edges[^1].B];
}

/// <summary>辺ごとに厚さの違う壁の天井と、壁の無い辺のそばの壁の端</summary>
/// <remarks>厚さがどの辺も同じで、壁の無い辺も無ければ使わない（Shapes.BufferMitre と同じ形になる）</remarks>
sealed class EdgeWalls(G room, List<EdgeSegment> edges)
{
    const double Near = 1e-6;

    /// <summary>天井の外側の縁まで（部屋の形を含む）。scale は厚さに掛ける割合</summary>
    /// <param name="ends">壁の無い辺の隣で、壁の端を作るか</param>
    public G Around(double scale = 1, bool ends = true)
    {
        var shape = Widen(room, (a, b, nx, ny) => WidthOf(a, b, nx, ny) * scale);
        if (!ends) return shape;
        foreach (var e in WallEnds())
        {
            var strip = e.Strip(e.Edge.Width * scale);
            // 上の端は、壁の高さだけ上まで続く（壁の天井は、足元より壁の高さだけ上に見える）。下の端は、その分だけ下が壁の端の面になる
            shape = e.Upper ? Shapes.Union([shape, strip]) : Shapes.Union([shape.Difference(e.Strip(e.Edge.Width * scale + 1e-4)), room]);
        }
        return shape;
    }

    /// <summary>壁の無い辺に接する、縦の壁の端</summary>
    public sealed record WallEnd(EdgeSegment Edge, Coordinate At, bool Upper)
    {
        public G Strip(double width) => Shapes.Quad(At, Edge.Up(At), Out(Edge.Up(At), width), Out(At, width));
        Coordinate Out(Coordinate c, double w) => new(Math.Round(c.X + Edge.Nx * w, 9), Math.Round(c.Y + Edge.Ny * w, 9));
    }

    public IEnumerable<WallEnd> WallEnds()
    {
        for (int i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (e.Open || Math.Abs(e.Ny) >= 0.5) continue;
            bool down = e.B.Y < e.A.Y;
            if (edges[(i + 1) % edges.Count].Open) yield return new(e, e.B, !down);
            if (edges[(i - 1 + edges.Count) % edges.Count].Open) yield return new(e, e.A, down);
        }
    }

    /// <summary>
    /// 外周の壁を、足元の形と高さで表す。天井は、画像では足元より壁の高さだけ上に見えるので、その分だけ下ろす
    /// </summary>
    public List<WallSolid> Solids()
    {
        var list = new List<WallSolid>();
        foreach (var height in edges.Where(e => !e.Open).Select(e => e.Height).Distinct())
        {
            G top = Shapes.SolidDifference(Widen(room, (a, b, nx, ny) => Owner(a, b, nx, ny) is var e && e.Height == height ? e.Width : 0), room);
            foreach (var e in WallEnds().Where(e => e.Edge.Height == height))
                top = e.Upper ? Shapes.Union([top, e.Strip(e.Edge.Width)]) : Shapes.SolidDifference(top, e.Strip(e.Edge.Width + 1e-4));
            if (!top.IsEmpty) list.Add(new(Shapes.Translate(top, 0, -height), height));
        }
        return list;
    }

    /// <summary>
    /// 壁なしの辺のうち、壁の脇になっている所（床の上の位置で）。ここには柵も床の縁も付かない。
    /// 南を向く壁では、天井の内側の縁から壁の足元まで（壁の陰の床と、壁の厚み）
    /// </summary>
    public G Beside() => Shapes.Union([.. Solids().Select(s => s.Foot),
        .. edges.Where(e => !e.Open && e.Ny < -0.5).Select(e => { double d = e.Width / -e.Ny + e.Height; return (G)Shapes.Quad(e.A, e.B, new(e.B.X, e.B.Y - d), new(e.A.X, e.A.Y - d)).Buffer(0); })]);

    /// <summary>部屋の形の縁の線分（外向きの法線 nx, ny）の外に付く、天井の幅</summary>
    double WidthOf(Coordinate a, Coordinate b, double nx, double ny) => Owner(a, b, nx, ny).Width;

    /// <summary>部屋の形の縁の線分の外に立つ壁の辺（壁なしの辺なら、幅は 0）</summary>
    internal EdgeSegment Owner(Coordinate a, Coordinate b, double nx, double ny)
    {
        var mid = Shapes.F.CreatePoint(new Coordinate((a.X + b.X) / 2, (a.Y + b.Y) / 2));
        double Facing(EdgeSegment e) => e.Nx * nx + e.Ny * ny;
        if (edges.FirstOrDefault(e => Facing(e) > 0.5 && e.Top.Distance(mid) < Near) is { } own) return own;
        // 北を向く壁面の、左右の端の縦の縁: 隣の辺の壁が続く。壁が無ければ、そこで終わる
        if (Math.Abs(nx) > 0.9)
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (!e.North) continue;
                foreach (var (c, step) in new[] { (e.A, -1), (e.B, 1) })
                {
                    if (Math.Abs(mid.X - c.X) > Near || mid.Y < c.Y - Near || mid.Y > c.Y + e.Height + Near) continue;
                    var next = edges[(i + step + edges.Count) % edges.Count];
                    return !next.Open && next.North && next.Height <= e.Height ? e : next;
                }
            }
        return edges.MinBy(e => e.Top.Distance(mid) + (Facing(e) > 0 ? 0 : 1000))!;
    }

    /// <summary>形の縁の線分ごとに、幅だけ外へ広げた形。角は、両側の線を延ばして交わる所まで（留め継ぎ）</summary>
    public static G Widen(G shape, Func<Coordinate, Coordinate, double, double, double> width)
    {
        var parts = new List<G> { shape };
        foreach (var ring in Shapes.RingsRegionLeft(shape))
        {
            var segs = new List<Side>();
            for (int i = 0; i + 1 < ring.Length; i++)
            {
                var (a, b) = (ring[i], ring[i + 1]);
                double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
                if (len < Shapes.Eps) continue;
                segs.Add(new(a, b, dy / len, -dx / len, width(a, b, dy / len, -dx / len)));
            }
            for (int i = 0; i < segs.Count; i++)
            {
                var s = segs[i];
                if (s.W <= 1e-9) continue;
                var p = Corner(segs[(i - 1 + segs.Count) % segs.Count], s, s.A, s);
                var q = Corner(s, segs[(i + 1) % segs.Count], s.B, s);
                parts.Add(Shapes.Polygon([(s.A.X, s.A.Y), (s.B.X, s.B.Y), (q.X, q.Y), (p.X, p.Y)]).Buffer(0));
            }
        }
        return Shapes.Union(parts);
    }

    /// <summary>同じ設定（key）の壁なしの辺が続く所を、1 本ずつの線にする。key が null の辺は含めない</summary>
    public static List<EdgeRun> Runs(List<EdgeSegment> segments, Func<EdgeSegment, string?> key)
    {
        int n = segments.Count;
        var keys = segments.Select(s => s.Open ? key(s) : null).ToArray();
        bool whole = keys.All(k => k != null && k == keys[0]);
        string End(int k) => segments[(k + n) % n].Open ? "open" : "wall";
        var o = new List<EdgeRun>();
        for (int i = 0; i < n; i++)
        {
            if (keys[i] == null || !whole && keys[(i - 1 + n) % n] == keys[i] || whole && i > 0) continue;
            int count = 1;
            while (count < n && keys[(i + count) % n] == keys[i]) count++;
            var run = Enumerable.Range(i, count).Select(k => segments[k % n]).ToList();
            o.Add(new(run, whole ? "open" : End(i - 1), whole ? "open" : End(i + count)));
        }
        return o;
    }

    /// <summary>線を、進む向きの右へ width だけ寄せる（角は留め継ぎ）</summary>
    public static Coordinate[] Offset(Coordinate[] line, double width)
    {
        if (width == 0 || line.Length < 2) return line;
        var segs = Enumerable.Range(0, line.Length - 1).Where(i => line[i].Distance(line[i + 1]) > 1e-9).Select(i =>
        {
            var (a, b) = (line[i], line[i + 1]);
            double l = a.Distance(b);
            return new Side(a, b, (b.Y - a.Y) / l, (a.X - b.X) / l, width);
        }).ToList();
        bool closed = line[0].Distance(line[^1]) < 1e-9;
        var last = closed ? Corner(segs[^1], segs[0], segs[0].A, segs[0]) : null;
        return [last ?? Corner(segs[0], segs[0], segs[0].A, segs[0]), .. segs.Skip(1).Select((s, i) => Corner(segs[i], s, s.A, s)), last ?? Corner(segs[^1], segs[^1], segs[^1].B, segs[^1])];
    }

    readonly record struct Side(Coordinate A, Coordinate B, double Nx, double Ny, double W);

    /// <summary>角 at での、線分 of の外の点。両側の外の線の交点。まっすぐ続く所・鋭すぎる角・隣に幅が無い所は、線分の法線の先</summary>
    static Coordinate Corner(Side u, Side v, Coordinate at, Side of)
    {
        double det = u.Nx * v.Ny - u.Ny * v.Nx;
        var plain = new Coordinate(Math.Round(at.X + of.Nx * of.W, 9), Math.Round(at.Y + of.Ny * of.W, 9));
        if (Math.Abs(det) < 1e-3 || Math.Min(u.W, v.W) < 1e-9) return plain;
        // n_u・d = w_u、n_v・d = w_v
        double x = (u.W * v.Ny - v.W * u.Ny) / det, y = (u.Nx * v.W - v.Nx * u.W) / det;
        return Math.Sqrt(x * x + y * y) > 5 * Math.Max(u.W, v.W) ? plain : new Coordinate(Math.Round(at.X + x, 9), Math.Round(at.Y + y, 9));
    }
}

/// <summary>壁の無い辺の、床の縁。Top は縁の上の面、Faces は手前の側面、Lit は側面のうち明るい上の部分</summary>
/// <param name="Drawing">スクリプトで描く縁（同じ設定の辺が続く所ごと）。無ければ、上の面と側面を Color で塗る</param>
public sealed record FloorRimShape(G Top, List<Shapes.Face> Faces, G Lit, string? Color, FloorRimDrawing? Drawing = null)
{
    /// <summary>床の縁を、同じ色ごと（スクリプトで描く物は、続く所ごと）に作る</summary>
    internal static List<FloorRimShape> Build(MapProject project, G floor, List<EdgeSegment> edges, Func<int, FloorRim?> rimOf, G beside)
    {
        if (edges.All(e => !e.Open || rimOf(e.Index) == null)) return [];
        var styles = edges.Where(e => e.Open).Select(e => e.Index).Distinct().Where(i => rimOf(i) != null).ToDictionary(i => i, i => FloorRimStyle.Of(project, rimOf(i)!));
        FloorRimStyle? Rim(EdgeSegment e) => e.Open ? styles.GetValueOrDefault(e.Index) : null;
        // 縁の組: スクリプトで描く物は続く所ごと、ほかは色ごと
        var drawings = new Dictionary<string, FloorRimDrawing>();
        var groups = new Dictionary<EdgeSegment, string>(ReferenceEqualityComparer.Instance);
        foreach (var run in EdgeWalls.Runs(edges, e => rimOf(e.Index) is { } r && project.Asset(FloorRimStyle.Section, r.Type) is { } a && ScriptProperties.FileOf(a.Item.Def) != null ? ModelJson.Write(r) : null))
        {
            var rim = rimOf(run.Edges[0].Index)!;
            var (pack, item) = project.Asset(FloorRimStyle.Section, rim.Type)!.Value;
            var key = $"script {drawings.Count}";
            drawings[key] = new(DrawingScript.Of(pack, item.Def, $"{pack.Id}/{item.Name}")!, rim.Values, Rim(run.Edges[0])!, run.Line, run.Start, run.End, $"/outline/vertices/{run.Edges[0].Index}/edge/floorRim");
            foreach (var e in run.Edges) groups[e] = key;
        }
        string Group(EdgeSegment e) => groups.GetValueOrDefault(e) ?? Rim(e)!.Color ?? "";
        EdgeSegment? Of(Coordinate a, Coordinate b, double nx, double ny, double reach)
        {
            var mid = Shapes.F.CreatePoint(new Coordinate((a.X + b.X) / 2, (a.Y + b.Y) / 2));
            var best = edges.Where(e => e.Nx * nx + e.Ny * ny > 0.5).MinBy(e => e.Base.Distance(mid));
            return best != null && best.Base.Distance(mid) <= reach ? best : null;
        }
        var tops = edges.Where(e => Rim(e) != null).Select(Group).Distinct()
            .ToDictionary(c => c, c => EdgeWalls.Widen(floor, (a, b, nx, ny) => Of(a, b, nx, ny, 1e-4) is { } e && Rim(e) is { } r && Group(e) == c ? r.Width : 0).Difference(beside));
        var all = Shapes.Union([floor, .. tops.Values]);
        double widest = edges.Max(e => Rim(e)?.Width ?? 0);
        // 縁の手前の線分ごとに、一番近い辺の側面を下げる。縁の横の端も、手前を向くので側面になる
        EdgeSegment? Near(Coordinate a, Coordinate b)
        {
            var mid = Shapes.F.CreatePoint(new Coordinate((a.X + b.X) / 2, (a.Y + b.Y) / 2));
            if (edges.Any(e => Rim(e) == null && e.Base.Distance(mid) < 1e-6)) return null;
            var best = edges.Where(e => Rim(e) != null).MinBy(e => e.Base.Distance(mid))!;
            return best.Base.Distance(mid) <= 1.5 * widest + 1e-4 ? best : null;
        }
        return tops.Select(t =>
        {
            List<Shapes.Face> Side(double part) => Shapes.ExtrudeEdges(all, -1, (a, b) => Near(a, b) is { } e && Group(e) == t.Key ? Rim(e)!.Height * part : 0);
            var drawing = drawings.GetValueOrDefault(t.Key);
            var color = drawing != null ? drawing.Style.Color : t.Key == "" ? null : t.Key;
            return new FloorRimShape(t.Value.Difference(floor), Side(1), Shapes.Union(Side(0.6).Select(f => (G)f.Quad)), color, drawing);
        }).ToList();
    }
}

/// <summary>スクリプトで描く床の縁 1 本</summary>
/// <param name="Line">床の側の線（進む向きの右が外）</param>
/// <param name="Pointer">診断に書く場所</param>
public sealed record FloorRimDrawing(DrawingScript Script, IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonNode?>? Values, FloorRimStyle Style, Coordinate[] Line, string Start, string End, string Pointer)
{
    /// <summary>線を付ける所のために、縁と側面の外にも描ける幅（縁の線の太さの倍数）</summary>
    const double Reach = 1.5;

    /// <summary>
    /// 縁と側面を描く。スクリプトに渡す物:
    ///   edge・outer  床の側の線と、外側の線    top  縁の上の面    width・height・color・start・end
    ///   body(inset, cut)  床と縁を合わせた形の、外側を inset だけ内側へ寄せて、手前のまっすぐな所をさらに cut だけ切り落とした形
    ///   sweep(at, from, to)  側面の形。at(t) は、上から t（0〜1）の所の断面を { inset, cut, down }（down は下へずらす長さ）で返す。from から to までの断面を合わせた形になる
    /// 床の上と、ほかの縁の上には描かれない。床との境の線は、この後で引く
    /// </summary>
    internal void Draw(Canvas cv, FloorRimShape shape, G floor, G others, string color, string lineColor, double lineWidth, ScriptAssets assets)
    {
        var area = Shapes.Union([shape.Top, .. shape.Faces.Select(f => (G)f.Quad)]);
        if (area.IsEmpty) return;
        area = area.Buffer(lineWidth * Reach);
        // 画素の境にそろえる（縮めたり、ずらしたりせずに重ねる）
        var e = area.EnvelopeInternal;
        int c0 = Math.Max(0, (int)Math.Floor((e.MinX - cv.MinX) * cv.S)), r0 = Math.Max(0, (int)Math.Floor((cv.MaxY - e.MaxY) * cv.S));
        int c1 = Math.Min(cv.W, (int)Math.Ceiling((e.MaxX - cv.MinX) * cv.S)), r1 = Math.Min(cv.H, (int)Math.Ceiling((cv.MaxY - e.MinY) * cv.S));
        if (c1 <= c0 || r1 <= r0) return;
        double x0 = cv.MinX + c0 / cv.S, y0 = cv.MaxY - r1 / cv.S, x1 = cv.MinX + c1 / cv.S, y1 = cv.MaxY - r0 / cv.S;

        var outer = EdgeWalls.Offset(Line, Style.Width);
        double near = Style.Width + Style.Height + 1;
        var body = Shapes.Union([floor, shape.Top]).Intersection(Shapes.Box(x0 - near, y0 - near, x1 + near, y1 + near));
        var image = Script.Draw(x0, y0, x1, y1, cv.S, new Dictionary<string, object?>
        {
            ["edge"] = new ScriptLine(Line.Select(c => (c.X, c.Y))), ["outer"] = new ScriptLine(outer.Select(c => (c.X, c.Y))), ["top"] = ScriptPath.Of(shape.Top),
            ["width"] = Style.Width, ["height"] = Style.Height, ["color"] = color, ["start"] = Start, ["end"] = End,
            ["body"] = (Func<double, double, ScriptPath>)((inset, cut) => ScriptPath.Of(Body(body, outer, inset, cut))),
            ["sweep"] = (Func<JsValue, double, double, ScriptPath>)((at, from, to) =>
            {
                int n = Math.Clamp((int)Math.Ceiling(Style.Height * Math.Abs(to - from) * SlicesPerUnit), 1, MaxSlices);
                var all = Shapes.Union(Enumerable.Range(0, n + 1).Select(i =>
                {
                    var s = at.Call(from + (to - from) * i / n).AsObject();
                    double Number(string key) => s.Get(key) is { } v && v.IsNumber() ? v.AsNumber() : 0;
                    return Shapes.Translate(Body(body, outer, Number("inset"), Number("cut")), 0, -Number("down"));
                }));
                // 断面の間の細かい段をならす（縁の線がとがらないように）
                return ScriptPath.Of(NetTopologySuite.Simplify.TopologyPreservingSimplifier.Simplify(all, 0.5 / SlicesPerUnit));
            }),
        }, Values, lineColor, lineWidth, assets);
        cv.Overlay(image, c0, r0, cv.Mask(Shapes.SolidDifference(area, Shapes.Union([floor, others]))));
    }

    /// <summary>sweep の断面の細かさ（高さ 1 あたりの数）と、数の上限</summary>
    const int SlicesPerUnit = 200, MaxSlices = 200;

    /// <summary>手前を向くまっすぐな線とみなす長さ</summary>
    const double Straight = 0.1;

    static G Body(G body, Coordinate[] outer, double inset, double cut)
    {
        if (inset > 1e-9) body = Shapes.SolidDifference(body, Shapes.BufferLineFlat(Shapes.F.CreateLineString(outer), inset));
        if (cut <= 1e-9) return body;
        for (int i = 0; i + 1 < outer.Length; i++)
        {
            var (a, b) = (outer[i], outer[i + 1]);
            if (b.X - a.X < Straight || Math.Abs(b.Y - a.Y) > 1e-3 * (b.X - a.X)) continue;   // 進む向きの右が外なので、手前の線は左から右へ進む
            double y = Math.Min(a.Y, b.Y) + inset;
            // 両隣の曲線も、同じ高さで切れるように、線とつながっている所を両側へ広げて切り落とす
            var strip = body.Intersection(Shapes.Box(a.X - 1, y - cut, b.X + 1, y + cut));
            var line = Shapes.F.CreateLineString([new(a.X, y + cut / 2), new(b.X, y + cut / 2)]);
            foreach (var p in Shapes.Polys(strip).Where(p => p.Intersects(line)).ToList()) body = Shapes.SolidDifference(body, p.Buffer(1e-5));   // ごくわずかに広げて、幅の無いとげを残さない
        }
        return body;
    }
}
