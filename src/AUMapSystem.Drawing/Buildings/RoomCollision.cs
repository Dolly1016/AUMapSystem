using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using NetTopologySuite.LinearReferencing;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 当たり判定と影の線。オブジェクトの当たり判定・影も面で合わせる: 壁に接すれば壁の輪郭とつながり、壁に埋まれば消え、重なれば 1 つになる。
/// オブジェクトのそばの、tolerance の 2 倍より狭い隙間は埋める（細い隙間の二重の線を作らない）
/// </summary>
sealed class RoomCollision(MapProject project, Building building, RoomOutline outline, RoomShell shell, FloorLevels levels, double tolerance)
{
    /// <summary>曲線の所の許容差（画像の曲線より粗く、点を減らす）</summary>
    const double CurveTolerance = 0.04;
    /// <summary>壁なしの辺の、通れない帯の幅</summary>
    const double OpenWidth = 0.05;

    public required OutlineDoors Doors { get; init; }
    public required List<WindowShape> Windows { get; init; }
    public required List<WindowShape> InnerWindows { get; init; }
    public required List<ThinWall> Partitions { get; init; }
    /// <summary>通れない柱の、通れない形と上面</summary>
    public required List<(G Blocked, G Top)> Pillars { get; init; }
    public required List<Polygon> ObjectColliders { get; init; }
    public required List<Polygon> ObjectShadows { get; init; }

    public List<Coordinate> Simplified(List<Coordinate> line) => Shapes.SimplifyCurves(Shapes.SimplifyPolyline(line, tolerance), CurveTolerance);
    List<(string Side, List<Coordinate> Line)> Border(IEnumerable<G> parts, List<Polygon> objects, G inner, G whole) =>
        Shapes.ClassifyBoundary(Shapes.CloseGapsNear(Shapes.Union(parts), objects, tolerance), inner, whole).Select(l => (l.Side, Simplified(l.Line))).ToList();

    public List<(string Side, List<Coordinate> Line)> Walls() => Border(
        [shell.B.Difference(shell.F).Difference(Doors.Openings), .. Partitions.Select(w => w.V), .. Pillars.Select(p => p.Blocked), .. levels.Areas.Select(a => a.Blocked), .. Railings(), .. OpenStrips(), .. ObjectColliders],
        ObjectColliders, shell.F, shell.B);

    /// <summary>壁なしの辺も通れない: 床の外へ細い帯を付ける（影は落とさない）</summary>
    IEnumerable<G> OpenStrips() => shell.OpenLines.Select(l => Shapes.BufferLineFlat(l, OpenWidth).Difference(shell.R));

    /// <summary>高さの違う床の境でない所に立つ柵も、通れなくする。通行口は抜く</summary>
    IEnumerable<G> Railings()
    {
        var low = levels.Lower.Buffer(0.02);
        foreach (var partition in building.Interior?.Partitions ?? new())
        {
            if (partition.Railing == null) continue;
            var line = new LengthIndexedLine(Shapes.F.CreateLineString(partition.Points.Select(outline.Place).Select(q => new Coordinate(q.X, q.Y)).ToArray()));
            foreach (var span in RailingLayers.Spans(line.EndIndex, partition.Passages))
                if (line.ExtractLine(span.From, span.To).Difference(low).Buffer(0.03) is { IsEmpty: false } blocked) yield return blocked;
        }
    }

    public List<(string Side, List<Coordinate> Line)> Shadows()
    {
        // 影が無くなる窓とガラスは、上面だけを抜く（当たり判定は変えない）
        var glass = shell.Glass.Where(g => !g.Style.Shadow).Select(g => Shapes.BufferMitre(g.Cap, 1e-3));
        var gaps = Shapes.Union([.. Doors.Shadows, .. glass, .. Gaps(Windows)]);
        var innerGaps = Shapes.Union(Gaps(InnerWindows));
        var cap = shell.Bfull.Difference(shell.R);
        var shown = Partitions.Where(w => w.Glass is not { } g || WindowStyle.Of(project, g.Window).Shadow).Select(w => innerGaps.IsEmpty ? w.Cap : w.Cap.Difference(innerGaps));
        return Border([shell.GlassCap.IsEmpty ? cap.Difference(gaps) : GlassEdges.Rest(cap, gaps), .. shown, .. Pillars.Select(p => p.Top), .. ObjectShadows], ObjectShadows, shell.R, shell.Bfull);
    }

    static IEnumerable<G> Gaps(List<WindowShape> windows) => windows.Select(w => w.Gap).Where(g => !g.IsEmpty);
}
