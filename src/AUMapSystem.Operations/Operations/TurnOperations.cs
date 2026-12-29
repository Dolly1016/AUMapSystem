using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using AUMapSystem.Imaging;
using NetTopologySuite.Geometries;

namespace AUMapSystem.Operations;

/// <summary>部屋の建物を反転する。中心は動かない</summary>
[Operation("building.flip", "op.label.flip")]
public sealed record FlipBuilding : BuildingOperation
{
    /// <summary>horizontal（左右）/ vertical（上下）</summary>
    public required string Axis { get; init; }

    public override string? Apply(MapDraft draft)
    {
        TurnBuilding.InPlace(draft, draft.RoomBuilding(Building), TurnBuilding.Of(Axis, null));
        return null;
    }
}

/// <summary>部屋の建物を、右回りに 90 度単位で回す。中心は動かない</summary>
[Operation("building.rotate", "op.label.rotate")]
public sealed record RotateBuilding : BuildingOperation
{
    /// <summary>90 / 180 / 270</summary>
    public required int Degrees { get; init; }

    public override string? Apply(MapDraft draft)
    {
        TurnBuilding.InPlace(draft, draft.RoomBuilding(Building), TurnBuilding.Of(null, Degrees));
        return null;
    }
}

/// <summary>
/// 建物の向きを変える。頂点の順は変えないので、辺に付く物（壁の設定・柵・影・ドアの位置）はそのまま付いてくる。
/// 座標の左下は変えない（4 回 90 度回すと、もとの座標に戻る）。
/// 画面は斜め上から見た図なので、床の上の物は、位置だけを変えて画像は立てたままにする
/// </summary>
static class TurnBuilding
{
    public static RoomTurn Of(string? flip, int? rotate)
    {
        var turn = flip == null ? RoomTurn.None : RoomTurn.Flip(flip) ?? throw new OperationException("op.error.flipAxis", new { value = flip });
        return rotate == null ? turn : turn.Then(RoomTurn.Clockwise(rotate.Value) ?? throw new OperationException("op.error.rotateDegrees", new { value = rotate }));
    }

    /// <summary>マップの中の建物の向きを変える。ドアの向きが変わって接続できなくなるなら断る</summary>
    public static void InPlace(MapDraft draft, Building b, RoomTurn turn)
    {
        var fits = Connections(draft, b).Where(c => c.Fits).Select(c => c.Connection).ToList();
        var turned = Apply(draft, b, turn, out var place);
        draft.Set(turned);
        Transports.Turn(draft, b.Id, turn, place);
        if (Connections(draft, turned).FirstOrDefault(c => !c.Fits && fits.Contains(c.Connection)) is { Connection: { } lost })
            throw new OperationException("op.error.turnConnected", new { name = b.DisplayName, other = draft.Building(Names.Same(lost.Child, b.Id) ? lost.Parent : lost.Child).DisplayName });
        if (!draft.IsPlaced(b.Id)) return;
        var (c0, c1) = (Center(MapDraft.Outline(b).Vertices), Center(MapDraft.Outline(turned).Vertices));
        draft.SetPlacement(b.Id, p => p.Position is { } at && p.Attach == null ? p with { Position = Texts.Round(new WorldPoint(at.X + c0.X - c1.X, at.Y + c0.Y - c1.Y)) } : p);
    }

    static IEnumerable<(Connection Connection, bool Fits)> Connections(MapDraft draft, Building b)
    {
        var p = draft.Project;
        DoorAnchor? Anchor(string building, string door) => p.Buildings[building].Building is var x && x.Doors?.FirstOrDefault(d => Names.Same(d.Id, door)) is { } d ? MapLayout.Anchor(p, x, d) : null;
        return p.Layout.Connections.Where(c => Names.Same(c.Child, b.Id) || Names.Same(c.Parent, b.Id))
            .Select(c => (c, Anchor(c.Parent, c.ParentDoor) is { } pa && Anchor(c.Child, c.ChildDoor) is { } ca && MapLayout.Place(pa, ca) != null)).ToList();
    }

    static RoomPoint Center(IReadOnlyList<Vertex> vs) => new((vs.Min(v => v.At.X) + vs.Max(v => v.At.X)) / 2, (vs.Min(v => v.At.Y) + vs.Max(v => v.At.Y)) / 2);

    /// <summary>向きを変えた建物。place は、建物の座標を変えた後の座標にする</summary>
    public static Building Apply(MapDraft draft, Building b, RoomTurn turn, out Func<RoomPoint, RoomPoint> place)
    {
        var from = MapDraft.Outline(b).Vertices;
        var corners = from.Select(v => turn.Apply(v.At)).ToList();
        var shift = new RoomPoint(from.Min(v => v.At.X) - corners.Min(c => c.X), from.Min(v => v.At.Y) - corners.Min(c => c.Y));
        RoomPoint To(RoomPoint p) => turn.Apply(p) is var q ? new(q.X + shift.X, q.Y + shift.Y) : default;
        RoomPoint Rounded(RoomPoint p) => Texts.Round(To(p));
        place = To;

        var interior = b.Interior;
        var turned = b with
        {
            Outline = MapDraft.Outline(b) with
            {
                Vertices = from.Select(v => v with
                {
                    At = Rounded(v.At),
                    Edge = v.Edge?.Curve is { } c ? v.Edge with { Curve = c with { Bezier = c.Bezier?.Select(Rounded).ToList(), Arc = c.Arc is { } a ? Rounded(a) : null } } : v.Edge,
                }).ToList(),
            },
            Interior = interior == null ? null : interior with
            {
                Regions = interior.Regions is { } r ? r with { Items = r.Items?.Select(i => i with { Seed = Rounded(i.Seed) }).ToList() } : null,
            },
        };
        turned = turned with { Ceilings = Ceilings.Turned(b, turned), Windows = turned.Windows?.Select(w => Windows.Turned(w, turn)).ToList() };
        if (interior != null) turned = new TurnedInterior(draft, b, turned, turn, To).Place();
        if (turned.Interior?.Partitions is { } parts) turned = turned with { Interior = turned.Interior with { Partitions = parts.Select(p => p with { Windows = p.Windows?.Select(w => Windows.Turned(w, turn)).ToList(), Sight = turn.Mirrors ? p.Sight?.Mirrored() : p.Sight }).ToList() } };
        if (!turn.KeepsNorth) turned = new TurnedDoors(draft, turned).Fit(turn.Swaps);
        turned = Images(draft, b, turned, turn, To);
        return new TurnedObjects(draft, b, turned, turn, To).Place();
    }

    internal static Pillar Pillar(MapDraft draft, Pillar p, RoomTurn turn, Func<RoomPoint, double, RoomPoint> to, double wall)
    {
        double height = p.At == null ? wall : (p.Override?["height"] ?? draft.Project.AssetType("pillars", p.Type)?.Def["height"])?.GetValue<double>() ?? wall;
        p = p with { At = p.At is { } at ? to(at, height) : null, Shape = p.Shape is { Polygon: { } polygon } shape ? shape with { Polygon = polygon.Select(q => to(q, wall)).ToList() } : p.Shape };
        if (!turn.Swaps || p.Type == null || p.Override?["radius"] != null) return p;
        // 壁に付くスクリプトの柱は、いつも壁に沿う向きになるので、そのままでよい
        if (p.OnWall && draft.Project.AssetType("pillars", p.Type) is { } type && ScriptProperties.FileOf(type.Def) != null) return p;
        // 四角の柱は、幅と奥行きを入れ替える
        if ((p.Override?["size"] ?? draft.Project.AssetType("pillars", p.Type)?.Def["shape"]?["rect"]) is not JsonArray { Count: 2 } size || JsonNode.DeepEquals(size[0], size[1])) return p;
        var over = p.Override?.DeepClone().AsObject() ?? new JsonObject();
        over["size"] = new JsonArray(size[1]!.DeepClone(), size[0]!.DeepClone());
        return p with { Override = over };
    }

    // ---------------------------------------------------------------- 画像

    /// <summary>ペイントとカスタムレイヤーの画像を、向きを変えた別のファイルにする（もとのファイルは残す）</summary>
    static Building Images(MapDraft draft, Building before, Building b, RoomTurn turn, Func<RoomPoint, RoomPoint> to)
    {
        double usual = draft.Map.Style?.Ppu ?? 100;
        var (old, now) = (MapDraft.Outline(before).Vertices, MapDraft.Outline(b).Vertices);
        // 壁に塗った所は、左右の反転のほかでは壁の向きが変わって合わなくなるので、床の分だけを写す
        var floor = turn.KeepsNorth ? null : Shapes.Orient(Shapes.Polygon(Curves.Flatten(MapDraft.Outline(before), 0.01).Select(p => (p.X, p.Y))).Buffer(0.03)) as Polygon;
        bool cut = false;

        (string File, RoomPoint Corner)? Turned(string image, RoomPoint corner, double ppu, string dir)
        {
            if (!draft.Files.Exists(image)) return null;
            var bottomLeft = corner;
            try
            {
                var (bytes, w, h) = ImageTurns.File(draft.Files, image, turn, floor == null ? null : (name, pixels) =>
                {
                    bool any = Clip(pixels, floor, bottomLeft, ppu);
                    cut |= any && name.Count(c => c == '=') == 1 && !name.StartsWith('#') || any && name == "";
                });
                var file = draft.NewImageFile(dir, b, LayeredImage.IsLayered(image) ? ".psd" : ".png");
                draft.SetImage(file, new FileBytes(bytes));
                var (p, q) = (to(corner), to(new RoomPoint(corner.X + w / ppu, corner.Y + h / ppu)));
                return (file, new RoomPoint(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y)));
            }
            catch (Exception e) when (MapDraft.Unreadable(e)) { throw new OperationException("op.error.imageFile", new { file = image, message = e.Message }); }
        }

        var masks = b.Masks?.Select(m =>
        {
            int i = old.FindIndex(v => Names.Same(v.Id, m.Anchor.Vertex));
            if (i < 0) return m;
            var corner = new RoomPoint(old[i].At.X + m.Anchor.Offset.X, old[i].At.Y + m.Anchor.Offset.Y);
            if (Turned(m.Image, corner, m.Ppu ?? usual, ProjectFiles.MaskDir) is not var (file, at)) return m;
            return m with { Image = file, Anchor = m.Anchor with { Offset = new Offset(Texts.Round(at.X - now[i].At.X), Texts.Round(at.Y - now[i].At.Y)) } };
        }).ToList();
        if (cut) draft.Note("turn.note.wallPaint");

        var artwork = b.Artwork;
        if (artwork != null && !turn.KeepsNorth)
        {
            artwork = null;
            draft.Note("turn.note.artwork");
        }
        else if (artwork?.BottomLeft(before) is { } corner && Turned(artwork.Image, corner, artwork.Ppu ?? usual, ProjectFiles.ArtworkDir) is var (file, at))
            artwork = artwork with { Image = file, At = Texts.Round(at), Anchor = null };

        // 柵の前面マスク: 左右の反転なら、マスクも反転する。ほかでは柵の形が変わって合わなくなるので、使えなくなる
        var fronts = new Dictionary<string, FrontMask?>(StringComparer.OrdinalIgnoreCase);
        Railing? Masked(Railing? r)
        {
            if (r?.FrontMask?.Image is not { } image) return r;
            if (!fronts.TryGetValue(image, out var front))
                fronts[image] = front = turn.KeepsNorth && Turned(image, r.FrontMask.At ?? default, r.FrontMask.Ppu ?? usual, ProjectFiles.MaskDir) is var (file, at) ? r.FrontMask with { Image = file, At = Texts.Round(at) } : null;
            return r with { FrontMask = front };
        }

        // 柵の差し替えた画像は、柵の形に合わせて描いた物なので、使えなくなる
        bool replaced = false;
        Railing? Generated(Railing? r) { replaced |= r?.Images != null; return Masked(r?.Images == null ? r : r with { Images = null }); }
        var outline = MapDraft.Outline(b);
        b = b with
        {
            Masks = masks, Artwork = artwork,
            Outline = outline with { Vertices = outline.Vertices.Select(v => v.Edge?.Railing is { } r ? v with { Edge = v.Edge with { Railing = Generated(r) } } : v).ToList() },
            Interior = b.Interior?.Partitions is { } ps ? b.Interior with { Partitions = ps.Select(p => p with { Railing = Generated(p.Railing) }).ToList() } : b.Interior,
        };
        if (replaced) draft.Note("turn.note.railingImage");
        if (fronts.ContainsValue(null)) draft.Note("turn.note.frontMask");
        return b;
    }

    /// <summary>floor の外の画素を透明にする（消した画素があったか）</summary>
    static bool Clip(Rgba8Image image, Polygon floor, RoomPoint corner, double ppu)
    {
        var ring = floor.ExteriorRing.Coordinates;
        bool any = false;
        for (int py = 0; py < image.Height; py++)
        {
            double y = corner.Y + (image.Height - py - 0.5) / ppu;
            var cross = Enumerable.Range(0, ring.Length - 1).Where(i => ring[i].Y > y != ring[i + 1].Y > y)
                .Select(i => ring[i].X + (y - ring[i].Y) / (ring[i + 1].Y - ring[i].Y) * (ring[i + 1].X - ring[i].X)).Order().ToList();
            for (int px = 0; px < image.Width; px++)
            {
                double x = corner.X + (px + 0.5) / ppu;
                if (cross.Count(c => c < x) % 2 == 1) continue;
                var pixel = image.Data.AsSpan((py * image.Width + px) * 4, 4);
                any |= pixel[3] != 0;
                pixel.Clear();
            }
        }
        return any;
    }
}

/// <summary>
/// 向きを変えた建物の、領域の境界の壁と柱。壁は、足元から高さの分だけ上まで描くので、足元だけを折り返すと、見える範囲がずれて、
/// 輪郭の角や床のほかの物に重なる。足元から上端までの、見える範囲の中央を移し、床の見える所を変えない。
/// 輪郭の線も足元で書く建物（mode: floor）では、足元をそのまま移す
/// </summary>
sealed class TurnedInterior(MapDraft draft, Building before, Building b, RoomTurn turn, Func<RoomPoint, RoomPoint> to)
{
    const double Near = 1e-3;
    readonly double height = MapLayout.WallOf(draft.Project, before).Height;

    static bool Walled(Partition p) => !(p.Wall.IsSet && p.Wall.Value == null);
    static List<RoomPoint> Line(Partition p) => p.Curve is { Count: > 1 } c ? c.Select(q => new RoomPoint(q.At.X, q.At.Y)).ToList() : p.Points;
    static double Length(RoomPoint a, RoomPoint c) => Math.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y));
    static double Distance(RoomPoint p, (RoomPoint A, RoomPoint C) s) => new LineSegment(s.A.X, s.A.Y, s.C.X, s.C.Y).Distance(new Coordinate(p.X, p.Y));
    static IEnumerable<(RoomPoint A, RoomPoint C)> Segments(IReadOnlyList<RoomPoint> line) => line.Zip(line.Skip(1));

    public Building Place()
    {
        var interior = before.Interior!;
        bool whole = !turn.KeepsNorth && MapDraft.Outline(before).Mode != "floor";
        RoomPoint Middle(RoomPoint p, double h) => to(new RoomPoint(p.X, p.Y + h / 2)) is var r ? new(r.X, r.Y - h / 2) : default;
        if (whole && !Fits(q => Middle(q, height))) whole = false;   // 奥の壁に隠れるほど近い壁があるときは、足元で移す
        RoomPoint Move(RoomPoint p, double h) => whole ? Middle(p, h) : to(p);
        var parts = interior.Partitions?.Select(p => Turned(p, q => Move(q, height))).ToList();
        var pillars = interior.Pillars?.Select(p => TurnBuilding.Pillar(draft, p, turn, (q, h) => Texts.Round(Move(q, h)), height)).ToList();
        var regions = b.Interior!.Regions;
        if (whole && interior.Regions?.Items is { } items && regions != null)
            regions = regions with { Items = items.Select(i => i with { Seed = Texts.Round(to(Seen(i.Seed))) }).ToList() };
        return b with { Interior = b.Interior with { Partitions = parts, Pillars = pillars, Regions = regions } };
    }

    /// <summary>移した後の壁が床に収まり、輪郭に付いていた端が、輪郭に付いたままか</summary>
    bool Fits(Func<RoomPoint, RoomPoint> move)
    {
        var ring = Curves.Flatten(MapDraft.Outline(b), 0.01).Select(p => (p.X, p.Y)).ToList();
        var floor = Shapes.Polygon(ring).Buffer(2 * Near);
        return (before.Interior!.Partitions ?? new()).Where(Walled).All(p =>
        {
            var (old, now) = (Line(p), Line(Turned(p, move)));
            bool On(RoomPoint q) => floor.Boundary.Distance(Shapes.F.CreatePoint(new Coordinate(q.X, q.Y))) < 4 * Near;
            return now.Concat(Segments(now).Select(s => new RoomPoint((s.A.X + s.C.X) / 2, (s.A.Y + s.C.Y) / 2))).All(q => floor.Contains(Shapes.F.CreatePoint(new Coordinate(q.X, q.Y))))
                && (!OnOutline(old[0]) || On(now[0])) && (!OnOutline(old[^1]) || On(now[^1]));
        });
    }

    IEnumerable<(RoomPoint A, RoomPoint C)> Edges()
    {
        var ring = Curves.Flatten(MapDraft.Outline(before), 0.01).Select(p => new RoomPoint(p.X, p.Y)).ToList();
        return ring.Select((p, i) => (p, ring[(i + 1) % ring.Count]));
    }

    bool OnOutline(RoomPoint p) => Edges().Any(e => Distance(p, e) < Near);

    Partition Turned(Partition p, Func<RoomPoint, RoomPoint> move)
    {
        var line = Line(p);
        bool walled = Walled(p);
        var moved = line.Select(q => walled ? move(q) : to(q)).ToList();
        foreach (int k in new[] { 0, line.Count - 1 })
        {
            if (line.Count < 2) break;
            // 輪郭に付く端は輪郭の線の上へ、壁の無い境界が壁に付く端は、移した壁の上へ
            int beside = k == 0 ? 1 : k - 1;
            var onto = Edges().Where(e => Distance(line[k], e) < Near).Select(e => (to(e.A), to(e.C)))
                .Concat(walled ? [] : before.Interior!.Partitions!.Where(o => o != p && Walled(o)).SelectMany(o => Segments(Line(o))).Where(s => Distance(line[k], s) < Near).Select(s => (move(s.A), move(s.C))));
            var from = walled ? move(line[k]) : to(line[k]);
            var next = walled ? move(line[beside]) : to(line[beside]);
            foreach (var target in onto)
                if (Cross(from, next, target) is { } at) { moved[k] = at; break; }
        }
        moved = moved.Select(Texts.Round).ToList();
        var turned = p.Curve is { Count: > 1 } c ? p with { Curve = c.Select((q, k) => q with { At = new WorldPoint(moved[k].X, moved[k].Y) }).ToList(), Points = p.Points.Select((q, k) => k == 0 ? moved[0] : k == p.Points.Count - 1 ? moved[^1] : Texts.Round(to(q))).ToList() } : p with { Points = moved };
        return p.Curve is { Count: > 1 } ? turned : turned with
        {
            Doors = p.Doors?.Select(d => d with { At = Along(line, moved, d.At) }).ToList(),
            Passages = p.Passages?.Select(o => o with { At = Along(line, moved, o.At) }).ToList(),
            Windows = p.Windows?.Select(w => w with { At = w.At is { } at ? Along(line, moved, at) : null, Positions = w.Positions?.Select(x => Along(line, moved, x)).ToList() }).ToList(),
        };
    }

    /// <summary>a と c を通る直線が、線 on と交わる点（on の外なら null）</summary>
    static RoomPoint? Cross(RoomPoint a, RoomPoint c, (RoomPoint A, RoomPoint C) on)
    {
        double dx = c.X - a.X, dy = c.Y - a.Y, ex = on.C.X - on.A.X, ey = on.C.Y - on.A.Y, det = dx * ey - dy * ex;
        if (Math.Abs(det) < 1e-9) return null;
        double t = ((a.X - on.A.X) * dy - (a.Y - on.A.Y) * dx) / -det;
        return t < -1e-6 || t > 1 + 1e-6 ? null : new(on.A.X + ex * t, on.A.Y + ey * t);
    }

    /// <summary>折れ線の始めから at の所の開口が、床の上の同じ所に残る、移した後の折れ線の上の位置</summary>
    double Along(List<RoomPoint> line, List<RoomPoint> moved, double at)
    {
        double start = 0, now = 0;
        for (int k = 0; k + 1 < line.Count; k++)
        {
            double length = Length(line[k], line[k + 1]), next = Length(moved[k], moved[k + 1]);
            if ((at <= start + length || k + 2 == line.Count) && length > 0 && next > 0)
            {
                double f = (at - start) / length;
                var q = to(new RoomPoint(line[k].X + (line[k + 1].X - line[k].X) * f, line[k].Y + (line[k + 1].Y - line[k].Y) * f));
                double along = ((q.X - moved[k].X) * (moved[k + 1].X - moved[k].X) + (q.Y - moved[k].Y) * (moved[k + 1].Y - moved[k].Y)) / next;
                return Texts.Round(now + Math.Clamp(along, 0, next));
            }
            (start, now) = (start + length, now + next);
        }
        return at;
    }

    /// <summary>領域の点。壁に隠れる床にあれば、同じ領域の、見える所へ移す</summary>
    RoomPoint Seen(RoomPoint seed)
    {
        var parts = before.Interior!.Partitions ?? new();
        var walls = Shapes.Union(parts.Where(Walled).SelectMany(p => Segments(Line(p))).Select(s => s.A.X == s.C.X ? Shapes.Empty
            : (NetTopologySuite.Geometries.Geometry)Shapes.Quad(new(s.A.X, s.A.Y), new(s.C.X, s.C.Y), new(s.C.X, s.C.Y + height), new(s.A.X, s.A.Y + height)).Buffer(Near)));
        var point = Shapes.F.CreatePoint(new Coordinate(seed.X, seed.Y));
        if (!walls.Contains(point)) return seed;
        var floor = Shapes.Polygon(Curves.Flatten(MapDraft.Outline(before), 0.01).Select(p => (p.X, p.Y)));
        var lines = Shapes.Union(parts.Select(p => Line(p)).Where(l => l.Count > 1).Select(l => Shapes.F.CreateLineString(l.Select(q => new Coordinate(q.X, q.Y)).ToArray()).Buffer(Near)));
        var cell = Shapes.Polys(floor.Difference(lines)).FirstOrDefault(c => c.Contains(point));
        var seen = cell?.Difference(walls);
        return seen is { IsEmpty: false } && Shapes.Polys(seen).MaxBy(x => x.Area) is { } best && best.InteriorPoint is { } at ? new(at.X, at.Y) : seed;
    }
}

/// <summary>
/// 縦と横を入れ替えた建物の、ドア。縦の壁のドアと横の壁のドアは、種類も幅も違うので、対になる種類に替え、はみ出すなら位置をずらす。
/// 辺がドアの幅より短ければ、隣の壁を動かして辺を延ばす
/// </summary>
sealed class TurnedDoors(MapDraft draft, Building b)
{
    List<Vertex> vs = MapDraft.Outline(b).Vertices.ToList();
    List<Door> doors = (b.Doors ?? new()).ToList();
    List<Partition> parts = (b.Interior?.Partitions ?? new()).ToList();

    /// <summary>edges = false なら、領域の境界のドアと通行口だけ</summary>
    public Building Fit(bool edges)
    {
        if (edges) FitEdges();
        var windows = b.Windows?.Select(Kept).ToList();
        for (int pi = 0; pi < parts.Count; pi++) FitPartition(pi);
        return b with
        {
            Outline = MapDraft.Outline(b) with { Vertices = vs }, Doors = b.Doors == null ? null : doors, Windows = windows,
            Interior = b.Interior?.Partitions == null ? b.Interior : b.Interior with { Partitions = parts },
        };
    }

    /// <summary>辺を延ばしても、窓は動かさない</summary>
    WallWindow Kept(WallWindow w)
    {
        if (w.Full == true) return w;
        var old = MapDraft.Outline(b).Vertices;
        int i = old.FindIndex(v => Names.Same(v.Id, w.Edge ?? ""));
        if (i < 0 || vs[i].Edge?.Curve != null || Length(i) is not (> 0 and var length)) return w;
        double dx = (Start(i + 1).X - Start(i).X) / length, dy = (Start(i + 1).Y - Start(i).Y) / length;
        double Moved(double at) => Texts.Round(at + (old[i].At.X - Start(i).X) * dx + (old[i].At.Y - Start(i).Y) * dy);
        return w with { At = w.At is { } at ? Moved(at) : null, Positions = w.Positions?.Select(Moved).ToList() };
    }

    void FitEdges()
    {
        var before = doors.Select(Spot).ToList();
        for (int k = 0; k < doors.Count; k++)
            if (Straight(EdgeOf(doors[k])) is { } horizontal) doors[k] = Swap(doors[k], horizontal);
        foreach (int i in doors.Select(EdgeOf).Distinct().ToList())
            if (i >= 0 && Straight(i) is { } horizontal) FitEdge(i, horizontal);
        for (int k = 0; k < doors.Count; k++) if (before[k] is { } a && Spot(doors[k]) is { } c) Moved(doors[k].DisplayName, 0, Math.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y)));
    }

    /// <summary>ドアの中心の、辺の上の位置（建物の座標）</summary>
    RoomPoint? Spot(Door d) => EdgeOf(d) is var i and >= 0 && Length(i) is var length and > 0
        ? new(Start(i).X + (Start(i + 1).X - Start(i).X) * d.At / length, Start(i).Y + (Start(i + 1).Y - Start(i).Y) * d.At / length) : null;

    void Moved(string door, double from, double to)
    {
        if (Math.Abs(to - from) > 1e-3) draft.Note("turn.note.doorMoved", new { door, distance = Texts.Round(Math.Abs(to - from)) });
    }

    int EdgeOf(Door d) => vs.FindIndex(v => Names.Same(v.Id, d.Edge));
    RoomPoint Start(int i) => vs[(i + vs.Count) % vs.Count].At;
    double Length(int i) => Math.Sqrt(Math.Pow(Start(i + 1).X - Start(i).X, 2) + Math.Pow(Start(i + 1).Y - Start(i).Y, 2));
    double Width(Door d, bool horizontal) => MapLayout.DoorWidth(draft.Project, d, horizontal);

    /// <summary>辺が横なら true、縦なら false。斜めか曲線なら null</summary>
    bool? Straight(int i)
    {
        if (i < 0 || vs[i].Edge?.Curve != null) return null;
        return Math.Abs(Start(i).Y - Start(i + 1).Y) < 1e-6 ? true : Math.Abs(Start(i).X - Start(i + 1).X) < 1e-6 ? false : null;
    }

    /// <summary>種類の替わったドア（種類が同じなら null）</summary>
    string? Other(string name, string type, bool horizontal, double from)
    {
        if (type == "") return null;
        var next = AssetThemes.DoorFor(draft.Project, b, type, horizontal) ?? throw new OperationException("op.error.noDoorType", new { building = b.DisplayName });
        if (Names.Same(next, type)) return null;
        draft.Note("turn.note.doorType", new { door = name, type = AssetCatalog.Label(draft.Project, next), from, to = MapLayout.DoorWidth(draft.Project, new Door { Type = next }, horizontal) });
        return next;
    }

    Door Swap(Door d, bool horizontal)
    {
        if (d.Doorless == true || Other(d.DisplayName, d.Type, horizontal, Width(d, !horizontal)) is not { } type) return d;
        // 上書きした値（幅・画像の大きさなど）は、前の種類の物
        if (d.Override is { Count: > 0 }) draft.Note("turn.note.doorOverride", new { door = d.DisplayName });
        return d with { Type = type, Override = null };
    }

    void FitEdge(int i, bool horizontal)
    {
        List<(double At, double Width)> Items() => doors.Where(d => EdgeOf(d) == i).Select(d => (d.At, Width(d, horizontal))).ToList();
        double need = Items().Sum(x => x.Width), length = Length(i);
        if (need > length + 1e-6)
        {
            if (!Extend(i, need - length)) throw new OperationException("op.error.turnDoor", new { door = doors.First(d => EdgeOf(d) == i).DisplayName, width = need, length = Texts.Round(length) });
            draft.Note("turn.note.edge", new { door = string.Join(UiText.T("list.separator"), doors.Where(d => EdgeOf(d) == i).Select(d => d.DisplayName)), from = Texts.Round(length), to = Texts.Round(Length(i)) });
        }
        var fitted = new Queue<double>(Spread(Items(), 0, Length(i))!);
        doors = doors.Select(d => EdgeOf(d) == i ? d with { At = fitted.Dequeue() } : d).ToList();
    }

    /// <summary>low〜high に、重ならないように収めた位置（なるべく動かさない。並びは items の順のまま）。収まらなければ null</summary>
    static List<double>? Spread(List<(double At, double Width)> items, double low, double high)
    {
        if (items.Sum(x => x.Width) > high - low + 1e-6) return null;
        var order = Enumerable.Range(0, items.Count).OrderBy(k => items[k].At).ToList();
        var at = items.Select(x => x.At).ToArray();
        double edge = low;
        foreach (int k in order) { at[k] = Math.Max(at[k], edge + items[k].Width / 2); edge = at[k] + items[k].Width / 2; }
        edge = high;
        foreach (int k in order.AsEnumerable().Reverse()) { at[k] = Math.Min(at[k], edge - items[k].Width / 2); edge = at[k] - items[k].Width / 2; }
        return at.Select(Texts.Round).ToList();
    }

    /// <summary>辺 i を extra だけ延ばす: 両端の隣の壁を、向きを変えずに外へ動かす。両側に半分ずつ、だめなら片側だけ</summary>
    bool Extend(int i, double extra)
    {
        double half = Math.Round(extra / 2, 2);
        foreach (var (start, end) in new[] { (half, extra - half), (0, extra), (extra, 0) })
        {
            var (v0, d0, p0) = (vs, doors, parts);
            double length = Length(i), ux = (Start(i + 1).X - Start(i).X) / length, uy = (Start(i + 1).Y - Start(i).Y) / length;
            Slide(i, i - 1, new RoomPoint(-ux * start, -uy * start));
            Slide(i + 1, i + 1, new RoomPoint(ux * end, uy * end));
            if (Sound(v0)) return true;
            (vs, doors, parts) = (v0, d0, p0);
        }
        return false;
    }

    /// <summary>頂点 corner を by だけ動かす。壁 wall（その頂点に続く壁）が、動かす向きと直角なら、壁ごと動かす</summary>
    void Slide(int corner, int wall, RoomPoint by)
    {
        if (by.X == 0 && by.Y == 0) return;
        int n = vs.Count;
        var (a, c) = (Start(wall), Start(wall + 1));
        bool square = vs[(wall + n) % n].Edge?.Curve == null && Math.Abs((c.X - a.X) * by.X + (c.Y - a.Y) * by.Y) < 1e-9;
        var moved = (square ? new[] { wall, wall + 1 } : [corner]).Select(k => (k + n) % n).ToHashSet();
        RoomPoint Move(RoomPoint p) => Texts.Round(new RoomPoint(p.X + by.X, p.Y + by.Y));
        // ドアの位置は辺の始点からの距離なので、始点が動く辺では、その分を引く（ドアは動かない）
        doors = doors.Select(d =>
        {
            int e = EdgeOf(d);
            if (e < 0 || !moved.Contains(e) || moved.Contains((e + 1) % n)) return d;
            double length = Length(e);
            return d with { At = Texts.Round(d.At - ((Start(e + 1).X - Start(e).X) * by.X + (Start(e + 1).Y - Start(e).Y) * by.Y) / length) };
        }).ToList();
        if (square)
        {
            var line = Shapes.F.CreateLineString([new Coordinate(a.X, a.Y), new Coordinate(c.X, c.Y)]);
            parts = parts.Select(p => p with { Points = p.Points.Select(q => line.Distance(Shapes.F.CreatePoint(new Coordinate(q.X, q.Y))) < 1e-6 ? Move(q) : q).ToList() }).ToList();
        }
        vs = vs.Select((v, k) => moved.Contains(k) ? v with { At = Move(v.At) } : v).ToList();
    }

    /// <summary>輪郭が、交わらず、向きも同じで、ほかの辺のドアも収まるか</summary>
    bool Sound(List<Vertex> before)
    {
        bool Ccw(List<Vertex> x) => Curves.IsCcw(x.Select(v => v.At).ToList());
        if (Enumerable.Range(0, vs.Count).Any(i => Length(i) < 1e-6) || Ccw(vs) != Ccw(before)) return false;
        if (!Shapes.Polygon(vs.Select(v => (v.At.X, v.At.Y))).IsValid) return false;
        return doors.Select(EdgeOf).Distinct().All(i => Straight(i) is not { } h || doors.Where(d => EdgeOf(d) == i).Sum(d => Width(d, h)) <= Math.Max(Length(i), 0) + 1e-6
            || vs[i].At == before[i].At && Start(i + 1) == before[(i + 1) % vs.Count].At);
    }

    // ---------------------------------------------------------------- 領域の境界のドア

    void FitPartition(int pi)
    {
        var p = parts[pi];
        var pts = p.Points;
        if (p.Doors is not { Count: > 0 } && p.Passages is not { Count: > 0 } || pts.Count < 2) return;
        double total = 0;
        var segments = pts.Zip(pts.Skip(1), (a, c) =>
        {
            double s0 = total;
            total += Math.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y));
            return (Start: s0, End: total, A: a, C: c);
        }).ToList();
        // 縦の壁の開口は、下の壁の上面が見えるように、壁の高さだけ下へ長く抜く
        double height = MapLayout.WallOf(draft.Project, b).Height;
        (double Low, double High) Range((double Start, double End, RoomPoint A, RoomPoint C) s) => Math.Abs(s.A.X - s.C.X) > 1e-6 ? (s.Start, s.End)
            : s.C.Y > s.A.Y ? (Math.Max(s.Start, height), s.End) : (s.Start, Math.Min(s.End, total - height));

        var list = (p.Doors ?? new()).ToList();
        var passages = (p.Passages ?? new()).ToList();
        foreach (var s in segments)
        {
            bool horizontal = Math.Abs(s.A.Y - s.C.Y) < 1e-6;
            if (!horizontal && Math.Abs(s.A.X - s.C.X) > 1e-6) continue;
            bool On(double at) => at >= s.Start && (at < s.End || s.End == total);
            var mine = Enumerable.Range(0, list.Count).Where(k => On(list[k].At)).ToList();
            var open = Enumerable.Range(0, passages.Count).Where(k => On(passages[k].At)).ToList();
            foreach (int k in mine)
                if (Other(list[k].Name ?? list[k].Id, list[k].Type, horizontal, MapLayout.DoorWidth(draft.Project, new Door { Type = list[k].Type }, !horizontal)) is { } type) list[k] = list[k] with { Type = type };
            var items = mine.Select(k => (list[k].At, MapLayout.DoorWidth(draft.Project, new Door { Type = list[k].Type }, horizontal))).Concat(open.Select(k => (passages[k].At, passages[k].Width))).ToList();
            if (items.Count == 0) continue;
            var (low, high) = Range(s);
            if (Spread(items, low, high) is not { } at)
            {
                if (mine.Count == 0) continue;   // 通行口だけなら、はみ出した分は壁の端で切れる
                throw new OperationException("op.error.turnDoor", new { door = list[mine[0]].Name ?? list[mine[0]].Id, width = Texts.Round(items.Sum(x => x.Item2)), length = Texts.Round(high - low) });
            }
            for (int j = 0; j < mine.Count; j++)
            {
                Moved(list[mine[j]].Name ?? list[mine[j]].Id, list[mine[j]].At, at[j]);
                list[mine[j]] = list[mine[j]] with { At = at[j] };
            }
            for (int j = 0; j < open.Count; j++) passages[open[j]] = passages[open[j]] with { At = at[mine.Count + j] };
        }
        parts[pi] = p with { Doors = p.Doors == null ? null : list, Passages = p.Passages == null ? null : passages };
    }
}

/// <summary>向きを変えた建物の、オブジェクトの位置。床の上の物は画像の中心を移し、奥の壁に掛けた物は、変えた後の奥の壁に掛け直す</summary>
sealed class TurnedObjects(MapDraft draft, Building before, Building b, RoomTurn turn, Func<RoomPoint, RoomPoint> to)
{
    /// <summary>壁に掛けた物の画像が、壁の下の端からはみ出してよい長さ。これより下に届く物は、床に立つ物</summary>
    const double FloorTouch = 0.15;

    sealed record Wall(double X0, double X1, double Y, double Height, List<(double From, double To)> Used);

    static Polygon Floor(Building b) => Shapes.Polygon(Curves.Flatten(MapDraft.Outline(b), 0.01).Select(p => (p.X, p.Y)));
    static bool Inside(Polygon floor, double x, double y) => floor.Contains(Shapes.F.CreatePoint(new Coordinate(x, y)));

    /// <summary>奥の壁（北を向いた、まっすぐで壁のある辺）。Used はドアの所</summary>
    List<Wall> Walls(Building x)
    {
        var vs = MapDraft.Outline(x).Vertices;
        return Enumerable.Range(0, vs.Count).Where(i => EdgeSides.Of(vs, i) == "north" && vs[i].Edge?.Curve == null && vs[i].Edge?.WallKind != WallKinds.Open).Select(i =>
        {
            var (a, c) = (vs[i].At, vs[(i + 1) % vs.Count].At);
            var used = (x.Doors ?? new()).Where(d => Names.Same(d.Edge, vs[i].Id)).Select(d =>
            {
                double at = a.X + Math.Sign(c.X - a.X) * d.At, half = MapLayout.DoorWidth(draft.Project, d, true) / 2;
                return (at - half, at + half);
            }).ToList();
            var (height, thickness) = MapLayout.WallOf(draft.Project, x, vs[i].Edge);
            return new Wall(Math.Min(a.X, c.X), Math.Max(a.X, c.X), a.Y, height + thickness, used);
        }).ToList();
    }

    public Building Place()
    {
        if (b.Objects is not { Count: > 0 } objects) return b;
        var (oldFloor, newFloor) = (Floor(before), Floor(b));
        var (oldWalls, newWalls) = turn.KeepsNorth ? ([], []) : (Walls(before), Walls(b));
        var (old, now) = (oldFloor.EnvelopeInternal, newFloor.EnvelopeInternal);
        List<string> hung = [], left = [];
        var list = objects.Select(o =>
        {
            // 画像の中心と、基準点からのずれ・大きさ
            double[]? r = ObjectInfo.Of(draft.Project, o) is { } info && info.Pack.ImageSize(info.Image) is var (iw, ih) ? info.Rect(iw, ih) : null;
            var center = r == null ? o.At : new RoomPoint((r[0] + r[2]) / 2, (r[1] + r[3]) / 2);
            double w = r == null ? 0 : r[2] - r[0], h = r == null ? 0 : r[3] - r[1];
            bool flip = turn.FlipsX && o.Device != Devices.Vent;
            var wall = turn.KeepsNorth || Inside(oldFloor, center.X, center.Y) ? null
                : oldWalls.FirstOrDefault(x => center.X >= x.X0 && center.X <= x.X1 && center.Y >= x.Y && center.Y <= x.Y + x.Height && (r == null || r[1] > x.Y - FloorTouch));
            // 床に立つ縦長の物は、足元（幅と同じ奥行き）で位置を決める
            if (wall == null && !turn.KeepsNorth && r != null && h > w) (h, center) = (w, new RoomPoint(center.X, r[1] + w / 2));
            var offset = new RoomPoint((center.X - o.At.X) * (flip ? -1 : 1), center.Y - o.At.Y);
            var c = to(center);

            if (wall != null)
            {
                string name = Named.ObjectLabel(draft.Project, o);
                if (Spot(newWalls, c, w) is var (next, x))
                {
                    next.Used.Add((x - w / 2, x + w / 2));
                    c = new RoomPoint(x, next.Y + center.Y - wall.Y);
                    hung.Add(name);
                }
                else left.Add(name);
            }
            else if (r != null && !turn.KeepsNorth && r[0] >= old.MinX - 1e-6 && r[2] <= old.MaxX + 1e-6 && r[1] >= old.MinY - 1e-6 && r[1] + h <= old.MaxY + 1e-6)
                // 縦横の長さの違う物が、部屋からはみ出さないように
                c = new RoomPoint(Clamp(c.X, now.MinX + w / 2, now.MaxX - w / 2), Clamp(c.Y, now.MinY + h / 2, now.MaxY - h / 2));

            var turned = flip ? Flip(o) : o;
            if (turn != RoomTurn.Flip(RoomTurn.Horizontal) && DeviceInfo.Of(draft.Project, o) is { Kind.Id: Devices.Camera } device && device.ViewOffset != default)
                turned = turned with { DeviceSettings = (turned.DeviceSettings ?? new()) with { ViewOffset = Texts.Round(turn.Apply(device.ViewOffset)) } };
            return turned with { At = Texts.Round(new RoomPoint(c.X - offset.X, c.Y - offset.Y)) };
        }).ToList();
        var separator = UiText.T("list.separator");
        if (hung.Count > 0) draft.Note("turn.note.wallObjects", new { names = string.Join(separator, hung) });
        if (left.Count > 0) draft.Note("turn.note.wallObjectsLeft", new { names = string.Join(separator, left) });
        return b with { Objects = list };
    }

    static double Clamp(double v, double low, double high) => low > high ? (low + high) / 2 : Math.Clamp(v, low, high);

    /// <summary>奥の壁の、幅 width の空きのうち、near にいちばん近い所</summary>
    static (Wall Wall, double X)? Spot(List<Wall> walls, RoomPoint near, double width)
    {
        (Wall, double)? best = null;
        double distance = double.MaxValue;
        foreach (var wall in walls)
        {
            double from = wall.X0;
            foreach (var (u0, u1) in wall.Used.Order().Append((wall.X1, wall.X1)))
            {
                if (u0 - from >= width - 1e-6)
                {
                    double x = Clamp(near.X, from + width / 2, u0 - width / 2), d = Math.Pow(x - near.X, 2) + Math.Pow(wall.Y - near.Y, 2);
                    if (d < distance) (best, distance) = ((wall, x), d);
                }
                from = Math.Max(from, u1);
            }
        }
        return best;
    }

    /// <summary>オブジェクトを、基準点を動かさずに左右に反転する（カスタムの形と、カメラが写す位置も）</summary>
    public static PlacedObject Flip(PlacedObject o)
    {
        static RoomPoint X(RoomPoint p) => new(p.X == 0 ? 0 : -p.X, p.Y);
        static ObjectShapeSpec? Shape(ObjectShapeSpec? s) => s?.Points == null ? s : s with { Points = s.Points.Select(X).ToList() };
        return o with
        {
            FlipX = o.FlipX == true ? null : true, Collider = Shape(o.Collider), Shadow = Shape(o.Shadow),
            DeviceSettings = o.DeviceSettings is { ViewOffset: { } view } s ? s with { ViewOffset = X(view) } : o.DeviceSettings,
        };
    }
}
