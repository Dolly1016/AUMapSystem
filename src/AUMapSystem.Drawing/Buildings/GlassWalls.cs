using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>壁の全体に広げた窓（半透明な壁）の、壁面の片側</summary>
/// <param name="Height">壁面の一番高い所の高さ</param>
/// <param name="Top">壁面の上の端（始点からの長さと高さ。見る人の左から右）</param>
/// <param name="Joined">左と右で、同じ見た目の半透明な壁へ続くか</param>
/// <param name="Pieces">壁面と、その上の位置</param>
sealed record GlassSide(bool Outer, double Length, double Height, List<(double U, double H)> Top, (bool Left, bool Right) Joined, List<(WindowPiece Piece, Shapes.Face Face)> Pieces);

/// <summary>壁の全体に広げた窓のうち、同じ見た目の物</summary>
/// <param name="Pointer">窓を書いた所（JSON Pointer）</param>
/// <param name="Cap">壁の上面の帯</param>
/// <param name="Faces">壁面（Sides に入らない、壁の端の面も）</param>
/// <param name="Place">描いた線（DrawnCurve）の割合の座標 → 置いた所の座標</param>
sealed record GlassWall(string Pointer, WallWindow Window, WindowStyle Style, double Height, G Cap, List<Shapes.Face> Faces, List<GlassSide> Sides, Func<RoomPoint, RoomPoint> Place)
{
    public G Area => Shapes.Union([Cap, .. Faces.Select(f => (G)f.Quad)]);

    /// <summary>手前の壁の後ろに続く床</summary>
    /// <param name="thickness">壁の厚さ（長さを決めていなければ、壁の足元まで続ける）</param>
    public G FloorBelow(G floor, double thickness)
    {
        var outer = Sides.Where(s => s.Outer).SelectMany(s => s.Pieces).Select(p => (G)p.Face.Quad).ToList();
        double length = Style.Floor ?? Math.Max(Height, outer.Count == 0 ? 0 : Sides.Where(s => s.Outer).Max(s => s.Height)) + 2 * thickness;
        return length <= 0 ? Shapes.Empty : Shapes.SolidIntersection(Shapes.SolidDifference(Shapes.Sweep(floor, 0, -length), floor), Shapes.BufferMitre(Shapes.BufferMitre(Shapes.Union([Cap, .. outer]), 0.01), -0.01));   // 曲がった壁の、上面と壁面の間のごく細いすき間で、床を途切れさせない
    }
}

/// <summary>窓を壁の全体に広げた辺</summary>
sealed class GlassEdges
{
    readonly Dictionary<int, (int Index, WallWindow Window, string Look)> edges = new();
    readonly MapProject project;
    readonly IReadOnlyList<EdgeSegment> segments;
    readonly List<GlassRun> runs;

    public GlassEdges(MapProject project, Building b, VertexOutline vo, IReadOnlyList<EdgeSegment> segments, Func<int, bool> open, string file, DiagnosticLog diags)
    {
        (this.project, this.segments, runs) = (project, segments, GlassRuns.Of(project, b));
        foreach (var (w, k) in (b.Windows ?? new()).Select((w, k) => (w, k)).Where(x => x.w.Full == true))
        {
            int i = vo.Vertices.FindIndex(v => Names.Same(v.Id, w.Edge ?? ""));
            if (i < 0 || project.AssetType(WindowStyle.Section, w.Type) == null) continue;   // 参照の検査で知らせている
            if (open(i)) { diags.Add(DiagnosticCode.WindowOnOpenEdge, file, $"/windows/{k}/edge", new { edge = Named.VertexLabel(b, w.Edge ?? "") }); continue; }
            if (b.Windows!.Any(o => !ReferenceEquals(o, w) && Names.Same(o.Edge ?? "", w.Edge ?? ""))) diags.Add(DiagnosticCode.WindowOverlap, file, $"/windows/{k}", new { what = UiText.T("asset.kind.window") });
            edges.TryAdd(i, (k, w, Run(runs, null, k)));
        }
    }

    /// <summary>続いた半透明な壁の、組の名前（同じ組なら、境目の線を引かない）</summary>
    public static string Run(List<GlassRun> runs, int? partition, int window) => $"{runs.FindIndex(r => r.Windows.Contains((partition, window)))}";

    public bool Any => edges.Count > 0;
    public bool Has(EdgeSegment e) => edges.ContainsKey(e.Index);

    /// <summary>壁面の足元（外壁では上端）の線 a → b に一番近い、同じ側を向く辺</summary>
    EdgeSegment? Near(Coordinate a, Coordinate b, bool south)
    {
        var mid = Shapes.F.CreatePoint(new Coordinate((a.X + b.X) / 2, (a.Y + b.Y) / 2));
        return segments.Where(e => !e.Open && (south ? e.Ny < -0.02 : e.Ny > 0.02)).MinBy(e => e.Base.Distance(mid));
    }

    public bool Inner(Shapes.Face f) => Any && Near(f.A, f.B, false) is { } e && Has(e);

    /// <summary>壁の上面のうち、半透明な壁の所を、見た目ごとに。角は、ふつうの壁があればその壁の物になる</summary>
    public Dictionary<string, G> Caps(G room, G full, EdgeWalls walls, List<CeilingShape> ceilings)
    {
        if (!Any) return [];
        EdgeSegment Owner(Coordinate a, Coordinate b, double nx, double ny)
        {
            var mid = Shapes.F.CreatePoint(new Coordinate((a.X + b.X) / 2, (a.Y + b.Y) / 2));
            foreach (var c in ceilings)
            {
                if (Shapes.F.CreateLineString([.. c.Top]).Distance(mid) < 1e-4
                    && segments.FirstOrDefault(s => s.North && c.Edges.Contains(s.Index) && mid.X >= Math.Min(s.A.X, s.B.X) - 1e-6 && mid.X <= Math.Max(s.A.X, s.B.X) + 1e-6) is { } under) return under;
                // 天井の両脇の縦の縁は、隣の壁へ続く
                for (int side = 0; side < 2; side++)
                    if (Math.Abs(nx) > 0.9 && nx > 0 == (side == 1) && Math.Abs(mid.X - c.Ends[side].At.X) < 1e-6 && mid.Y > c.Ends[side].At.Y - 1e-6 && c.Ends[side].Next is { Open: false } next) return next;
            }
            return walls.Owner(a, b, nx, ny);
        }
        G Band(Func<EdgeSegment, bool> of) => Shapes.Union([EdgeWalls.Widen(room, (a, b, nx, ny) => Owner(a, b, nx, ny) is var e && of(e) ? e.Width : 0),
            .. walls.WallEnds().Where(e => e.Upper && of(e.Edge)).Select(e => e.Strip(e.Edge.Width))]);
        var taken = Shapes.Union([room, Band(e => !Has(e))]);
        var caps = new Dictionary<string, G>();
        foreach (var look in edges.Values.Select(e => e.Look).Distinct())
        {
            var cap = Shapes.SolidDifference(Shapes.SolidIntersection(Band(e => edges.TryGetValue(e.Index, out var x) && x.Look == look), full), taken);
            caps[look] = cap;
            taken = Shapes.Union([taken, cap]);
        }
        return caps;
    }

    /// <summary>壁の上面から glass を除いた残り。計算の誤差でできる、ごく細い切れ端は残さない</summary>
    public static G Rest(G cap, G glass)
    {
        const double Thin = 0.005;
        return Shapes.Union(Shapes.Polys(Shapes.SolidDifference(cap, glass)).SelectMany(p =>
        {
            var core = p.Buffer(-Thin);
            if (core.IsEmpty) return [];
            // 太い所につながった切れ端は、太い所のまわりだけを残して落とす
            return Shapes.Polys(Shapes.SolidIntersection(p, Shapes.BufferMitre(core, 2 * Thin)));
        }));
    }

    /// <summary>外壁を、上面が半透明な所の端で分ける</summary>
    public static List<Shapes.Face> CutOuter(List<Shapes.Face> faces, G cap)
    {
        var near = cap.Buffer(1e-6);
        return faces.SelectMany(f =>
        {
            double dx = f.B.X - f.A.X, off = f.Quad.EnvelopeInternal.MinY - Math.Min(f.A.Y, f.B.Y);
            var on = Shapes.F.CreateLineString([f.A, f.B]).Intersection(near);
            var at = Enumerable.Range(0, on.NumGeometries).Select(i => on.GetGeometryN(i).EnvelopeInternal).Where(e => !e.IsNull && e.Width > 1e-4).SelectMany(e => new[] { e.MinX, e.MaxX })
                .Select(x => (x - f.A.X) / dx).Where(t => t > 1e-4 && t < 1 - 1e-4).Order().Prepend(0).Append(1).ToList();
            if (at.Count == 2) return [f];
            Coordinate P(double t) => t == 0 ? f.A : t == 1 ? f.B : new(f.A.X + dx * t, f.A.Y + (f.B.Y - f.A.Y) * t);
            return at.Zip(at.Skip(1), (s, t) => (A: P(s), B: P(t))).Select(p => new Shapes.Face(Shapes.Quad(p.A, p.B, new(p.B.X, p.B.Y + off), new(p.A.X, p.A.Y + off)), p.A, p.B));
        }).ToList();
    }

    /// <summary>外壁の壁面が、半透明な壁の物か</summary>
    public static bool Outer(Shapes.Face f, G cap) => !cap.IsEmpty && cap.Distance(Shapes.F.CreatePoint(new Coordinate((f.A.X + f.B.X) / 2, (f.A.Y + f.B.Y) / 2))) < (Math.Abs(f.B.X - f.A.X) < 0.01 ? 0.02 : 1e-5);   // ごく細い壁面は、隣の物にする

    public List<GlassWall> Build(VertexOutline vo, Func<RoomPoint, RoomPoint> place, double tolerance, Func<int, double> height, Dictionary<string, G> caps, List<CeilingShape> ceilings, IReadOnlyCollection<Shapes.Face> inner, IReadOnlyCollection<Shapes.Face> outer)
    {
        int n = vo.Vertices.Count;
        return edges.GroupBy(e => e.Value.Look).Select(group =>
        {
            var sides = new List<GlassSide>();
            var faces = new List<Shapes.Face>();
            foreach (var (i, w) in group.OrderBy(e => e.Key))
            {
                bool Same(int k) => edges.TryGetValue((k + n) % n, out var o) && o.Look == w.Look;
                var line = Curves.EdgeLine(vo, i, tolerance).Select(place).ToList();
                foreach (var (own, south) in new[] { (inner, false), (outer, true) })
                    if (Side(own.Where(f => Near(f.A, f.B, south)?.Index == i).ToList(), line, south, height(i), south ? [] : ceilings.Where(c => c.Ceiling.Whole && c.Edges.Contains(i)).ToList(), (Same(i - 1), Same(i + 1))) is { } side) sides.Add(side);
            }
            faces.AddRange(inner.Concat(outer).Where(f => edges.TryGetValue(Near(f.A, f.B, outer.Contains(f))?.Index ?? -1, out var o) && o.Look == group.Key));
            var first = group.MinBy(e => e.Key).Value;
            return new GlassWall($"/windows/{first.Index}", first.Window, WindowStyle.Of(project, first.Window), height(group.Min(e => e.Key)), caps[group.Key], faces, sides, p => place(runs[int.Parse(group.Key)].Place(p)));
        }).ToList();
    }

    /// <summary>同じ側を向く壁面を、足元の線 line に沿って 1 枚に広げる</summary>
    /// <param name="joined">line の始点と終点の先が、同じ見た目の半透明な壁か</param>
    internal static GlassSide? Side(IReadOnlyList<Shapes.Face> faces, List<RoomPoint> line, bool south, double height, IReadOnlyList<CeilingShape> ceilings, (bool Start, bool End) joined)
    {
        double length = Polyline.Length(line);
        // 線の端より先の点は、線を延ばした長さで数える（始点より前は負）
        double Along(Coordinate c)
        {
            double Past(RoomPoint end, RoomPoint before) => Math.Max(0, ((c.X - end.X) * (end.X - before.X) + (c.Y - end.Y) * (end.Y - before.Y)) / Math.Max(1e-9, Math.Sqrt(Math.Pow(end.X - before.X, 2) + Math.Pow(end.Y - before.Y, 2))));
            double at = Polyline.Along(line, new(c.X, c.Y));
            return at < 1e-6 ? -Past(line[0], line[1]) : at > length - 1e-6 ? length + Past(line[^1], line[^2]) : at;
        }
        var wide = faces.Select(f => (Face: f, L: f.A.X < f.B.X ? f.A : f.B, R: f.A.X < f.B.X ? f.B : f.A)).Where(f => f.R.X - f.L.X > 1e-6 && Math.Abs(Along(f.L) - Along(f.R)) > 1e-6).OrderBy(f => f.L.X).ToList();
        if (wide.Count == 0 || length < 1e-6) return null;
        bool back = wide.Sum(f => Along(f.R) - Along(f.L)) < 0;
        double U(Coordinate c) => back ? length - Along(c) : Along(c);
        double drop = south ? height : 0, tall = height;
        var pieces = new List<(WindowPiece, Shapes.Face)>();
        var top = new List<(double U, double H)>();
        foreach (var (f, l, r) in wide)
        {
            var (u0, u1) = (U(l), U(r));
            pieces.Add((new(f.Quad, new(l.X, l.Y - drop), new(r.X, r.Y - drop), u0, u1, south), f));
            var above = ceilings.FirstOrDefault(c => c.Covers(f));
            var xs = above == null ? [l.X, r.X] : above.Top.Select(p => p.X).Where(x => x > l.X + 1e-9 && x < r.X - 1e-9).Prepend(l.X).Append(r.X);
            foreach (double x in xs)
            {
                double t = (x - l.X) / (r.X - l.X);
                double h = above?.HeightAt(new(x, l.Y + (r.Y - l.Y) * t)) ?? height;
                tall = Math.Max(tall, h);
                top.Add((u0 + (u1 - u0) * t, h));
            }
        }
        // ほかの壁の中へ入って見えない所は、長さに数えない（枚数を増やしたとき、端の 1 枚が狭くならないように）
        var seen = pieces.SelectMany(p => new[] { p.Item2.Quad.EnvelopeInternal.MinX, p.Item2.Quad.EnvelopeInternal.MaxX }.Select(x => p.Item1.From + (p.Item1.To - p.Item1.From) * Math.Clamp((x - p.Item1.A.X) / (p.Item1.B.X - p.Item1.A.X), 0, 1))).ToList();
        double from = seen.Min();
        length = seen.Max() - from;
        pieces = pieces.Select(p => (p.Item1 with { From = p.Item1.From - from, To = p.Item1.To - from }, p.Item2)).ToList();
        top = top.Select(t => (t.U - from, t.H)).ToList();
        if (length < 1e-6) return null;
        return new(south, length, tall, top, back ? (joined.End, joined.Start) : joined, pieces);
    }

    /// <summary>左右の壁のドアの上端に見える壁の端の面を、その壁が半透明なら、半透明な壁の面にする</summary>
    public static (List<GlassWall> Walls, List<DoorInfo> Doors) TakeJambs(List<GlassWall> walls, List<DoorInfo> doors)
    {
        if (walls.Count == 0) return (walls, doors);
        walls = [.. walls];
        doors = doors.Select(d =>
        {
            if (d.Jamb is not { } j) return d;
            var box = Shapes.Box(j[0], j[1], j[2], j[3]);
            int k = walls.FindIndex(w => w.Cap.Intersection(box).Area > box.Area / 2);
            if (k < 0) return d;
            walls[k] = walls[k] with { Cap = Shapes.SolidDifference(walls[k].Cap, box), Faces = [.. walls[k].Faces, new(Shapes.Quad(new(j[0], j[1]), new(j[2], j[1]), new(j[2], j[3]), new(j[0], j[3])), new(j[0], j[1]), new(j[2], j[1]))] };
            return d with { Jamb = null };
        }).ToList();
        return (walls, doors);
    }

    /// <summary>領域の境界の、半透明な壁</summary>
    public static List<GlassWall> OnPartitions(MapProject project, List<ThinWall> thin, double height, G room, G solid)
    {
        var walls = new List<GlassWall>();
        G taken = solid;
        foreach (var same in thin.Where(w => w.Glass != null).GroupBy(w => w.Glass!.Look))
        {
            var cap = Shapes.SolidDifference(Shapes.Union(same.Select(w => w.Cap)), taken);
            taken = Shapes.Union([taken, cap]);
            var faces = same.SelectMany(w => w.Faces).SelectMany(f => Shapes.Polys(Shapes.SolidDifference(Shapes.SolidIntersection(f.Quad, room), taken)).Where(q => q.Area > 1e-6).Select(q => f with { Quad = q })).ToList();
            var sides = same.Select(w =>
            {
                var line = w.Foot.Select(c => new RoomPoint(c.X, c.Y)).ToList();
                var foot = Shapes.F.CreateLineString([.. w.Foot]);
                // 壁の端の面（足元の線を横切る面）は入れない
                bool Along(Shapes.Face f) => foot.Distance(Shapes.F.CreatePoint(new Coordinate((f.A.X + f.B.X) / 2, (f.A.Y + f.B.Y) / 2))) > w.Thickness / 2 - 1e-3 && Math.Abs(Polyline.Along(line, new(f.A.X, f.A.Y)) - Polyline.Along(line, new(f.B.X, f.B.Y))) > Math.Min(0.05, w.Thickness / 2);
                var own = w.Faces.Where(Along).Select(f => (f.A, f.B)).ToHashSet();
                return Side(faces.Where(f => own.Contains((f.A, f.B))).ToList(), line, false, height, [], (false, false));
            }).OfType<GlassSide>().ToList();
            var g = same.First().Glass!;
            walls.Add(new(g.Pointer, g.Window, WindowStyle.Of(project, g.Window), height, cap, faces, sides, g.Place));
        }
        return walls;
    }
}

/// <summary>領域の境界の壁の全体に広げた窓</summary>
public sealed record PartitionGlass(string Pointer, WallWindow Window, string Look, Func<RoomPoint, RoomPoint> Place);
