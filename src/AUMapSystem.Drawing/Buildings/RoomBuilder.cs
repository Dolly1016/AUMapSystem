using AUMapSystem.Geometry;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Polygonize;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 部屋の建物（outline.mode = visible / floor）の幾何の生成。段階ごとの形は、それぞれのクラスが作る:
/// RoomOutline（輪郭）→ RoomShell（外周の壁）→ RoomDoors・WindowShapes・RoomPillars・PartitionWalls（付ける物）→ RoomCollision（当たり判定と影）→ RoomOutput（ゲーム用の出力）
/// </summary>
public static class RoomBuilder
{
    /// <summary>
    /// 当たり判定・影の線（出力の walls・shadows）を決める入力の印。印が同じなら線も同じ。
    /// 名前・マスク・カスタムレイヤー・ミニマップと、オブジェクトの名前・描く位置・コンソールの設定は入れない（オブジェクトは位置と、決まった当たり判定・影の形）
    /// </summary>
    public static string CollisionKey(MapProject project, Building b)
    {
        var sb = new System.Text.StringBuilder(ModelJson.Write(b with { Name = null, Masks = null, Artwork = null, Minimap = null, Objects = null }));
        static string Pts(List<(double X, double Y)>? pts) => pts == null ? "∅" : string.Join(";", pts.Select(q => FormattableString.Invariant($"{q.X},{q.Y}")));
        foreach (var o in b.Objects ?? new())
            if (ObjectInfo.Of(project, o) is { } info)
                sb.Append('|').Append(FormattableString.Invariant($"{o.At.X},{o.At.Y}")).Append(':').Append(Pts(info.Collider)).Append('/').Append(Pts(info.Shadow));
        return sb.ToString();
    }

    public static RoomBuildResult? Build(MapProject project, LoadedBuilding loaded, DiagnosticLog diags)
    {
        if (loaded.Building.Outline.AsVertices() is not { } vo) return null;
        var file = loaded.Placement.File;
        var style = project.Map.Style ?? new MapStyle();
        double ppu = style.Ppu ?? 100, patPpu = style.PatternPpu ?? 100;
        bool floorMode = vo.Mode == "floor";
        var b = Flattened(loaded.Building, RoomOutline.DrawTolerance(style));

        var outline = new RoomOutline(style, loaded, b, vo);
        outline.CheckHeights(file, diags);
        double H = outline.Height, T = outline.Thickness;
        var shell = new RoomShell(project, b, vo, outline, style.LineWidth ?? 0.03, file, diags);
        var (F, R) = (shell.F, shell.R);

        // ---- 外周の壁に付ける物
        var outer = RoomDoors.Build(project, b, outline, shell.Inside, floorMode, patPpu, file, diags);
        var windows = WindowShapes.Build(project, b, vo, outline.Place, outline.Tolerance, outline.VerticesCcw, outline.HeightOf, outline.ThicknessOf, outline.IsOpen, floorMode, outer.Doors, shell.Ceilings, file, diags);
        var loop = Shapes.F.CreateLineString(outline.Ring.Append(outline.Ring[0]).Select(p => new Coordinate(p.X, p.Y)).ToArray());
        var (pillars, stands) = RoomPillars.Build(project, b, vo, outline.Vertices, loop, F, shell.Inside, R, shell.Bfull, outer.Openings, H, outline.HeightNear, shell.Ceilings, outline.ThicknessNear, floorMode, outline.Place, file, diags);

        // ---- 領域の境界
        var partitions = new PartitionWalls(project, b, F, H, T, outline.ThicknessNear, patPpu, outline.Place, file, diags);
        List<DoorInfo> doors = [.. outer.Doors, .. partitions.Doors];   // 領域の境界のドアも、ゲームには同じドアとして渡す
        var thin = PartitionWalls.Occlude(partitions.Walls, pillars, shell.GlassInner.Count == 0 ? shell.InnerFaces : shell.InnerFaces.Except(shell.GlassInner).ToList(), H);
        var innerGlass = GlassEdges.OnPartitions(project, thin, H, R, Shapes.Union([shell.Bfull.Difference(R), .. thin.Where(w => w.Glass == null).Select(w => w.Cap), .. pillars.Select(p => p.Cap)]));
        var innerWindows = WindowShapes.OnPartitions(project, b, thin, H, T, outline.Place, file, diags);
        List<G> dividers = [.. partitions.Dividers, .. CircleDividers(outline)];
        var regions = Regions(b, F, dividers, outline.Place, file, diags);
        var levels = new FloorLevels(regions, b.Interior?.Regions?.Default, shell.InnerFaces);

        // ---- 当たり判定・影・ミニマップ・画像の範囲
        double tolerance = (style.ColliderTolerancePx ?? 1.0) / ppu;
        var (objectColliders, objectShadows) = ObjectsBuilder.Solids(project, ObjectHost.Of(loaded), diags);
        var collision = new RoomCollision(project, b, outline, shell, levels, tolerance)
        {
            Doors = outer, Windows = windows, InnerWindows = innerWindows, Partitions = thin,
            Pillars = [.. pillars.Where(p => p.Collider).Select(p => (p.V, p.Cap)), .. stands.Where(p => p.Collider).Select(p => (p.Blocked, p.Top))],
            ObjectColliders = objectColliders, ObjectShadows = objectShadows,
        };
        var minimap = MinimapShape.Of(F, shell.Ceiling(0.5, false), outer.Openings, thin, H, outline.Widest, tolerance);
        var canvas = RoomCanvas.Of(Shapes.Union([shell.B, F, .. shell.Rims.Select(x => x.Top), .. shell.Rims.SelectMany(x => x.Faces).Select(f => (G)f.Quad)]).EnvelopeInternal, ppu);
        var solidEdge = F.Boundary.Difference(Shapes.Union(shell.OpenLines.Select(l => l.Buffer(0.05))));
        var output = new RoomOutput(project, b, regions, H, T)
        {
            Id = loaded.Placement.Id, Canvas = canvas, Minimap = minimap, Doors = doors, Walls = collision.Walls(), Shadows = collision.Shadows(),
            Sights = new SightLines(b, regions, doors, H, solidEdge, outline.Place).Build(levels.Ledges).Select(l => l with { Line = [.. collision.Simplified([.. l.Line])] }).ToList(),
        }.ToJson();

        (var glass, doors) = GlassEdges.TakeJambs(shell.Glass, doors);
        (innerGlass, doors) = GlassEdges.TakeJambs(innerGlass, doors);
        return new RoomBuildResult
        {
            Id = loaded.Placement.Id, H = H, T = T, Ppu = ppu, PatternPpu = patPpu, Output = output, Canvas = canvas,
            // 外周の壁
            Vertices = outline.Vertices, Ring = outline.Ring, Loop = loop, EdgeHeight = shell.HeightAlong, EdgeThickness = outline.ThicknessAlong,
            F = F, R = R, Bfull = shell.Bfull, B = shell.B, O = outer.Openings, InnerFaces = shell.InnerFaces, ExteriorFaces = shell.ExteriorFaces,
            ChangedFaces = [.. shell.AsOuter, .. shell.AsInner], FacesOf = r => WallFace.Of(project, loaded.Building, r),
            Hidden = shell.Hidden.All, HiddenFaces = shell.Hidden.Faces, Ceilings = shell.Ceilings, Rims = shell.Rims,
            OpenEdges = [.. outline.Edges.Where(outline.IsOpen).Select(i => Shapes.F.CreateLineString([Point(outline.Vertices[i]), Point(outline.Next(i))]))],
            Glass = glass, GlassCap = shell.GlassCap, GlassFaces = shell.GlassInner.Concat(shell.GlassOuter).ToHashSet(), GlassFloor = shell.GlassFloor(glass, outer.Openings, floorMode),
            Windows = [.. WindowShapes.Shown(windows, shell.ShownExterior, outer.Openings, file, diags), .. innerWindows],
            // 部屋の中
            Doors = doors, Pillars = pillars, Stands = stands, ThinWalls = thin, InnerGlass = innerGlass, Regions = regions, Passages = partitions.Passages, Levels = levels,
            Railings = [.. RailingLine.OnPartitions(b, F, outline.Place), .. RailingLine.OnEdges(project, vo, outline.Segments, shell.Beside)],
            Solids = () =>
            [
                .. shell.EdgeWalls.Solids(), .. shell.Ceilings.SelectMany(c => c.Solids()), .. thin.Select(w => new WallSolid(w.Base, H)),
                .. pillars.Select(p => new WallSolid(Shapes.Translate(p.Cap, 0, -p.Height), p.Height)), .. stands.Select(p => new WallSolid(p.Foot, p.Height)),
            ],
        };
    }

    static Coordinate Point(RoomPoint p) => new(p.X, p.Y);

    /// <summary>曲線の境界を折れ線にした建物（この後は、点の多い折れ線の境界と同じ）</summary>
    static Building Flattened(Building b, double tolerance)
    {
        if (b.Interior?.Partitions is not { } partitions || !partitions.Any(p => p.Curve is { Count: > 1 })) return b;
        return b with { Interior = b.Interior with { Partitions = partitions.Select(p => p.Curve is { Count: > 1 } curve
            ? p with { Points = SmoothCurves.Flatten(curve, false, tolerance).Select(q => new RoomPoint(q.X, q.Y)).ToList(), Curve = null } : p).ToList() } };
    }

    /// <summary>circle の曲線の、輪郭にならなかった側の円弧（divider）</summary>
    static IEnumerable<G> CircleDividers(RoomOutline outline)
    {
        foreach (int i in outline.Edges)
        {
            if (outline.Edge(i)?.Curve?.Circle is not { Divider: true } circle) continue;
            var (a, c) = (outline.Vertices[i], outline.Next(i));
            var opposite = Curves.CirclePoints(a, c, circle, outline.VerticesCcw).Opposite;
            yield return Shapes.F.CreateLineString(Curves.Arc(c, opposite, a, outline.Tolerance).Append(a).Select(Point).ToArray());
        }
    }

    /// <summary>床を境界で分けた領域と、その設定</summary>
    static List<(G Shape, RegionItem? Item)> Regions(Building b, G F, List<G> dividers, Func<RoomPoint, RoomPoint> place, string file, DiagnosticLog diags)
    {
        var lines = new List<G>();
        foreach (var p in Shapes.Polys(F))
        {
            lines.Add(Shapes.F.CreateLineString(p.Shell.Coordinates));
            foreach (var h in p.Holes) lines.Add(Shapes.F.CreateLineString(h.Coordinates));
        }
        lines.AddRange(dividers);
        var noded = Shapes.Union(lines);
        var pz = new Polygonizer();
        pz.Add(noded);
        var Fb = F.Buffer(1e-6);
        var faces = pz.GetPolygons().Where(g => Fb.Contains(g.InteriorPoint)).ToList();
        var assigned = new RegionItem?[faces.Count];
        var items = b.Interior?.Regions?.Items ?? new();
        for (int k = 0; k < items.Count; k++)
        {
            var seed = place(items[k].Seed);
            var pt = Shapes.F.CreatePoint(new Coordinate(seed.X, seed.Y));
            int hit = faces.FindIndex(g => g.Contains(pt));
            if (hit < 0)
            {
                diags.Add(DiagnosticCode.RegionSeedOutside, file, $"/interior/regions/items/{k}/seed", new { id = items[k].Id, seed = items[k].Seed.ToString() });
                continue;
            }
            if (assigned[hit] != null)
                diags.Add(DiagnosticCode.RegionDuplicate, file, $"/interior/regions/items/{k}", new { id = items[k].Id, other = assigned[hit]!.Id });
            assigned[hit] = items[k];
        }
        return faces.Select((g, i) => (g.Intersection(F), assigned[i])).ToList();
    }

    /// <summary>形を PolygonCollider2D の経路の一覧（外周と穴、閉じない点列）にする（今の shape_paths）</summary>
    public static IEnumerable<IEnumerable<Coordinate>> ShapePaths(G g)
    {
        foreach (var p in Shapes.Polys(g).Select(Shapes.OrientPolygon))
        {
            yield return p.Shell.Coordinates.SkipLast(1);
            foreach (var h in p.Holes) yield return h.Coordinates.SkipLast(1);
        }
    }
}
