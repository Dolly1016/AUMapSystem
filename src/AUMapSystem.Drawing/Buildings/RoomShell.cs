using AUMapSystem.Geometry;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>外周の壁の形: 床（F）→ 壁面まで（R）→ 上面まで（Bfull）→ 外壁まで（B）と、壁面・天井・半透明な壁・床の縁</summary>
sealed class RoomShell
{
    readonly RoomOutline outline;
    readonly G plain;
    /// <summary>壁面を天井の線まで伸ばす天井</summary>
    readonly List<CeilingShape> whole;

    /// <summary>輪郭の中の全部。F は、床に見える所（floor モードでは、手前の壁の分だけ狭い）</summary>
    public G Inside { get; }
    public G F { get; }
    public G R { get; }
    public G Bfull { get; }
    public G B { get; }
    public EdgeWalls EdgeWalls { get; }
    public List<Shapes.Face> InnerFaces { get; }
    public List<Shapes.Face> ExteriorFaces { get; }
    /// <summary>もとと逆の側として描く壁面: 外壁にした内壁と、内壁にした外壁</summary>
    public List<Shapes.Face> AsOuter { get; }
    public List<Shapes.Face> AsInner { get; }
    public List<CeilingShape> Ceilings { get; }
    public List<LineString> OpenLines { get; }
    public G Beside { get; }
    public List<FloorRimShape> Rims { get; }
    /// <summary>半透明な壁と、その上面・壁面</summary>
    public List<GlassWall> Glass { get; }
    public G GlassCap { get; }
    public List<Shapes.Face> GlassInner { get; }
    public List<Shapes.Face> GlassOuter { get; }
    public HiddenWalls Hidden { get; }

    /// <summary>厚さを scale 倍にした上面まで（曲線の天井は入れない）</summary>
    public G Ceiling(double scale, bool ends = true) => outline.SameThickness ? Shapes.BufferMitre(plain, outline.Thickness * scale) : EdgeWalls.Around(scale, ends);
    G Lifted(double scale) => Ceilings.Count == 0 ? Ceiling(scale) : Shapes.Union([Ceilings.Aggregate(Ceiling(scale), (band, c) => c.Lift(band, scale)), R]);
    Shapes.Face Raise(Shapes.Face f) => whole.FirstOrDefault(c => c.Covers(f))?.Raise(f) ?? f;

    /// <summary>壁の高さ（曲線の天井の下は、天井までの高さ）</summary>
    public double HeightAlong(Coordinate a, Coordinate c) => whole.FirstOrDefault(x => x.Covers(new(Shapes.Empty, a, c)))?.Height ?? outline.HeightAlong(a, c);

    /// <summary>手前の半透明な壁の後ろに見える床</summary>
    public G GlassFloor(IReadOnlyList<GlassWall> glass, G openings, bool floorMode)
    {
        if (glass.Count == 0) return Shapes.Empty;
        var below = glass.Select(g => floorMode ? Shapes.SolidDifference(Inside.Intersection(g.Area), F) : g.FloorBelow(F, outline.Thickness));
        return Shapes.SolidDifference(Shapes.Union(below), Shapes.Union([openings, Hidden.Faces]));
    }

    /// <summary>外壁として見える所</summary>
    public G ShownExterior()
    {
        var shown = Shapes.Union(ExteriorFaces.Concat(AsInner).Select(f => (G)f.Quad));
        return Hidden.Faces.IsEmpty ? shown : Shapes.SolidDifference(shown, Hidden.Faces);
    }

    public RoomShell(MapProject project, Building b, VertexOutline vo, RoomOutline outline, double lineWidth, string file, DiagnosticLog diags)
    {
        this.outline = outline;
        var segments = outline.Segments;
        bool floorMode = vo.Mode == "floor", drawExt = b.Walls?.Exterior is not { IsSet: true, Value: null };
        Inside = Shapes.Orient(Shapes.Polygon(outline.Ring.Select(p => (p.X, p.Y))).Buffer(0));
        F = Inside;
        if (floorMode)
        {
            var bands = Shapes.ExtrudeEdges(Inside, -1, (a, c2) => -outline.FaceAlong(a, c2)).Select(f => (G)f.Quad).ToList();
            if (bands.Count > 0) F = Shapes.Orient(Inside.Difference(Shapes.Union(bands)).Buffer(0));
        }
        InnerFaces = Shapes.ExtrudeEdges(F, +1, outline.FaceAlong);
        R = Shapes.Union(new[] { F }.Concat(InnerFaces.Select(f => (G)f.Quad)));
        EdgeWalls = new EdgeWalls(R, segments);
        plain = R;
        // 曲線の天井: 壁面を天井の線まで伸ばし（raised は、足元から 1 枚にした壁面）、上面の帯を線に沿わせる
        Ceilings = CeilingShape.Build(b, vo, outline.Place, outline.Tolerance, InnerFaces, segments, outline.IsOpen, file, diags);
        whole = Ceilings.Where(c => c.Ceiling.Whole).ToList();
        if (Ceilings.Count > 0) R = Shapes.Union([F, .. InnerFaces.Select(f => (G)Raise(f).Quad), .. Ceilings.Select(c => c.Area)]);
        Bfull = Lifted(1);
        // 半透明な壁は、上面の帯も、その辺の分だけ半透明になる
        var glassEdges = new GlassEdges(project, b, vo, segments, outline.IsOpen, file, diags);
        var glassCaps = glassEdges.Caps(R, Bfull, EdgeWalls, Ceilings);
        GlassCap = Shapes.Union(glassCaps.Values);
        // 壁なしの辺の下には、外壁も無い
        OpenLines = segments.Where(s => s.Open).Select(s => s.Base).ToList();
        bool OnOpen(Coordinate a, Coordinate c2) => OpenLines.Any(l => l.Distance(Shapes.F.CreatePoint(new Coordinate((a.X + c2.X) / 2, (a.Y + c2.Y) / 2))) < 1e-4);
        ExteriorFaces = drawExt ? Shapes.ExtrudeEdges(Bfull, -1, (a, c2) => OnOpen(a, c2) ? 0 : outline.HeightAlong(a, c2)) : new();
        Beside = vo.Vertices.Any(v => v.Edge is { Railing: not null } or { FloorRim: not null }) ? EdgeWalls.Beside() : Shapes.Empty;
        Rims = FloorRimShape.Build(project, F, segments, i => vo.Vertices[i].Edge?.FloorRim, Beside);
        B = Shapes.Union(new[] { Bfull }.Concat(ExteriorFaces.Select(f => (G)f.Quad)));
        // 描き方を変える辺で壁面を分ける。形（B）は、分ける前の壁面から作る
        if (glassEdges.Any)
        {
            InnerFaces = WallFace.Split(InnerFaces, false, segments, glassEdges.Has).Faces;
            ExteriorFaces = GlassEdges.CutOuter(WallFace.Split(ExteriorFaces, true, segments, glassEdges.Has).Faces, GlassCap);
        }
        bool Changed(EdgeSegment e, string face) => vo.Vertices[e.Index].Edge?.WallFace == face;
        (InnerFaces, var asOuter) = WallFace.Split(InnerFaces, false, segments, e => Changed(e, WallFaces.Outer));
        if (whole.Count > 0) (InnerFaces, asOuter) = (InnerFaces.Select(Raise).ToList(), InnerFaces.Where(asOuter.Contains).Select(Raise).ToList());
        (ExteriorFaces, var asInner) = WallFace.Split(ExteriorFaces, true, segments, e => Changed(e, WallFaces.Inner));

        GlassInner = InnerFaces.Where(glassEdges.Inner).ToList();
        GlassOuter = ExteriorFaces.Where(f => GlassEdges.Outer(f, GlassCap)).ToList();
        Glass = glassEdges.Build(vo, outline.Place, outline.Tolerance, outline.HeightOf, glassCaps, Ceilings, GlassInner, GlassOuter);
        AsOuter = asOuter;
        AsInner = asInner;
        Hidden = new HiddenWalls(outline, vo, b.Doors, R, Lifted, EdgeWalls, Ceilings, lineWidth);
    }
}
