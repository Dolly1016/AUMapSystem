using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;

namespace AUMapSystem.Drawing;

/// <summary>部屋の輪郭: 置いた所の頂点、曲線を折れ線にした点、辺ごとの壁の高さ・厚さ・壁なし</summary>
sealed class RoomOutline
{
    readonly Building building;
    readonly VertexOutline outline;
    readonly MapStyle style;
    readonly WorldPoint origin;
    /// <summary>折れ線の点ごとの、どの頂点から始まる辺の点か</summary>
    readonly List<int> labels = new();
    readonly List<LineString> lines = new();
    readonly bool sameHeight, sameThickness, anyOpen, counterClockwise;

    public RoomOutline(MapStyle style, LoadedBuilding loaded, Building building, VertexOutline outline)
    {
        (this.style, origin, this.building, this.outline) = (style, loaded.Origin, building, outline);
        Height = building.Walls?.Height ?? style.Wall?.Height ?? 0.7;
        Thickness = building.Walls?.Thickness ?? style.Wall?.Thickness ?? 0.3;
        Tolerance = DrawTolerance(style);
        Vertices = outline.Vertices.Select(v => Place(v.At)).ToList();
        VerticesCcw = Curves.IsCcw(Vertices);
        for (int i = 0; i < Count; i++)
        {
            var part = EdgePoints(i);
            Ring.AddRange(part);
            labels.AddRange(Enumerable.Repeat(i, part.Count));
        }
        counterClockwise = Curves.IsCcw(Ring);
        for (int k = 0; k < Ring.Count; k++) lines.Add(Shapes.F.CreateLineString([At(Ring[k]), At(Ring[(k + 1) % Ring.Count])]));

        sameHeight = outline.Vertices.All(v => v.Edge?.WallHeight == null);
        anyOpen = Edges.Any(IsOpen);
        sameThickness = Edges.All(i => Math.Abs(ThicknessOf(i) - Thickness) < 1e-9);
        Widest = Math.Max(Thickness, Edges.Max(ThicknessOf));
        Segments = MakeSegments();
    }

    public static double DrawTolerance(MapStyle style) => (style.CurveTolerancePx ?? 0.25) / (style.Ppu ?? 100);

    /// <summary>建物の壁の高さと厚さ（辺で変えなければこれ）</summary>
    public double Height { get; }
    public double Thickness { get; }
    /// <summary>一番厚い辺の厚さ</summary>
    public double Widest { get; }
    /// <summary>厚さが、どの辺も同じか</summary>
    public bool SameThickness => sameThickness;
    /// <summary>曲線を折れ線にするときの許容差</summary>
    public double Tolerance { get; }

    /// <summary>頂点の位置（置いた後）</summary>
    public List<RoomPoint> Vertices { get; }
    public bool VerticesCcw { get; }
    public int Count => Vertices.Count;
    public IEnumerable<int> Edges => Enumerable.Range(0, Count);
    public RoomPoint Next(int i) => Vertices[(i + 1) % Count];
    public EdgeProps? Edge(int i) => outline.Vertices[i].Edge;
    public int IndexOf(string vertex) => outline.Vertices.FindIndex(v => Names.Same(v.Id, vertex));

    /// <summary>曲線を折れ線にした輪郭（閉じない）</summary>
    public List<RoomPoint> Ring { get; } = new();
    /// <summary>輪郭の線分（反時計回り）</summary>
    public List<EdgeSegment> Segments { get; }

    /// <summary>建物の中の座標を、マップの座標にする</summary>
    public RoomPoint Place(RoomPoint p) => new(Math.Round(p.X + origin.X, 9), Math.Round(p.Y + origin.Y, 9));
    static Coordinate At(RoomPoint p) => new(p.X, p.Y);

    /// <summary>辺 i を折れ線にした点（終わりの頂点は含まない）</summary>
    List<RoomPoint> EdgePoints(int i)
    {
        var (from, to) = (Vertices[i], Next(i));
        var curve = Edge(i)?.Curve;
        if (curve?.Bezier is { } control) return Curves.Bezier([from, .. control.Select(Place), to], Tolerance);
        if (curve?.Arc is { } through) return Curves.Arc(from, Place(through), to, Tolerance);
        if (curve?.Circle is { } circle) return Curves.Arc(from, Curves.CirclePoints(from, to, circle, VerticesCcw).Apex, to, Tolerance);
        return [from];
    }

    List<EdgeSegment> MakeSegments()
    {
        var made = Enumerable.Range(0, Ring.Count).Select(k =>
        {
            int i = labels[k];
            return new EdgeSegment(i, At(Ring[k]), At(Ring[(k + 1) % Ring.Count]), IsOpen(i) ? 0 : HeightOf(i), ThicknessOf(i), IsOpen(i));
        }).Where(s => s.A.Distance(s.B) > 1e-9).ToList();
        return counterClockwise ? made : made.AsEnumerable().Reverse().Select(s => new EdgeSegment(s.Index, s.B, s.A, s.Height, s.Width, s.Open)).ToList();
    }

    // ---------------------------------------------------------------- 辺ごとの壁

    public double HeightOf(int i) => Edge(i)?.WallHeight ?? Height;
    /// <summary>壁なしの辺か（壁面も天井も無い）</summary>
    public bool IsOpen(int i) => Kind(i) == WallKinds.Open;
    public double ThicknessOf(int i) => IsOpen(i) ? 0 : Edge(i)?.WallThickness ?? Thickness;
    /// <summary>辺の壁の作り: 辺 → 建物 → マップ</summary>
    public string? Kind(int i) => Edge(i)?.WallKind ?? building.Walls?.Kind ?? style.Wall?.Kind;

    // ---------------------------------------------------------------- 一番近い辺

    int NearestLine(Coordinate p)
    {
        var pt = Shapes.F.CreatePoint(p);
        int best = 0;
        double least = double.MaxValue;
        for (int k = 0; k < lines.Count; k++)
            if (lines[k].Distance(pt) is var distance && distance < least) (best, least) = (k, distance);
        return best;
    }
    public int EdgeNear(Coordinate p) => labels[NearestLine(p)];
    public double ThicknessNear(Coordinate p) => sameThickness ? Thickness : ThicknessOf(EdgeNear(p));
    public double HeightNear(Coordinate p) => sameHeight ? Height : HeightOf(EdgeNear(p));

    static Coordinate Middle(Coordinate a, Coordinate b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    /// <summary>線分 a–b の真ん中に一番近い辺の、壁の高さと厚さ</summary>
    public double HeightAlong(Coordinate a, Coordinate b) => HeightNear(Middle(a, b));
    public double ThicknessAlong(Coordinate a, Coordinate b) => ThicknessNear(Middle(a, b));
    /// <summary>壁面の高さ（壁なしの辺なら 0）</summary>
    public double FaceAlong(Coordinate a, Coordinate b) => anyOpen && IsOpen(EdgeNear(Middle(a, b))) ? 0 : HeightAlong(a, b);

    // ---------------------------------------------------------------- 検査

    enum Facing { North, South, Side }

    /// <summary>折れ線の k 番の点から始まる線分の、壁の向き</summary>
    Facing FacingOf(int k)
    {
        var (a, b) = (Ring[k], Ring[(k + 1) % Ring.Count]);
        double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt(dx * dx + dy * dy);
        double ny = (counterClockwise ? -dx : dx) / (length == 0 ? 1 : length);
        return ny > 0.02 ? Facing.North : ny < -0.02 ? Facing.South : Facing.Side;
    }

    /// <summary>高さの違う辺の境目では、壁面が途切れている必要がある</summary>
    public void CheckHeights(string file, DiagnosticLog diags)
    {
        foreach (int i in Edges)
        {
            int previous = (i - 1 + Count) % Count;
            if (Math.Abs(HeightOf(previous) - HeightOf(i)) < 1e-9 || IsOpen(i) || IsOpen(previous)) continue;
            int k = labels.IndexOf(i);
            var facing = FacingOf(k);
            if (facing == Facing.Side || FacingOf((k - 1 + Ring.Count) % Ring.Count) != facing) continue;
            diags.Add(facing == Facing.North ? DiagnosticCode.WallHeightNoBreakInner : DiagnosticCode.WallHeightNoBreakExterior, file, $"/outline/vertices/{i}", new { vertex = outline.Vertices[i].Id });
        }
    }
}
