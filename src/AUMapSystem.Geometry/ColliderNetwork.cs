using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Linemerge;
using NetTopologySuite.Operation.OverlayNG;
using NetTopologySuite.Operation.Polygonize;
using NetTopologySuite.Simplify;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Geometry;

/// <summary>
/// 当たり判定（または影）の線を、交わる所で切った物。線で囲まれた区画に分かれる。
/// 人も光も、いる区画から出るときは必ずその区画の縁に最初に当たる。だから、人が入れる区画の縁だけを残せば、ぶつかる所も見え方も変わらない。
/// 線にすき間があって区画がつながっていれば、つながった区画の縁がすべて残る（捨て過ぎない）
/// </summary>
public sealed class ColliderNetwork
{
    /// <summary>座標の細かさ（1 / 10000。出力の座標と同じ）</summary>
    static readonly PrecisionModel Grid = new(10000);

    readonly List<LineString> edges;
    /// <summary>線の区切り（向きによらない）ごとの、縁にしている区画</summary>
    readonly Dictionary<(Coordinate, Coordinate), List<int>> borders = new();
    readonly STRtree<int> tree = new();
    readonly int outer;

    /// <summary>区画の形。最後の 1 つは、どの線にも囲まれていない外側（線のまわりまでで切ってある）</summary>
    public IReadOnlyList<G> Faces { get; }

    public ColliderNetwork(IEnumerable<IReadOnlyList<Coordinate>> lines, Envelope reach)
    {
        var all = Shapes.F.CreateMultiLineString(lines.Where(l => l.Count > 1).Select(l => Shapes.F.CreateLineString(l.ToArray())).Where(l => l.Length > 0).ToArray());
        var noded = all.IsEmpty ? all : UnaryUnionNG.Union((G)all, Grid);
        edges = Parts(noded).ToList();
        var polygonizer = new Polygonizer();
        polygonizer.Add(edges.ToArray<G>());
        var faces = polygonizer.GetPolygons().OfType<G>().ToList();
        outer = faces.Count;
        for (int i = 0; i < faces.Count; i++)
        {
            tree.Insert(faces[i].EnvelopeInternal, i);
            foreach (var ring in Parts(faces[i].Boundary))
                foreach (var key in Segments(ring))
                    (borders.TryGetValue(key, out var on) ? on : borders[key] = []).Add(i);
        }
        var around = noded.EnvelopeInternal.Copy();
        around.ExpandToInclude(reach);
        around.ExpandBy(1);
        faces.Add(Shapes.F.ToGeometry(around).Difference(Shapes.Union(faces)));
        Faces = faces;
    }

    /// <summary>keep の区画の縁と、keep の区画の中にある線を残し、端が同じ線をつなぐ</summary>
    public List<LineString> Borders(ISet<int> keep)
    {
        var merger = new LineMerger();
        merger.Add(edges.Where(e => Touching(e).Any(keep.Contains)).ToArray<G>());
        return merger.GetMergedLineStrings().OfType<LineString>().ToList();
    }

    /// <summary>線に接する区画。どの区画の縁でもない線（途切れた線）は、それを含む区画</summary>
    IEnumerable<int> Touching(LineString edge)
    {
        var on = borders.GetValueOrDefault(Segments(edge).First());
        if (on is { Count: > 1 }) return on;
        if (on is { Count: 1 }) return on.Append(outer);
        var middle = new LineSegment(edge.GetCoordinateN(0), edge.GetCoordinateN(1)).MidPoint;
        var point = Shapes.F.CreatePoint(middle);
        return tree.Query(point.EnvelopeInternal).Where(i => Faces[i].Contains(point)).DefaultIfEmpty(outer);
    }

    static IEnumerable<LineString> Parts(G g) =>
        Enumerable.Range(0, g.NumGeometries).Select(g.GetGeometryN).OfType<LineString>().Where(l => !l.IsEmpty);

    static IEnumerable<(Coordinate, Coordinate)> Segments(LineString line)
    {
        var c = line.Coordinates;
        for (int i = 1; i < c.Length; i++) yield return c[i - 1].CompareTo(c[i]) <= 0 ? (c[i - 1], c[i]) : (c[i], c[i - 1]);
    }

    /// <summary>tolerance より小さい出入りの点を抜く。輪は輪のまま残す</summary>
    public static LineString Simplify(LineString line, double tolerance) => (LineString)TopologyPreservingSimplifier.Simplify(line, tolerance);

    /// <summary>
    /// 広がりが size を超える前に、頂点で次の線に分ける（分けた 2 つは同じ点を持つ）。
    /// ゲームの影の計算は、見える範囲に少しでも掛かる線を端から端まで調べるので、長くつなぎ過ぎると遅くなる
    /// </summary>
    public static IEnumerable<List<Coordinate>> Split(LineString line, double size)
    {
        var part = new List<Coordinate>();
        var box = new Envelope();
        foreach (var c in line.Coordinates)
        {
            var wider = box.Copy();
            wider.ExpandToInclude(c);
            if (part.Count > 1 && Math.Max(wider.Width, wider.Height) > size)
            {
                yield return part;
                part = [part[^1]];
                wider = new Envelope(part[0], c);
            }
            part.Add(c);
            box = wider;
        }
        if (part.Count > 1) yield return part;
    }
}
