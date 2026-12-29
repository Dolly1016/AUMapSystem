using System.Globalization;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Buffer;
using NetTopologySuite.Simplify;
using NetTopologySuite.Triangulate.Polygon;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 背景メッシュ（画像にしない、三角形に分けた面）の出力: backgrounds[] の形（shape）から穴（holes）をくり抜き、色で塗る。outline を書けば縁を引く。
/// 壁色の空間（埋め込みの辺の外の、上面の色の面）とパターンは、使わない（要る所は、背景メッシュを上面の色で置く）。
/// 出力の形（&lt;名前&gt;.json）: {"name", "mesh": true, "z", "parts": [{"role": "fill" | "outline", "color": "#RRGGBBAA",
///   "vertices": [[x, y], …], "triangles": [i, …]}]}。三角形はゲームで表になる向き（時計回り）。z は部屋・通路より奥（大きい）
/// </summary>
public static class MeshBuilder
{
    public static string BackgroundName(string id) => "Background_" + new string(id.Where(c => char.IsLetterOrDigit(c) || c is '_' or '-').ToArray());

    /// <summary>曲線を折れ線にする既定の許容差（style.curveTolerancePx の既定 0.25 画素 / 100）</summary>
    public const double DefaultTolerance = 0.0025;

    /// <summary>形（ワールド座標）。書き方の誤りは検査（ProjectValidator）で知らせているので、ここでは null。曲線（curve）は許容差 tol で折れ線にする</summary>
    public static G? Shape(ShapeSpec s, double tol = DefaultTolerance)
    {
        if (s.Curve is { Count: >= 3 } cv)
        {
            var pts = SmoothCurves.Flatten(cv, true, tol);
            var cc = pts.Select(p => new Coordinate(p.X, p.Y)).Append(new Coordinate(pts[0].X, pts[0].Y)).ToArray();
            return cc.Length >= 4 ? Shapes.F.CreatePolygon(cc).Buffer(0) : null;
        }
        if (s.Polygon is { Count: >= 3 } pg)
        {
            var cs = pg.Select(p => new Coordinate(p.X, p.Y)).Append(new Coordinate(pg[0].X, pg[0].Y)).ToArray();
            return Shapes.F.CreatePolygon(cs).Buffer(0);
        }
        if (s.Rect is { Length: 4 } r && r[0] < r[2] && r[1] < r[3]) return Shapes.Box(r[0], r[1], r[2], r[3]);
        if (s.Circle is { Radius: > 0 } c)
            return BufferOp.Buffer(Shapes.F.CreatePoint(new Coordinate(c.Center.X, c.Center.Y)), c.Radius, new BufferParameters { QuadrantSegments = 32 });
        return null;
    }

    /// <summary>
    /// 形 g からくり抜き（holes）を抜く。くり抜きは形の縁と重なっても、はみ出してもよい（はみ出した所は何もしない）。
    /// 形を横切れば、面がいくつかに分かれる（それぞれ三角形に分ける。Part）。辺がちょうど重なっても落ちないように、丸めに強い差（SolidDifference）で求める
    /// </summary>
    static G Cut(G g, IEnumerable<ShapeSpec>? holes, double tol = DefaultTolerance)
    {
        var hs = (holes ?? Enumerable.Empty<ShapeSpec>()).Select(h => Shape(h, tol)).Where(h => h != null).Cast<G>().ToList();
        return hs.Count == 0 ? g : Shapes.SolidDifference(g, Shapes.Union(hs));
    }

    /// <summary>塗る面（形からくり抜きを抜いた物。形が読めなければ null）。メッシュエディタの表示にも使う</summary>
    public static G? Fill(ShapeSpec shape, IEnumerable<ShapeSpec>? holes, double tol = DefaultTolerance) => Shape(shape, tol) is { } g ? Cut(g, holes, tol) : null;

    static string Hex(float[] c) => "#" + string.Concat(c.Select(v => ((int)Math.Round(Math.Clamp(v, 0, 1) * 255)).ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>
    /// 面を三角形に分ける（頂点は重ねない。三角形は時計回り）。tolerance が 0 より大きければ、先に縁を簡単にする（描き込みのある背景では、隣の面とずれないように簡単にしない）。
    /// 三角形は制約付きドロネー: 細長い三角形をなるべく作らない。Polus の地面は縦に細長い三角形が多い
    /// </summary>
    public static JsonObject Part(string role, G g, float[] color, double tolerance)
    {
        var simple = tolerance > 0 ? TopologyPreservingSimplifier.Simplify(g, tolerance) : g;
        var verts = new List<Coordinate>();
        var index = new Dictionary<(long, long), int>();
        var tris = new JsonArray();
        int V(Coordinate c)
        {
            var k = ((long)Math.Round(c.X * 1e5), (long)Math.Round(c.Y * 1e5));
            if (!index.TryGetValue(k, out var i)) { i = verts.Count; verts.Add(c); index[k] = i; }
            return i;
        }
        foreach (var poly in Shapes.Polys(simple))
        {
            if (poly.IsEmpty || poly.Area < 1e-12) continue;
            var t = ConstrainedDelaunayTriangulator.Triangulate(poly);
            for (int i = 0; i < t.NumGeometries; i++)
            {
                var cs = t.GetGeometryN(i).Coordinates;
                if (cs.Length < 3) continue;
                var (a, b, c) = (cs[0], cs[1], cs[2]);
                double area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (Math.Abs(area) < 1e-14) continue;
                if (area > 0) (b, c) = (c, b);   // 時計回りに
                tris.Add(V(a)); tris.Add(V(b)); tris.Add(V(c));
            }
        }
        return new JsonObject
        {
            ["role"] = role,
            ["color"] = Hex(color),
            ["vertices"] = new JsonArray(verts.Select(c => (JsonNode)new JsonArray(Math.Round(c.X, 5), Math.Round(c.Y, 5))).ToArray()),
            ["triangles"] = tris,
        };
    }

    /// <summary>縁の線（太さ width。縁の線を中心に両側へ半分ずつ）</summary>
    static G OutlineShape(G g, double width) =>
        BufferOp.Buffer(g.Boundary, width / 2, new BufferParameters { JoinStyle = JoinStyle.Mitre, MitreLimit = 5.0, EndCapStyle = EndCapStyle.Flat, QuadrantSegments = 8 });

    static JsonObject Output(string name, double z, IEnumerable<JsonObject> parts, string? texture) => new()
    {
        ["name"] = name,
        ["mesh"] = true,
        ["z"] = Math.Round(z, 6),
        ["texture"] = texture,
        ["parts"] = new JsonArray(parts.Cast<JsonNode>().ToArray()),
    };

    static double Tolerance(MapStyle style) => (style.CurveTolerancePx ?? 0.25) / (style.Ppu ?? 100);

    /// <summary>
    /// 屋外の壁: 面 region の縁のうち、建物の範囲 buildings と重ならない所の折れ線（縁は塗りと同じ許容差で簡単にする）。
    /// 建物と重なる所は、建物の壁と開口に任せる（壁を作らない）
    /// </summary>
    public static List<List<Coordinate>> OutdoorWalls(G region, G buildings, double tolerance)
    {
        var simple = tolerance > 0 ? TopologyPreservingSimplifier.Simplify(region, tolerance) : region;
        var lines = simple.Boundary;
        if (!buildings.IsEmpty) lines = lines.Difference(buildings);
        var merger = new NetTopologySuite.Operation.Linemerge.LineMerger();
        merger.Add(lines);
        return merger.GetMergedLineStrings().Cast<LineString>().Where(l => l.Length > 1e-6)
            .Select(l => l.Coordinates.Select(c => new Coordinate(Math.Round(c.X, 5), Math.Round(c.Y, 5))).ToList()).ToList();
    }

    /// <summary>屋外の背景の面（backgrounds[] の outdoor を書いた物。形からくり抜きを抜いた物。ミニマップで屋外として塗る）</summary>
    public static List<G> OutdoorAreas(MapProject project) =>
        (project.Map.Backgrounds ?? new()).Where(b => b.Outdoor != null).Select(b => Fill(b.Shape, b.Holes)).Where(g => g is { IsEmpty: false }).Cast<G>().ToList();

    /// <summary>背景を、生成するのと同じ細かさで、色ごとの面に塗り分ける（地の色の面が先頭。輪郭が正しくなければ空）</summary>
    public static List<PaintFace> Faces(MapProject project, BackgroundSpec bg, PaintSources sources, DiagnosticLog diags, string aumap, string ptr) =>
        PaintBuilder.Faces(bg, MapColor.Parse(bg.Color, AssetThemes.CapColor(project)), Tolerance(project.Map.Style ?? new MapStyle()), sources, diags, aumap, ptr);

    /// <summary>
    /// 背景メッシュ（backgrounds[] の順。先の物ほど手前: z0、z0 + step、…）。
    /// 屋外の物（outdoor）は、縁の壁を walls に、影にするなら shadows にも入れる（buildings は建物の範囲）。
    /// 屋外でない物（船の外側など）は、窓の所を抜く（透き通るガラスから、その後ろが見えるように）
    /// </summary>
    public static List<BuiltObject> Backgrounds(MapProject project, double z0, double step, DiagnosticLog diags, G? buildings = null, G? windows = null)
    {
        var outp = new List<BuiltObject>();
        var style = project.Map.Style ?? new MapStyle();
        var aumap = Path.GetFileName(project.AumapPath);
        double tol = Tolerance(style);
        var list = project.Map.Backgrounds ?? new();
        PaintSources? sources = null;
        for (int k = 0; k < list.Count; k++)
        {
            var bg = list[k];
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string ptr = $"/backgrounds/{k}";
            if (Shape(bg.Shape) is not { } shape) continue;   // 検査で知らせている
            var g = Cut(shape, bg.Holes, tol);
            var whole = g;
            G Seen(G a) => windows is { IsEmpty: false } && bg.Outdoor == null ? Shapes.SolidDifference(a, windows) : a;
            g = Seen(g);
            if (g.IsEmpty) { diags.Add(DiagnosticCode.BackgroundEmpty, aumap, ptr, new { id = bg.Id }); continue; }
            var name = BackgroundName(bg.Id);
            var parts = new List<JsonObject>();
            var baseColor = MapColor.Parse(bg.Color, AssetThemes.CapColor(project));
            if (bg.Paint is { Count: > 0 })
            {
                // 描き込み: 塗り分けた面ごと（地の色は fill、ほかは paint）。隣の面とずれないように、縁は簡単にしない
                foreach (var f in Faces(project, bg, sources ??= PaintSources.For(project), diags, aumap, ptr))
                    if (Seen(f.Geometry) is { IsEmpty: false } left) parts.Add(Part(f.Base ? "fill" : "paint", left, f.Color, 0));
            }
            else parts.Add(Part("fill", g, baseColor, tol));
            if (bg.Outline is { } ol)
                parts.Add(Part("outline", Seen(OutlineShape(whole, ol.Width ?? style.LineWidth ?? 0.03)), MapColor.Parse(ol.Color ?? AssetThemes.LineColor(project), AssetThemes.DefaultLine), 0));
            var o = Output(name, z0 + k * step, parts, null);
            if (bg.Parallax is { } shift && whole.EnvelopeInternal is var box) o["parallax"] = ParallaxOutput.Write(shift, box.Centre.X, box.Centre.Y);
            if (bg.Outdoor is { } od)
            {
                var walls = OutdoorWalls(g, buildings ?? Shapes.Empty, tol);
                JsonArray Lines() => new(walls.Select(w => (JsonNode)new JsonObject
                {
                    ["side"] = "outdoor",
                    ["points"] = new JsonArray(w.Select(c => (JsonNode)new JsonArray(c.X, c.Y)).ToArray()),
                }).ToArray());
                o["outdoor"] = true;
                o["walls"] = Lines();
                o["shadows"] = od.Shadow != false ? Lines() : new JsonArray();
            }
            outp.Add(new BuiltObject(name, "mesh", o, null, sw.Elapsed.TotalSeconds));
        }
        return outp;
    }
}
