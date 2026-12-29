using System.Text.Json.Nodes;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Geometry;

/// <summary>
/// 通路（LinkOutline）を、生成の前に、ふつうの部屋の建物に直す。
///   1. 端: ドア → その位置、at → 近い壁、どちらも無ければ、向き合う壁などの候補から、道が一番短く曲がりの少ない組を選ぶ
///   2. 道: まっすぐ → だめなら、ほかの部屋を避ける直角の道（曲がりを嫌う最短の道）
///   3. 枝: 3 つ目からの端は、前に作った道へ、まっすぐ（だめなら、ほかの部屋を避けて曲がりながら）つなぐ
///   4. 道に幅を付けて 1 つの輪郭にし、角を斜め・丸にする。両側に開口を付ける
/// 部屋になるので、壁の見た目・床・柵などは部屋と同じ描き方になる。ミニマップだけは、書いていなければ廊下の色（hall）で塗る
/// </summary>
public static class LinkCorridors
{
    const string Prefix = "d-opening-";
    const double HorizontalWidth = 1.1, VerticalWidth = 1.4, DoorMargin = 0.075, Clear = 0.15, BendCost = 1.5, Candidates = 8;
    /// <summary>部屋の口の枠と、通路の床の端の間。枝の付け根の枠は、部屋の口の枠からこれだけ離れていなければ置かない</summary>
    const double FrameInset = 0.06, FrameGap = 1;

    /// <summary>端になれる所: 辺の上の範囲 [Lo, Hi]（開口の中心の座標。横の辺なら x）。Line は、もう一方の座標</summary>
    sealed record Place(LoadedBuilding Room, string Side, double Lo, double Hi, double Line, Door? Door, double Width, int Edge, LinkEnd? Spec = null);

    /// <summary>決めた端。(X, Y) は通路の床の端の中心。Hidden は、部屋の壁が高くて、通路が開口から見えるだけの長さ</summary>
    sealed record End(Place Place, double Along, double X, double Y, double Hidden)
    {
        public (int X, int Y) Out => Place.Side switch { "north" => (0, 1), "south" => (0, -1), "east" => (1, 0), _ => (-1, 0) };
        public bool Vertical => Place.Side is "north" or "south";
    }

    sealed record Leg(double X0, double Y0, double X1, double Y1, double Width) { public bool Vertical => Math.Abs(X0 - X1) < 1e-6; }

    public static MapProject Expand(MapProject p, DiagnosticLog diags)
    {
        var links = p.Buildings.Values.Where(b => !b.Building.Outline.IsRoom).ToList();
        if (links.Count == 0) return p;
        var buildings = p.Buildings.ToDictionary(kv => kv.Key, kv => kv.Value);
        var rooms = p.Buildings.Values.Where(b => b.Building.Outline.IsRoom).ToList();
        var obstacles = PreparedGeometryFactory.Prepare(Shapes.Union(rooms.Select(r => Visible(p, r))).Buffer(-0.01));
        foreach (var link in links)
        {
            var made = new Maker(p, link, rooms, obstacles).Make(out var openings);
            if (made == null)
            {
                // つなぐ建物・ドアが無い、足りないのは、検査で知らせている
                if (link.Building.Outline.LinkedTo is { Count: >= 2 } ends && ends.All(e => rooms.Find(r => Names.Same(r.Placement.Id, e.Building)) is { } room && (e.Door == null || room.Building.Doors?.Any(d => Names.Same(d.Id, e.Door)) == true)))
                    diags.Add(DiagnosticCode.CorridorNoRoute, link.Placement.File, "/outline", new { corridor = link.Building.DisplayName });
                continue;
            }
            buildings[link.Placement.Id] = link with { Building = made };
            foreach (var (room, door) in openings)
            {
                var b = buildings[room];
                buildings[room] = b with { Building = b.Building with { Doors = [.. b.Building.Doors ?? [], door] } };
            }
        }
        return p.With(p.Map, buildings, p.Unplaced);
    }

    /// <summary>
    /// 通路をまとめた 1 つの通路の形。つなぐ相手は、すべての通路の端（同じ部屋を 2 度つなぐ物は 1 つにする）。
    /// どの 2 つを本線にして、どの順に枝を足すかをすべての組で試し、経由点を多く残せる物、その中で一番短い物を選ぶ。
    /// どう組んでも 1 つにつながらなければ null
    /// </summary>
    public static LinkOutline? Merge(MapProject p, IReadOnlyList<LoadedBuilding> corridors)
    {
        var ends = new List<LinkEnd>();
        foreach (var e in corridors.SelectMany(c => c.Building.Outline.NeedLink().Ends))
            if (!ends.Any(x => Names.Same(x.Building, e.Building) && Names.Same(x.Door ?? "", e.Door ?? "") && x.At == e.At)) ends.Add(e);
        // 位置を決めていない端は、同じ部屋への決めた端があれば要らない
        ends.RemoveAll(e => e.Door == null && e.At == null && ends.Any(x => x != e && Names.Same(x.Building, e.Building)));
        if (ends.Count < 2) return null;
        // 本線の経由点: 前の本線と同じ 2 つの端をつなぐときだけ、残せる
        var routes = corridors.Where(c => c.Building.Outline.Waypoints.Count > 0).Select(c => (c.Building.Outline.LinkedTo, Via: c.Building.Outline.Waypoints.ToList())).ToList();
        var basis = corridors[0].Building.Outline.NeedLink();
        var rooms = p.Buildings.Values.Where(b => b.Building.Outline.IsRoom).ToList();
        var obstacles = PreparedGeometryFactory.Prepare(Shapes.Union(rooms.Select(r => Visible(p, r))).Buffer(-0.01));
        (LinkOutline Outline, int Kept, double Length)? best = null;
        for (int i = 0; i < ends.Count; i++)
            for (int j = i + 1; j < ends.Count; j++)
            {
                var others = ends.Where((_, k) => k != i && k != j).ToList();
                bool Is(OutlineEnd o, LinkEnd e) => Names.Same(o.Building, e.Building);
                var vias = routes.Where(r => Is(r.LinkedTo[0], ends[i]) && Is(r.LinkedTo[1], ends[j])).Select(r => r.Via)
                    .Concat(routes.Where(r => Is(r.LinkedTo[0], ends[j]) && Is(r.LinkedTo[1], ends[i])).Select(r => Enumerable.Reverse(r.Via).ToList()));
                foreach (var via in vias.Select(v => (List<WorldPoint>?)v).Append(null))
                {
                    var tried = basis with { Ends = [ends[i], ends[j], .. others], Via = via };
                    var maker = new Maker(p, corridors[0] with { Building = corridors[0].Building with { Outline = tried } }, rooms, obstacles, anyOrder: true);
                    if (maker.Make(out _) == null) continue;
                    var found = (Outline: tried with { Ends = [ends[i], ends[j], .. maker.BranchOrder.Select(k => others[k])] }, Kept: via?.Count ?? 0, maker.Length);
                    if (best is not { } b || found.Kept > b.Kept || found.Kept == b.Kept && found.Length < b.Length - 1e-6) best = found;
                }
            }
        return best?.Outline;
    }

    /// <summary>部屋の見える範囲（床と、奥の内壁）</summary>
    static G Visible(MapProject p, LoadedBuilding r)
    {
        var vs = r.Building.Outline.NeedVertices().Vertices;
        // 曲線の辺は、建物の高さとみなす
        double Height(Coordinate a, Coordinate c)
        {
            var m = Shapes.F.CreatePoint(new Coordinate((a.X + c.X) / 2 - r.Origin.X, (a.Y + c.Y) / 2 - r.Origin.Y));
            int i = Enumerable.Range(0, vs.Count).FirstOrDefault(k => vs[k].Edge is { WallHeight: not null, Curve: null } && Side(k).Distance(m) < 1e-6, -1);
            return MapLayout.WallOf(p, r.Building, i < 0 ? null : vs[i].Edge).Height;
        }
        LineString Side(int k) => Shapes.F.CreateLineString([new(vs[k].At.X, vs[k].At.Y), new(vs[(k + 1) % vs.Count].At.X, vs[(k + 1) % vs.Count].At.Y)]);
        var f = Shapes.Orient(Shapes.Polygon(Curves.Flatten(r.Building.Outline.NeedVertices(), 0.02).Select(v => (v.X + r.Origin.X, v.Y + r.Origin.Y))).Buffer(0));
        return Shapes.Union(new[] { f }.Concat(Shapes.ExtrudeEdges(f, +1, Height).Select(x => (G)x.Quad)));
    }

    /// <param name="anyOrder">枝を、書いた順ではなく、近い物から足す（足した順は BranchOrder）</param>
    sealed class Maker(MapProject p, LoadedBuilding link, List<LoadedBuilding> rooms, IPreparedGeometry obstacles, bool anyOrder = false)
    {
        public List<int> BranchOrder { get; } = new();
        /// <summary>道の長さの合計</summary>
        public double Length { get; private set; }

        readonly LinkOutline spec = link.Building.Outline.NeedLink();
        readonly (double H, double T) wall = MapLayout.WallOf(p, link.Building);

        public Building? Make(out List<(string Room, Door Door)> openings)
        {
            openings = new();
            var places = spec.Ends.Select(Places).ToList();
            if (places.Count < 2 || places.Any(x => x.Count == 0)) return null;
            if (Main(places[0], places[1]) is not { } main) return null;
            var (first, second, line) = main;
            var ends = new List<End> { first, second };
            var legs = Legs(line, first, second);
            var left = Enumerable.Range(0, places.Count - 2).ToList();
            while (left.Count > 0)
            {
                var found = left.Take(anyOrder ? left.Count : 1).Select(k => (Index: k, Branch: Branch(places[k + 2], legs))).Where(x => x.Branch != null).ToList();
                if (found.Count == 0) return null;
                var (index, branch) = found.MinBy(x => x.Branch!.Value.Cost);
                ends.Add(branch!.Value.End);
                legs.AddRange(branch.Value.Legs);
                BranchOrder.Add(index);
                left.Remove(index);
            }
            Length = legs.Sum(l => Dist(l.X0, l.Y0, l.X1, l.Y1));
            // 同じ辺の開口どうしが重なる
            if (ends.Where((a, i) => ends.Take(i).Any(b => a.Place.Room == b.Place.Room && a.Place.Edge == b.Place.Edge && Math.Abs(a.Along - b.Along) < (a.Place.Width + b.Place.Width) / 2 - 1e-6)).Any()) return null;

            // 角では、もう一方の道の幅の半分だけ延ばして、角を埋める
            var boxes = legs.Select((l, i) =>
            {
                double h = l.Width / 2, a = Extend(l, l.X0, l.Y0), b = Extend(l, l.X1, l.Y1);
                double sx = Math.Sign(l.X1 - l.X0), sy = Math.Sign(l.Y1 - l.Y0);
                double x0 = l.X0 - sx * a, x1 = l.X1 + sx * b, y0 = l.Y0 - sy * a, y1 = l.Y1 + sy * b;
                return l.Vertical ? (G)Shapes.Box(l.X0 - h, Math.Min(y0, y1), l.X0 + h, Math.Max(y0, y1)) : Shapes.Box(Math.Min(x0, x1), l.Y0 - h, Math.Max(x0, x1), l.Y0 + h);
            });
            double Extend(Leg me, double x, double y) => legs.Where(o => o != me && o.Vertical != me.Vertical && (Math.Abs(o.X0 - x) + Math.Abs(o.Y0 - y) < 1e-6 || Math.Abs(o.X1 - x) + Math.Abs(o.Y1 - y) < 1e-6))
                .Select(o => o.Width / 2).DefaultIfEmpty(0).Max();
            // 道が輪になると、囲まれた所が床になってしまう
            if (Shapes.Polys(Shapes.Union(boxes)).ToList() is not [{ NumInteriorRings: 0 } shape]) return null;
            var ring = Corners(shape, ends);

            // 開口
            var doors = new List<Door>();
            for (int k = 0; k < ends.Count; k++)
            {
                var e = ends[k];
                int i = ring.FindIndex(0, v => OnEdge(v, ring[(ring.IndexOf(v) + 1) % ring.Count], e));
                if (i < 0) return null;
                var id = $"{Prefix}{link.Placement.Id}-{k}";
                double along = Dist(ring[i].At.X, ring[i].At.Y, e.X, e.Y);
                doors.Add(e.Place.Door is { Doorless: not true } own ? new Door { Id = id, Edge = ring[i].Id, At = along, Type = own.Type, Override = own.Override?.DeepClone() as JsonObject }
                    : new Door { Id = id, Edge = ring[i].Id, At = along, Doorless = true, Width = e.Place.Width });
                if (e.Place.Door != null) continue;
                var room = e.Place.Room;
                var v0 = room.Building.Outline.NeedVertices().Vertices[e.Place.Edge];
                double at = Math.Abs(e.Along - (e.Vertical ? v0.At.X + room.Origin.X : v0.At.Y + room.Origin.Y));
                openings.Add((room.Placement.Id, new Door { Id = id, Edge = v0.Id, At = at, Doorless = true, Width = e.Place.Width, Reach = e.Place.Spec?.Reach }));
            }
            var minimap = link.Building.Minimap ?? new BuildingMinimap();
            return link.Building with { Outline = new VertexOutline { Vertices = ring }, Doors = doors, Minimap = minimap with { Kind = minimap.Kind ?? "hall" }, Frames = spec.Frames is { } frames ? new(frames, Frames(frames, legs, ends)) : null };
        }

        // ---------------------------------------------------------------- 枠

        /// <summary>
        /// 枠を置く所: 部屋の口と、枝の付け根と、まっすぐな道を等しく分けた所。ほかの道が付く所と、曲がり角のそばには置かない。
        /// 部屋の北の壁の開口では、開口の中まで通路の床が続くので、部屋の床との境に置く
        /// </summary>
        List<FramePlace> Frames(CorridorFrames frames, List<Leg> legs, List<End> ends)
        {
            var made = new List<FramePlace>();
            void Put(Leg l, double at, bool end, double? width = null)
            {
                double h = (width ?? l.Width) / 2;
                made.Add(l.Vertical ? new(new(l.X0 - h, at), new(l.X0 + h, at), end) : new(new(at, l.Y0 - h), new(at, l.Y0 + h), end));
            }
            foreach (var l in legs)
            {
                double Lo(Leg o) => o.Vertical ? Math.Min(o.Y0, o.Y1) : Math.Min(o.X0, o.X1);
                double Hi(Leg o) => o.Vertical ? Math.Max(o.Y0, o.Y1) : Math.Max(o.X0, o.X1);
                double lo = Lo(l), hi = Hi(l), across = l.Vertical ? l.X0 : l.Y0;
                var meets = legs.Where(o => o != l && o.Vertical != l.Vertical).Select(o => (Leg: o, At: o.Vertical ? o.X0 : o.Y0))
                    .Where(o => o.At > lo - 1e-6 && o.At < hi + 1e-6 && across > Lo(o.Leg) - 1e-6 && across < Hi(o.Leg) + 1e-6).ToList();
                // 端: 通路の床の端・枠の間隔を測る所と、部屋の口か、まっすぐ通る道への付け根か（曲がり角・ドアは、どちらでもない）
                (double At, double Frame, bool Mouth, bool Root) Side(double v, int inward)
                {
                    if (ends.FirstOrDefault(e => e.Vertical == l.Vertical && Math.Abs((l.Vertical ? e.Y : e.X) - v) < 1e-6 && Math.Abs((l.Vertical ? e.X : e.Y) - across) < 1e-6) is { } end)
                    {
                        if (end.Place.Door != null || frames.Ends == false) return (v, v, false, false);
                        double at = (end.Place.Side == "north" ? v - wall.H - wall.T : v) + inward * FrameInset;
                        Put(l, at, true, end.Place.Width);
                        return (v, at, true, false);
                    }
                    var here = meets.Where(m => Math.Abs(m.At - v) < 1e-6).ToList();
                    if (here.Count == 0) return (v, v, false, false);
                    double from = v + inward * here.Max(m => m.Leg.Width / 2);
                    return (from, from, false, frames.Branches != false && here.Any(m => across > Lo(m.Leg) + 1e-6 && across < Hi(m.Leg) - 1e-6));
                }
                var (s, t) = (Side(lo, 1), Side(hi, -1));
                if (s.Root && (t.At - s.At > FrameGap || !t.Mouth)) Put(l, s.At + FrameInset, false);
                if (t.Root && (t.At - s.At > FrameGap || !s.Mouth && !s.Root)) Put(l, t.At - FrameInset, false);
                int n = frames.Spacing is > 0 and var d ? Math.Max(1, (int)Math.Round((t.Frame - s.Frame) / d)) : 1;
                for (int i = 1; i < n; i++)
                {
                    double at = s.Frame + (t.Frame - s.Frame) * i / n;
                    if (meets.All(m => Math.Abs(m.At - at) > m.Leg.Width / 2 + 0.15)) Put(l, at, false);
                }
            }
            return made;
        }

        // ---------------------------------------------------------------- 端

        List<Place> Places(LinkEnd end)
        {
            if (rooms.FirstOrDefault(r => Names.Same(r.Placement.Id, end.Building)) is not { } room) return [];
            var vo = room.Building.Outline.NeedVertices();
            if (end.Door != null)
            {
                var door = room.Building.Doors?.FirstOrDefault(d => Names.Same(d.Id, end.Door));
                if (door == null || MapLayout.Anchor(p, room.Building, door) is not { } a) return [];
                int edge = vo.Vertices.FindIndex(v => Names.Same(v.Id, door.Edge));
                bool h = a.Side is "north" or "south";
                double along = h ? a.X + room.Origin.X : a.Y + room.Origin.Y;
                return [new Place(room, a.Side, along, along, h ? vo.Vertices[edge].At.Y + room.Origin.Y : vo.Vertices[edge].At.X + room.Origin.X, door, a.Width, edge)];
            }
            bool ccw = Curves.IsCcw(vo.Vertices.Select(v => v.At).ToList());
            var result = new List<Place>();
            for (int i = 0; i < vo.Vertices.Count; i++)
            {
                var a = vo.Vertices[i].At; var b = vo.Vertices[(i + 1) % vo.Vertices.Count].At;
                bool horizontal = Math.Abs(a.Y - b.Y) < 1e-6, vertical = Math.Abs(a.X - b.X) < 1e-6;
                if (vo.Vertices[i].Edge?.Curve != null || !horizontal && !vertical || (vo.Vertices[i].Edge?.WallKind ?? room.Building.Walls?.Kind ?? p.Map.Style?.Wall?.Kind) == WallKinds.Open) continue;
                double w = end.Width ?? spec.Width ?? (horizontal ? VerticalWidth : HorizontalWidth);
                double lo = horizontal ? Math.Min(a.X, b.X) + room.Origin.X : Math.Min(a.Y, b.Y) + room.Origin.Y, hi = lo + Math.Abs(horizontal ? b.X - a.X : b.Y - a.Y);
                if (hi - lo < w - 1e-6) continue;
                bool plus = horizontal ? (b.X > a.X) != ccw : (b.Y > a.Y) == ccw;   // 左回りなら、右へ進む辺の外は南、上へ進む辺の外は東
                double at = horizontal ? a.Y + room.Origin.Y : a.X + room.Origin.X;
                result.Add(new Place(room, horizontal ? (plus ? "north" : "south") : (plus ? "east" : "west"), lo + w / 2, hi - w / 2, at, null, w, i, end));
            }
            if (end.At is not { } near) return result;
            return result.Select(x =>
            {
                bool h = x.Side is "north" or "south";
                double c = Math.Clamp(h ? near.X : near.Y, x.Lo, x.Hi);
                return (Place: x with { Lo = c, Hi = c }, D: h ? Dist(c, x.Line, near.X, near.Y) : Dist(x.Line, c, near.X, near.Y));
            }).OrderBy(x => x.D).Take(1).Select(x => x.Place).ToList();
        }

        /// <summary>
        /// 開口の中心を along にしたときの、通路の床の端。南北は、2 つの開口の足元をそろえる（壁の高さが違っても、床がつながる）。東西は、壁の厚さの中央を合わせる
        /// </summary>
        End At(Place x, double along)
        {
            var (h, t) = MapLayout.WallOf(p, x.Room.Building, x.Room.Building.Outline.NeedVertices().Vertices[x.Edge].Edge);
            bool vertical = x.Side is "north" or "south";
            double room = h + t, own = wall.H + wall.T;
            double off = x.Side switch { "north" => own, "south" => x.Spec?.Reach is { } reach ? Math.Clamp(reach, t, room) : room, _ => (t + wall.T) / 2 };
            double hidden = x.Side == "north" ? Math.Max(0, room - own) : 0;
            double line = x.Line + (x.Side is "north" or "east" ? off : -off);
            return vertical ? new End(x, along, along, line, hidden) : new End(x, along, line, along, 0);
        }

        // ---------------------------------------------------------------- 本線

        (End A, End B, List<(double X, double Y)> Line)? Main(List<Place> from, List<Place> to)
        {
            var pairs = from.SelectMany(a => to.Select(b => Pair(a, b))).OrderBy(x => x.Score).Take((int)Candidates).ToList();
            return pairs.Select(x => (x.A, x.B, Route: Route(x.A, x.B))).Where(x => x.Route != null)
                .OrderBy(x => x.Route!.Value.Cost).Select(x => ((End, End, List<(double, double)>)?)(x.A, x.B, x.Route!.Value.Line)).FirstOrDefault();
        }

        (End A, End B, double Score) Pair(Place a, Place b)
        {
            bool va = a.Side is "north" or "south", vb = b.Side is "north" or "south";
            double ca, cb, score;
            if (va == vb)
            {
                double lo = Math.Max(a.Lo, b.Lo), hi = Math.Min(a.Hi, b.Hi);
                (ca, cb) = lo <= hi ? ((lo + hi) / 2, (lo + hi) / 2) : a.Hi < b.Lo ? (a.Hi, b.Lo) : (a.Lo, b.Hi);
                score = lo <= hi ? 0 : 3;
            }
            else { ca = Math.Clamp(b.Line, a.Lo, a.Hi); cb = Math.Clamp(a.Line, b.Lo, b.Hi); score = 2; }
            if (spec.Via is { Count: > 0 } via)   // 経由点があれば、端はその点に向ける
            {
                ca = Math.Clamp(va ? via[0].X : via[0].Y, a.Lo, a.Hi);
                cb = Math.Clamp(vb ? via[^1].X : via[^1].Y, b.Lo, b.Hi);
                var (na, nb) = (At(a, ca), At(b, cb));
                double To(End e, WorldPoint v) => Math.Abs(e.X - v.X) + Math.Abs(e.Y - v.Y) + ((v.X - e.X) * e.Out.X + (v.Y - e.Y) * e.Out.Y > 0 ? 0 : 10);
                return (na, nb, To(na, via[0]) + To(nb, via[^1]));
            }
            var (ea, eb) = (At(a, ca), At(b, cb));
            bool Ahead(End e, End o) => (o.X - e.X) * e.Out.X + (o.Y - e.Y) * e.Out.Y > 0;
            return (ea, eb, score + Math.Abs(ea.X - eb.X) + Math.Abs(ea.Y - eb.Y) + (Ahead(ea, eb) ? 0 : 10) + (Ahead(eb, ea) ? 0 : 10));
        }

        /// <summary>道の幅: 同じ向きの端に書いた幅 → 通路の幅 → 端のドアの幅 → 既定</summary>
        double WidthOf(bool vertical, params End[] ends) => ends.Where(e => e.Vertical == vertical).Max(e => e.Place.Spec?.Width) ?? spec.Width ?? ends.Where(e => e.Vertical == vertical).Select(EndWidth).DefaultIfEmpty(vertical ? VerticalWidth : HorizontalWidth).Max();
        static double EndWidth(End e) => e.Place.Width + (e.Place.Door != null ? DoorMargin * 2 : 0);

        /// <summary>道（床の端 → 端の折れ線）と、その長さ（曲がりの分を足した物）</summary>
        (List<(double X, double Y)> Line, double Cost)? Route(End a, End b)
        {
            var via = spec.Via ?? [];
            bool facing = a.Vertical == b.Vertical && a.Out.X == -b.Out.X && a.Out.Y == -b.Out.Y;
            double gap = (b.X - a.X) * a.Out.X + (b.Y - a.Y) * a.Out.Y;
            if (via.Count == 0 && facing && gap > 0 && Math.Abs(a.Vertical ? a.X - b.X : a.Y - b.Y) < 1e-6 && Free(a.X, a.Y + a.Hidden, b.X, b.Y + b.Hidden, WidthOf(a.Vertical, a, b)))
                return ([(a.X, a.Y), (b.X, b.Y)], gap);
            double Lead(End e) => WidthOf(!e.Vertical, a, b) / 2 + wall.T + Clear + e.Hidden;
            double la = Lead(a), lb = Lead(b);
            if (facing && gap > 0 && la + lb > gap) la = lb = gap / 2;
            var stops = new List<(double X, double Y)> { (a.X + a.Out.X * la, a.Y + a.Out.Y * la) };
            stops.AddRange(via.Select(v => (v.X, v.Y)));
            stops.Add((b.X + b.Out.X * lb, b.Y + b.Out.Y * lb));
            var line = new List<(double X, double Y)> { (a.X, a.Y), stops[0] };
            (int X, int Y) dir = a.Out;
            double cost = la + lb;
            for (int i = 0; i + 1 < stops.Count; i++)
            {
                if (Search(stops[i], stops[i + 1], dir, i + 2 == stops.Count ? (-b.Out.X, -b.Out.Y) : null, WidthOf(true, a, b), WidthOf(false, a, b)) is not { } leg) return null;
                line.AddRange(leg.Line.Skip(1));
                (dir, cost) = (leg.Last, cost + leg.Cost);
            }
            line.Add((b.X, b.Y));
            Join(line);
            return (line, cost);
        }

        /// <summary>まっすぐ続く点を除く</summary>
        static void Join(List<(double X, double Y)> line)
        {
            for (int i = line.Count - 2; i > 0; i--)
                if (Math.Abs((line[i].X - line[i - 1].X) * (line[i + 1].Y - line[i].Y) - (line[i].Y - line[i - 1].Y) * (line[i + 1].X - line[i].X)) < 1e-9) line.RemoveAt(i);
        }

        /// <summary>道の床と奥の内壁が、ほかの部屋に重ならないか</summary>
        bool Free(double x0, double y0, double x1, double y1, double width)
        {
            double h = width / 2;
            var box = Math.Abs(x0 - x1) < 1e-9 ? Shapes.Box(x0 - h, Math.Min(y0, y1), x0 + h, Math.Max(y0, y1))
                : Shapes.Box(Math.Min(x0, x1), y0 - h, Math.Max(x0, x1), y0 + h + wall.H);
            return !obstacles.Intersects(box);
        }

        /// <summary>直角の道を探す。部屋の縁から道の幅だけ離れた線と、始点・終点・その間の線の上だけを進む</summary>
        (List<(double X, double Y)> Line, (int X, int Y) Last, double Cost)? Search((double X, double Y) from, (double X, double Y) to, (int X, int Y) start, (int X, int Y)? last, double wv, double wh)
        {
            var xs = new SortedSet<double> { from.X, to.X, (from.X + to.X) / 2 };
            var ys = new SortedSet<double> { from.Y, to.Y, (from.Y + to.Y) / 2 };
            foreach (var r in rooms)
            {
                var e = Visible(p, r).EnvelopeInternal;
                double t = Math.Max(MapLayout.WallOf(p, r.Building).Thickness, r.Building.Outline.NeedVertices().Vertices.Max(v => v.Edge?.WallThickness ?? 0)) + wall.T + Clear;
                xs.Add(e.MinX - t - wv / 2); xs.Add(e.MaxX + t + wv / 2);
                ys.Add(e.MinY - t - wall.H - wh / 2); ys.Add(e.MaxY + t + wh / 2);
            }
            var X = xs.ToArray(); var Y = ys.ToArray();
            int gx = Array.IndexOf(X, to.X), gy = Array.IndexOf(Y, to.Y);
            var dirs = new[] { (X: 1, Y: 0), (X: 0, Y: 1), (X: -1, Y: 0), (X: 0, Y: -1) };
            int Dir((int X, int Y) d) => Array.IndexOf(dirs, d);
            var best = new Dictionary<(int, int, int), double>(); var back = new Dictionary<(int, int, int), (int, int, int)>();
            var queue = new PriorityQueue<(int I, int J, int D), double>();
            var s = (Array.IndexOf(X, from.X), Array.IndexOf(Y, from.Y), Dir(start));
            best[s] = 0; queue.Enqueue(s, 0);
            (int, int, int)? goal = null; double total = 0;
            while (queue.TryDequeue(out var now, out var cost))
            {
                if (cost > best[now] + 1e-9) continue;
                if (now.I == gx && now.J == gy && (last == null || now.D == Dir(last.Value))) { goal = now; total = cost; break; }
                void Go((int, int, int) next, double c)
                {
                    if (best.TryGetValue(next, out var old) && old <= c + 1e-9) return;
                    best[next] = c; back[next] = now; queue.Enqueue(next, c);
                }
                Go((now.I, now.J, (now.D + 1) % 4), cost + BendCost);
                Go((now.I, now.J, (now.D + 3) % 4), cost + BendCost);
                int i = now.I + dirs[now.D].X, j = now.J + dirs[now.D].Y;
                if (i < 0 || j < 0 || i >= X.Length || j >= Y.Length || !Free(X[now.I], Y[now.J], X[i], Y[j], dirs[now.D].Y != 0 ? wv : wh)) continue;
                Go((i, j, now.D), cost + Math.Abs(X[i] - X[now.I]) + Math.Abs(Y[j] - Y[now.J]));
            }
            if (goal == null) return null;
            var line = new List<(double X, double Y)>();
            for (var at = goal.Value; ; at = back[at])
            {
                var q = (X[at.Item1], Y[at.Item2]);
                if (line.Count == 0 || line[^1] != q) line.Add(q);
                if (!back.ContainsKey(at)) break;
            }
            line.Reverse();
            return (line, dirs[goal.Value.Item3], total);
        }

        List<Leg> Legs(List<(double X, double Y)> line, End a, End b)
        {
            var legs = new List<Leg>();
            for (int i = 0; i + 1 < line.Count; i++)
            {
                bool vertical = Math.Abs(line[i].X - line[i + 1].X) < 1e-9;
                legs.Add(new Leg(line[i].X, line[i].Y, line[i + 1].X, line[i + 1].Y, WidthOf(vertical, a, b)));
            }
            return legs;
        }

        // ---------------------------------------------------------------- 枝

        /// <summary>前に作った道への枝: まっすぐ → だめなら、ほかの部屋を避けて曲がる道</summary>
        (End End, List<Leg> Legs, double Cost)? Branch(List<Place> places, List<Leg> legs) => Straight(places, legs) ?? Bent(places, legs);

        (End End, List<Leg> Legs, double Cost)? Bent(List<Place> places, List<Leg> legs)
        {
            var tries = new List<(End End, (double X, double Y) From, (double X, double Y) To, double Near)>();
            foreach (var x in places)
                foreach (var l in legs)
                {
                    bool vertical = x.Side is "north" or "south";
                    var e = At(x, Math.Clamp(vertical ? (l.X0 + l.X1) / 2 : (l.Y0 + l.Y1) / 2, x.Lo, x.Hi));
                    double lead = WidthOf(!vertical, e) / 2 + wall.T + Clear + e.Hidden;
                    var from = (X: e.X + e.Out.X * lead, Y: e.Y + e.Out.Y * lead);
                    // 道の中ほどの、一番近い所へ
                    double Near(double a, double b, double v) { double lo = Math.Min(a, b), hi = Math.Max(a, b), m = Math.Min(WidthOf(!l.Vertical, e) / 2, (hi - lo) / 2); return Math.Clamp(v, lo + m, hi - m); }
                    var to = l.Vertical ? (X: l.X0, Y: Near(l.Y0, l.Y1, from.Y)) : (X: Near(l.X0, l.X1, from.X), Y: l.Y0);
                    tries.Add((e, from, to, Math.Abs(from.X - to.X) + Math.Abs(from.Y - to.Y)));
                }
            (End End, List<Leg> Legs, double Cost)? best = null;
            foreach (var t in tries.OrderBy(t => t.Near).Take((int)Candidates))
            {
                if (Free(t.End.X, t.End.Y + t.End.Hidden, t.From.X, t.From.Y, WidthOf(t.End.Vertical, t.End)) is false) continue;
                if (Search(t.From, t.To, t.End.Out, null, WidthOf(true, t.End), WidthOf(false, t.End)) is not { } found) continue;
                double cost = found.Cost + Dist(t.End.X, t.End.Y, t.From.X, t.From.Y);
                if (best is { } b && b.Cost <= cost) continue;
                List<(double X, double Y)> line = [(t.End.X, t.End.Y), .. found.Line];
                Join(line);
                best = (t.End, Legs(line, t.End, t.End), cost);
            }
            return best;
        }

        (End End, List<Leg> Legs, double Cost)? Straight(List<Place> places, List<Leg> legs)
        {
            (End, Leg, double Gap)? best = null;
            foreach (var x in places)
                foreach (var l in legs)
                {
                    bool vertical = x.Side is "north" or "south";
                    if (l.Vertical == vertical) continue;
                    double a = vertical ? Math.Min(l.X0, l.X1) : Math.Min(l.Y0, l.Y1), b = vertical ? Math.Max(l.X0, l.X1) : Math.Max(l.Y0, l.Y1);
                    double lo = Math.Max(x.Lo, a + x.Width / 2), hi = Math.Min(x.Hi, b - x.Width / 2);
                    if (lo > hi) continue;
                    var e = At(x, (lo + hi) / 2);
                    double gap = vertical ? (l.Y0 - e.Y) * e.Out.Y : (l.X0 - e.X) * e.Out.X, width = e.Place.Spec?.Width ?? spec.Width ?? EndWidth(e);
                    if (gap <= 0 || best is { } o && o.Gap <= gap) continue;
                    var leg = vertical ? new Leg(e.X, e.Y, e.X, l.Y0, width) : new Leg(e.X, e.Y, l.X0, e.Y, width);
                    if (Free(leg.X0, leg.Y0 + e.Hidden, leg.X1, leg.Y1, width)) best = (e, leg, gap);
                }
            return best is { } r ? (r.Item1, [r.Item2], r.Gap) : null;
        }

        // ---------------------------------------------------------------- 輪郭

        static double Dist(double x0, double y0, double x1, double y1) => Math.Sqrt((x0 - x1) * (x0 - x1) + (y0 - y1) * (y0 - y1));
        static bool OnEdge(Vertex v, Vertex w, End e) => v.Edge?.Curve == null && Math.Abs(Dist(v.At.X, v.At.Y, e.X, e.Y) + Dist(e.X, e.Y, w.At.X, w.At.Y) - Dist(v.At.X, v.At.Y, w.At.X, w.At.Y)) < 1e-6;

        /// <summary>輪郭の頂点。曲がり角は、外の角を内の角より大きく切って（丸めて）、道の幅を保つ。端の角はそのまま</summary>
        List<Vertex> Corners(Polygon shape, List<End> ends)
        {
            var pts = Shapes.OrientPolygon(shape).Shell.Coordinates.SkipLast(1).Select(c => (X: Math.Round(c.X, 6), Y: Math.Round(c.Y, 6))).ToList();
            double Cross(int i) { var (a, b, c) = (pts[(i - 1 + pts.Count) % pts.Count], pts[i], pts[(i + 1) % pts.Count]); return (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X); }
            for (int i = pts.Count - 1; i >= 0; i--) if (Math.Abs(Cross(i)) < 1e-9) pts.RemoveAt(i);
            bool ccw = Curves.IsCcw(pts.Select(q => new RoomPoint(q.X, q.Y)).ToList());
            var outp = new List<Vertex>();
            int id = 0;
            Vertex V(double x, double y, Curve? c = null) => new() { Id = $"v-{id++}", At = new RoomPoint(Math.Round(x, 6), Math.Round(y, 6)), Edge = c == null ? null : new EdgeProps { Curve = c } };
            bool AtEnd(int i, int j) => ends.Any(e => OnEdge(new Vertex { At = new(pts[i].X, pts[i].Y) }, new Vertex { At = new(pts[j].X, pts[j].Y) }, e));
            double r = spec.CornerSize ?? 0.5;
            for (int i = 0; i < pts.Count; i++)
            {
                int h = (i - 1 + pts.Count) % pts.Count, j = (i + 1) % pts.Count;
                var (a, b, c) = (pts[h], pts[i], pts[j]);
                if (spec.Corner is not ("bevel" or "round") || AtEnd(h, i) || AtEnd(i, j)) { outp.Add(V(b.X, b.Y)); continue; }
                double l0 = Dist(a.X, a.Y, b.X, b.Y), l1 = Dist(b.X, b.Y, c.X, c.Y), w = spec.Width ?? HorizontalWidth;
                bool outer = Cross(i) > 0 == ccw;
                double cut = Math.Min(outer ? r + (spec.Corner == "bevel" ? w * 0.586 : w) : r, Math.Min(l0, l1) * 0.98);
                var p0 = (X: b.X + (a.X - b.X) / l0 * cut, Y: b.Y + (a.Y - b.Y) / l0 * cut); var p1 = (X: b.X + (c.X - b.X) / l1 * cut, Y: b.Y + (c.Y - b.Y) / l1 * cut);
                Curve? curve = null;
                if (spec.Corner == "round")
                {
                    double ox = p0.X + p1.X - b.X, oy = p0.Y + p1.Y - b.Y, k = Math.Sqrt(0.5);   // 円の中心から、角の向きへ半径だけ
                    curve = new Curve { Arc = new RoomPoint(ox + (b.X - ox) * k, oy + (b.Y - oy) * k) };
                }
                outp.Add(V(p0.X, p0.Y, curve)); outp.Add(V(p1.X, p1.Y));
            }
            return outp;
        }
    }
}
