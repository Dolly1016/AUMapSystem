using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>低い床か床なしの領域 1 つ。画像の上の形</summary>
/// <param name="Drop">部屋の床からの低さ。床なしなら null</param>
/// <param name="Walls">奥の内壁が下へ続く所と、その壁の足元までの長さ（内壁ごと）</param>
/// <param name="Sides">上の床の側面（奥から順）</param>
/// <param name="Shade">側面の下の、床に落ちる影</param>
/// <param name="Blocked">通れない所</param>
public sealed record LowerArea(G Shape, double? Drop, List<(Shapes.Face Wall, G Touch, G Band, double Length)> Walls, List<(G Shape, FloorSide? Side)> Sides, G Shade, G Blocked);

/// <summary>高い床の南の縁。下の階からは、上が見えない</summary>
/// <param name="Upper">上の床。ここにいる人には、影を付けない</param>
public sealed record Ledge(Coordinate[] Line, G Upper);

/// <summary>
/// 床の高さ。部屋は、高さの違う床と、床の無い所に分かれる
/// </summary>
/// <remarks>
///   低い床   その分だけ下に見える。奥の内壁と、上の床の側面が、低い床に届くまで続く
///   床なし   奥の内壁と、上の床の側面が、下の端まで続く
/// 高さの違う床の境は、いつも通れない
/// </remarks>
public sealed class FloorLevels
{
    const double Strip = 0.04, ShadeLength = 0.28;
    /// <summary>上の階が見えなくなる床の差（クルーの背の高さ）</summary>
    public const double EyeHeight = 0.7;

    readonly List<(G Shape, bool None, double Depth, FloorSide? Side)> regions;
    public List<LowerArea> Areas { get; } = new();
    public List<Ledge> Ledges { get; } = new();
    /// <summary>低い床と、床なしの所</summary>
    public G Lower { get; }
    public G NoFloor { get; }

    public FloorLevels(IReadOnlyList<(G Shape, RegionItem? Item)> shapes, RegionSettings? def, List<Shapes.Face> innerFaces)
    {
        regions = shapes.Select(r => r.Item is { } it ? (r.Shape, it.NoFloor == true, it.Depth ?? 0, it.Side ?? def?.Side) : (r.Shape, def?.NoFloor == true, 0, def?.Side)).ToList();
        NoFloor = Shapes.Union(regions.Where(r => r.None).Select(r => r.Shape));
        Lower = Shapes.Union([NoFloor, .. regions.Where(r => !r.None && r.Depth > 0).Select(r => r.Shape)]);
        if (Lower.IsEmpty) return;

        // 同じ高さの床を 1 つにまとめる
        var floors = regions.Where(r => !r.None).GroupBy(r => r.Depth).OrderBy(g => g.Key).Select(g => (Depth: g.Key, Shape: Join(g.Select(r => r.Shape)))).ToList();
        var areas = floors.Where(f => f.Depth > 0).Select(f => (f.Shape, Depth: (double?)f.Depth)).ToList();
        if (!NoFloor.IsEmpty) areas.Insert(0, (Join(regions.Where(r => r.None).Select(r => r.Shape)), null));
        foreach (var (shape, depth) in areas) Areas.Add(Area(shape, depth, floors.Where(f => depth == null || f.Depth < depth - 1e-9).ToList(), innerFaces));
        foreach (var f in floors) AddLedges(f.Shape, areas.Where(a => a.Depth is { } d && d - f.Depth >= EyeHeight - 1e-9).Select(a => a.Shape).ToList());
    }

    /// <summary>床の低さ。床なしは無限。部屋の外は null</summary>
    public double? DepthAt(double x, double y)
    {
        var p = Shapes.F.CreatePoint(new Coordinate(x, y));
        foreach (var r in regions) if (r.Shape.Contains(p)) return r.None ? double.PositiveInfinity : r.Depth;
        return null;
    }

    static G Join(IEnumerable<G> shapes) => Shapes.BufferMitre(Shapes.BufferMitre(Shapes.Union(shapes), 1e-4), -1e-4);

    LowerArea Area(G shape, double? depth, List<(double Depth, G Shape)> uppers, List<Shapes.Face> innerFaces)
    {
        double bottom = shape.EnvelopeInternal.MinY;
        double Reach(Coordinate a, Coordinate b) => Math.Max(a.Y, b.Y) - bottom + 0.1;

        // 奥の内壁: 領域が壁に接している区間だけ、下へ続ける（間にほかの床があれば、壁はそこで終わる）
        var near = shape.Buffer(1e-4);
        var walls = new List<(Shapes.Face, G, G, double)>();
        foreach (var f in innerFaces)
        {
            double d = depth ?? Reach(f.A, f.B);
            var touch = Shapes.F.CreateLineString([f.A, f.B]).Intersection(near);
            var band = Shapes.SolidIntersection(Shapes.Union(Lines(touch).Where(l => l.Length > 1e-3).Select(l => Down(l.StartPoint.Coordinate, l.EndPoint.Coordinate, d))), shape);
            if (band.Area > Shapes.Eps) walls.Add((f, touch, band, d));
        }

        // 上の床の側面: 縁を持つ領域ごとに、奥の縁から順に
        var sides = new List<(G Shape, FloorSide? Side, double Top)>();
        var full = new List<G>(); var shade = new List<G>();
        foreach (var (upperDepth, upper) in uppers)
        {
            double? drop = depth - upperDepth;
            var faces = Shapes.ExtrudeEdges(upper, -1, (a, b) => drop ?? Reach(a, b));
            full.AddRange(faces.Select(f => Shapes.SolidIntersection(f.Quad, shape)));
            foreach (var g in faces.GroupBy(f => Owner(f, upperDepth)))
            {
                var side = regions[g.Key].Side;
                double Height(Shapes.Face f) => Math.Min(side?.Height ?? double.MaxValue, drop ?? Reach(f.A, f.B));
                G Below(Func<Shapes.Face, double> h) => Shapes.SolidIntersection(Shapes.Union(g.Select(f => Down(f.A, f.B, h(f)))), shape);
                if (Below(Height) is { Area: > Shapes.Eps } seen) sides.Add((seen, side, g.Max(f => Math.Max(f.A.Y, f.B.Y))));
                if (drop is { } all && side?.Height is { } own && own < all) shade.Add(Below(f => Math.Min(all, own + ShadeLength)));
            }
        }
        var bands = Shapes.Union([.. walls.Select(w => w.Item3), .. full]);
        var blocked = depth == null ? shape : Shapes.Union([bands, .. uppers.Select(u => Shapes.SolidIntersection(u.Shape.Buffer(Strip), shape))]);
        var drawn = Shapes.Union(sides.Select(s => s.Shape));
        return new(shape, depth, walls, sides.OrderByDescending(s => s.Top).Select(s => (s.Shape, s.Side)).ToList(), Shapes.SolidDifference(Shapes.Union(shade), drawn), blocked);
    }

    /// <summary>縁のすぐ上の領域</summary>
    int Owner(Shapes.Face f, double depth)
    {
        var p = Shapes.F.CreatePoint(new Coordinate((f.A.X + f.B.X) / 2, (f.A.Y + f.B.Y) / 2 + 1e-3));
        return Enumerable.Range(0, regions.Count).Where(i => !regions[i].None && regions[i].Depth == depth).MinBy(i => regions[i].Shape.Distance(p));
    }

    /// <summary>下に低い床が見える縁。続いた縁は、下に低い床が無い所まで 1 本にする</summary>
    void AddLedges(G upper, List<G> lower)
    {
        if (lower.Count == 0) return;
        foreach (var part in Shapes.Polys(upper))
        {
            var faces = Shapes.ExtrudeEdges(part, -1, (_, _) => 0.02).Where(f => Lower.Distance(f.Quad.Centroid) < 1e-3).ToList();
            while (faces.Count > 0)
            {
                var chain = new LinkedList<Shapes.Face>(); chain.AddFirst(faces[0]); faces.RemoveAt(0);
                for (int i; (i = faces.FindIndex(f => f.A.Distance(chain.Last!.Value.B) < 1e-6)) >= 0; faces.RemoveAt(i)) chain.AddLast(faces[i]);
                for (int i; (i = faces.FindIndex(f => f.B.Distance(chain.First!.Value.A) < 1e-6)) >= 0; faces.RemoveAt(i)) chain.AddFirst(faces[i]);
                Coordinate[] line = [chain.First!.Value.A, .. chain.Select(f => f.B)];
                double x0 = line.Min(c => c.X), x1 = line.Max(c => c.X), y = line.Max(c => c.Y);
                if (lower.Any(g => g.Intersection(Shapes.Box(x0, g.EnvelopeInternal.MinY - 1, x1, y)) is { Area: > 1e-3 })) Ledges.Add(new(line, part));
            }
        }
    }

    static G Down(Coordinate a, Coordinate b, double d) => Shapes.Quad(a, b, new(b.X, b.Y - d), new(a.X, a.Y - d)).Buffer(0);

    internal static IEnumerable<LineString> Lines(G g) => g switch
    {
        LineString l => [l],
        GeometryCollection c => c.Geometries.SelectMany(Lines),
        _ => [],
    };
}
