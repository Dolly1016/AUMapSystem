using NetTopologySuite;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Buffer;
using NetTopologySuite.Operation.Union;
using NetTopologySuite.Simplify;

namespace AUMapSystem.Geometry;

/// <summary>
/// 図形の演算（NetTopologySuite の上）:
///   orient(p, 1.0) → Orient、unary_union → Union、buffer(join mitre, mitre_limit 5) → BufferMitre、
///   extrude_edges → ExtrudeEdges、sweep_up → SweepUp、classify_boundary → ClassifyBoundary、simplify_polyline → SimplifyPolyline
/// </summary>
public static class Shapes
{
    public const double Eps = 1e-6;
    /// <summary>
    /// 形の演算（Difference・Intersection・Union など）は、すべて丸めの誤差に強い OverlayNG（OverlayNGRobust）でする。
    /// 何も指定しないと古い作り（OverlayV1）になり、ほとんど重なる線の交わりで「non-noded intersection」の例外が出る。
    /// 置く位置（ワールドの座標）で丸め方が変わるので、建物を動かしただけで生成が止まっていた。
    /// 既定（NtsGeometryServices.Instance）も同じ物にして、F 以外で作った形も OverlayNG にする
    /// </summary>
    public static readonly NtsGeometryServices Services = UseOverlayNG();
    public static readonly GeometryFactory F = Services.CreateGeometryFactory();

    static NtsGeometryServices UseOverlayNG()
    {
        var s = new NtsGeometryServices(GeometryOverlay.NG);
        NtsGeometryServices.Instance = s;
        return s;
    }
    public static Polygon Empty => F.CreatePolygon();

    public static Polygon Polygon(IEnumerable<(double X, double Y)> ring)
    {
        var cs = ring.Select(p => new Coordinate(p.X, p.Y)).ToList();
        if (cs.Count > 0 && !cs[0].Equals2D(cs[^1])) cs.Add(cs[0].Copy());
        return F.CreatePolygon(cs.ToArray());
    }

    public static Polygon Box(double x0, double y0, double x1, double y1) =>
        Polygon(new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) });

    public static Polygon Quad(Coordinate a, Coordinate b, Coordinate c, Coordinate d) =>
        F.CreatePolygon(new[] { a.Copy(), b.Copy(), c.Copy(), d.Copy(), a.Copy() });

    /// <summary>多角形の一覧（Polygon / MultiPolygon / GeometryCollection の中の多角形。空は除く）</summary>
    public static IEnumerable<Polygon> Polys(NetTopologySuite.Geometries.Geometry g)
    {
        if (g is Polygon p) { if (!p.IsEmpty) yield return p; }
        else if (g is GeometryCollection gc)
            foreach (var x in gc.Geometries)
                foreach (var y in Polys(x)) yield return y;
    }

    /// <summary>外周を反時計回り、穴を時計回りにする（shapely の orient(p, 1.0)）</summary>
    public static NetTopologySuite.Geometries.Geometry Orient(NetTopologySuite.Geometries.Geometry g)
    {
        var ps = Polys(g).Select(OrientPolygon).ToArray();
        return ps.Length == 1 ? ps[0] : ps.Length == 0 ? Empty : F.CreateMultiPolygon(ps);
    }

    public static Polygon OrientPolygon(Polygon p)
    {
        LinearRing Ring(LinearRing r, bool ccw) =>
            Orientation.IsCCW(r.CoordinateSequence) == ccw ? r : (LinearRing)r.Reverse();
        return F.CreatePolygon(Ring(p.Shell, true), p.Holes.Select(h => Ring(h, false)).ToArray());
    }

    /// <summary>
    /// 面どうしの積・差を、丸めの誤差に強いやり方（OverlayNGRobust）で求め、面の部分だけを返す（境界で接する所の線や点は捨てる）。
    /// 細長い斜めの形どうしの重ねで、ふつうの Intersection / Difference が「non-noded intersection」で落ちる所に使う
    /// </summary>
    public static NetTopologySuite.Geometries.Geometry SolidIntersection(NetTopologySuite.Geometries.Geometry a, NetTopologySuite.Geometries.Geometry b) =>
        Solid(NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Overlay(a, b, NetTopologySuite.Operation.Overlay.SpatialFunction.Intersection));

    /// <inheritdoc cref="SolidIntersection"/>
    public static NetTopologySuite.Geometries.Geometry SolidDifference(NetTopologySuite.Geometries.Geometry a, NetTopologySuite.Geometries.Geometry b) =>
        Solid(NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Overlay(a, b, NetTopologySuite.Operation.Overlay.SpatialFunction.Difference));

    static NetTopologySuite.Geometries.Geometry Solid(NetTopologySuite.Geometries.Geometry g) => F.BuildGeometry(Polys(g).Cast<NetTopologySuite.Geometries.Geometry>().ToList());

    public static NetTopologySuite.Geometries.Geometry Union(IEnumerable<NetTopologySuite.Geometries.Geometry> gs)
    {
        var list = gs.Where(g => g != null && !g.IsEmpty).ToList();
        return list.Count == 0 ? Empty : NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Union(F.BuildGeometry(list));   // OverlayNG
    }

    static readonly BufferParameters Mitre = new() { JoinStyle = JoinStyle.Mitre, MitreLimit = 5.0, QuadrantSegments = 16 };
    static readonly BufferParameters FlatMitre = new() { JoinStyle = JoinStyle.Mitre, MitreLimit = 5.0, EndCapStyle = EndCapStyle.Flat, QuadrantSegments = 16 };

    /// <summary>
    /// near のそばだけ、solid の幅 2t より狭い隙間を埋める（留め継ぎで t 太らせて t 細らせた物のうち、near を 2t 太らせた所）。
    /// near が無ければ solid のまま
    /// </summary>
    public static NetTopologySuite.Geometries.Geometry CloseGapsNear(NetTopologySuite.Geometries.Geometry solid, IReadOnlyCollection<NetTopologySuite.Geometries.Geometry> near, double t)
    {
        if (near.Count == 0 || solid.IsEmpty) return solid;
        var fill = BufferMitre(BufferMitre(solid, t), -t).Difference(solid).Intersection(BufferMitre(Union(near), 2 * t));
        var keep = Polys(fill).Where(p => p.Area > t * t * 1e-3).ToList();
        return keep.Count == 0 ? solid : Union(keep.Cast<NetTopologySuite.Geometries.Geometry>().Prepend(solid));
    }

    /// <summary>留め継ぎで太らせる（buffer(d, join_style=2, mitre_limit=5)）</summary>
    public static NetTopologySuite.Geometries.Geometry BufferMitre(NetTopologySuite.Geometries.Geometry g, double d) => BufferOp.Buffer(g, d, Mitre);

    /// <summary>折れ線を両側に half ずつ、端は平らに太らせる（buffer(half, cap_style=2, join_style=2, mitre_limit=5)）</summary>
    public static NetTopologySuite.Geometries.Geometry BufferLineFlat(LineString line, double half) => BufferOp.Buffer(line, half, FlatMitre);

    /// <summary>円（Point(c).buffer(r, quad_segs=32)）</summary>
    public static NetTopologySuite.Geometries.Geometry Circle(double x, double y, double r) =>
        BufferOp.Buffer(F.CreatePoint(new Coordinate(x, y)), r, new BufferParameters { QuadrantSegments = 32 });

    public static NetTopologySuite.Geometries.Geometry Translate(NetTopologySuite.Geometries.Geometry g, double dx, double dy)
    {
        var c = g.Copy();
        c.Apply(new TranslateFilter(dx, dy));
        c.GeometryChanged();
        return c;
    }

    sealed class TranslateFilter(double dx, double dy) : ICoordinateSequenceFilter
    {
        public bool Done => false;
        public bool GeometryChanged => true;
        public void Filter(CoordinateSequence seq, int i)
        {
            seq.SetX(i, seq.GetX(i) + dx);
            seq.SetY(i, seq.GetY(i) + dy);
        }
    }

    /// <summary>領域を左手に見て進む向きの輪（外周は反時計回り、穴は時計回り。閉じた点の列）</summary>
    public static IEnumerable<Coordinate[]> RingsRegionLeft(NetTopologySuite.Geometries.Geometry g)
    {
        foreach (var p in Polys(g))
        {
            var o = OrientPolygon(p);
            yield return o.Shell.Coordinates;
            foreach (var h in o.Holes) yield return h.Coordinates;
        }
    }

    /// <summary>押し出した壁面（四角形と、足元の辺の始点・終点）</summary>
    public sealed record Face(Polygon Quad, Coordinate A, Coordinate B);

    /// <summary>
    /// 境界の辺のうち、外向き法線の y 成分の符号が sign の辺を、その向きへ h(a, b) だけ押し出した四角形の一覧（extrude_edges）
    /// </summary>
    public static List<Face> ExtrudeEdges(NetTopologySuite.Geometries.Geometry g, int sign, Func<Coordinate, Coordinate, double> h)
    {
        var outp = new List<Face>();
        foreach (var ring in RingsRegionLeft(g))
            for (int i = 0; i + 1 < ring.Length; i++)
            {
                var (a, b) = (ring[i], ring[i + 1]);
                double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
                if (len < Eps) continue;
                double ny = -dx / len;                          // 外向き法線 (dy, -dx) / |e| の y 成分
                if (ny * sign <= 0.02) continue;
                double off = h(a, b) * sign;
                var q = Quad(a, b, new Coordinate(b.X, b.Y + off), new Coordinate(a.X, a.Y + off));
                if (q.Area > Eps) outp.Add(new Face(q, a, b));
            }
        return outp;
    }

    /// <summary>まっすぐな辺の途中にある頂点を除いた形（形をまとめたときにできる）</summary>
    public static NetTopologySuite.Geometries.Geometry WithoutStraightVertices(NetTopologySuite.Geometries.Geometry g)
    {
        LinearRing Ring(LineString ring)
        {
            var cs = ring.Coordinates.Take(ring.NumPoints - 1).ToList();
            for (int i = 0; i < cs.Count && cs.Count > 3;)
            {
                var (a, b, c) = (cs[(i + cs.Count - 1) % cs.Count], cs[i], cs[(i + 1) % cs.Count]);
                bool straight = (b.X - a.X) * (c.X - b.X) + (b.Y - a.Y) * (c.Y - b.Y) > 0 && new LineSegment(a, c).DistancePerpendicular(b) < 1e-7;
                if (straight) cs.RemoveAt(i); else i++;
            }
            return F.CreateLinearRing([.. cs, cs[0]]);
        }
        return Union(Polys(g).Select(p => (NetTopologySuite.Geometries.Geometry)F.CreatePolygon(Ring(p.ExteriorRing), p.InteriorRings.Select(Ring).ToArray())));
    }

    /// <summary>足元の形 S を上へ h だけ掃いた形と、南を向いた辺の壁面（sweep_up）</summary>
    public static (NetTopologySuite.Geometries.Geometry V, List<Face> Faces) SweepUp(NetTopologySuite.Geometries.Geometry s, double h)
    {
        var parts = new List<NetTopologySuite.Geometries.Geometry> { s, Translate(s, 0, h) };
        var faces = new List<Face>();
        foreach (var ring in RingsRegionLeft(s))
            for (int i = 0; i + 1 < ring.Length; i++)
            {
                var (a, b) = (ring[i], ring[i + 1]);
                var q = Quad(a, b, new Coordinate(b.X, b.Y + h), new Coordinate(a.X, a.Y + h));
                if (q.Area > Eps)
                {
                    parts.Add(q);
                    if (b.X - a.X > Eps) faces.Add(new Face(q, a, b));   // 南を向いた辺（領域を左手に進む向きで x が増える）
                }
            }
        return (Union(parts), faces);
    }

    /// <summary>形を (dx, dy) だけ動かす間に通る所</summary>
    public static NetTopologySuite.Geometries.Geometry Sweep(NetTopologySuite.Geometries.Geometry s, double dx, double dy)
    {
        Coordinate To(Coordinate c) => new(c.X + dx, c.Y + dy);
        return Union([s, Translate(s, dx, dy), .. RingsRegionLeft(s).SelectMany(r => Enumerable.Range(0, r.Length - 1).Select(i => Quad(r[i], r[i + 1], To(r[i + 1]), To(r[i])))).Where(q => q.Area > Eps).Select(q => q.Buffer(0))]);
    }

    /// <summary>
    /// solid の境界を、固体でない側がどこに面しているかで分類し、同じ分類の連続部分をつないだ折れ線にする（classify_boundary）。
    /// inner の中 → inside、outerRegion の外 → outside、それ以外 → jamb
    /// </summary>
    public static List<(string Side, List<Coordinate> Line)> ClassifyBoundary(NetTopologySuite.Geometries.Geometry solid,
        NetTopologySuite.Geometries.Geometry inner, NetTopologySuite.Geometries.Geometry outerRegion, double step = 0.02)
    {
        var result = new List<(string, List<Coordinate>)>();
        var pin = NetTopologySuite.Geometries.Prepared.PreparedGeometryFactory.Prepare(inner);
        var pout = NetTopologySuite.Geometries.Prepared.PreparedGeometryFactory.Prepare(outerRegion);
        foreach (var ring in RingsRegionLeft(solid))
        {
            var segs = new List<(string Side, Coordinate A, Coordinate B)>();
            for (int i = 0; i + 1 < ring.Length; i++)
            {
                var (a, b) = (ring[i], ring[i + 1]);
                double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
                if (len < Eps) continue;
                double nx = dy / len, ny = -dx / len;           // 固体が左手にあるので、右手（外向き法線の側）が固体でない側
                var m = F.CreatePoint(new Coordinate((a.X + b.X) / 2 + nx * step, (a.Y + b.Y) / 2 + ny * step));
                var side = pin.Contains(m) ? "inside" : !pout.Contains(m) ? "outside" : "jamb";
                segs.Add((side, a, b));
            }
            if (segs.Count == 0) continue;
            int k = 0;
            bool mixed = segs.Select(x => x.Side).Distinct().Count() > 1;
            while (k < segs.Count && segs[k].Side == segs[^1].Side && mixed) k++;
            segs = segs.Skip(k).Concat(segs.Take(k)).ToList();
            string? cur = null;
            List<Coordinate>? line = null;
            foreach (var (side, a, b) in segs)
            {
                if (side != cur)
                {
                    if (line != null) result.Add((cur!, line));
                    cur = side;
                    line = new() { a };
                }
                line!.Add(b);
            }
            if (line != null) result.Add((cur!, line));
        }
        return result;
    }

    /// <summary>折れ線を Douglas–Peucker で誤差 tol 以内に間引く（両端は残す。simplify_polyline）</summary>
    public static List<Coordinate> SimplifyPolyline(List<Coordinate> points, double tol)
    {
        if (tol <= 0 || points.Count < 3) return points;
        bool closed = points[0].Distance(points[^1]) < 1e-9;
        var g = DouglasPeuckerSimplifier.Simplify(F.CreateLineString(points.ToArray()), tol);
        var outp = g.Coordinates.ToList();
        if (closed && outp.Count < 4) return points;
        return outp;
    }

    /// <summary>
    /// 折れ線のうち、曲線だった所（短い線分が少しずつ曲がって続く所）だけを、tol まで粗くする。まっすぐな壁の角や、曲線の両端は動かさない
    /// </summary>
    public static List<Coordinate> SimplifyCurves(List<Coordinate> p, double tol)
    {
        const double Short = 0.6, Turn = Math.PI / 5;
        bool Bend(int i)
        {
            if (i <= 0 || i >= p.Count - 1 || p[i - 1].Distance(p[i]) > Short || p[i].Distance(p[i + 1]) > Short) return false;
            double d = Math.Atan2(p[i + 1].Y - p[i].Y, p[i + 1].X - p[i].X) - Math.Atan2(p[i].Y - p[i - 1].Y, p[i].X - p[i - 1].X);
            return Math.Abs(Math.IEEERemainder(d, 2 * Math.PI)) < Turn;
        }
        var o = new List<Coordinate>();
        for (int i = 0; i < p.Count; i++)
        {
            o.Add(p[i]);
            int j = i + 1;
            while (j < p.Count && Bend(j)) j++;
            if (j - i < 3 || j >= p.Count) continue;
            o.AddRange(SimplifyPolyline(p.GetRange(i, j - i + 1), tol).Skip(1).SkipLast(1));
            i = j - 1;
        }
        return o;
    }
}
