using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>ドアの設定。edge と override は、輪郭の辺のドアだけ</summary>
public sealed record DoorSettings
{
    /// <inheritdoc cref="Door.Name"/>
    public string? Name { get; init; }
    /// <inheritdoc cref="Door.Edge"/>
    public string? Edge { get; init; }
    /// <inheritdoc cref="Door.At"/>
    public double? At { get; init; }
    /// <inheritdoc cref="Door.Type"/>
    public string? Type { get; init; }
    /// <inheritdoc cref="Door.Doorless"/>
    public bool? Doorless { get; init; }
    /// <inheritdoc cref="Door.Width"/>
    public double? Width { get; init; }
    /// <inheritdoc cref="Door.Threshold"/>
    public string? Threshold { get; init; }
    /// <inheritdoc cref="Door.Functional"/>
    public bool? Functional { get; init; }
    /// <inheritdoc cref="Door.Mechanism"/>
    [Choices("sensor", "maze", "mazeExit")]
    public string? Mechanism { get; init; }
    /// <inheritdoc cref="Door.Distance"/>
    public double? Distance { get; init; }
    /// <inheritdoc cref="Door.Opening"/>
    [Choices("auto", "minigame")]
    public string? Opening { get; init; }
    /// <inheritdoc cref="Door.CloseSeconds"/>
    public double? CloseSeconds { get; init; }
    /// <inheritdoc cref="Door.Room"/>
    public string? Room { get; init; }
    /// <inheritdoc cref="Door.Override"/>
    public JsonObject? Override { get; init; }
}

[Operation("door.add", "door.add")]
public sealed record AddDoor : BuildingOperation
{
    public string? Edge { get; init; }
    public int? Partition { get; init; }
    public double? At { get; init; }
    public string? Type { get; init; }
    public string? Name { get; init; }
    public Patch<DoorSettings>? Set { get; init; }

    public override string Apply(MapDraft draft)
    {
        if (Edge == null == (Partition == null)) throw new OperationException("op.error.oneOf", new { a = "edge", b = "partition" });
        var b = draft.RoomBuilding(Building);
        var place = Edge != null ? DoorPlace.OnEdge(b, draft.Edge(b, Edge).Id) : DoorPlace.OnPartition(b, Partition!.Value);
        // 通行口（doorless）は、ドアの種類を持たない
        bool doorless = Set?.Apply(new DoorSettings()).Doorless == true;
        if (doorless && Partition != null) throw new OperationException("op.error.partitionDoorKeys");
        var type = doorless ? "" : Type != null ? draft.Asset("doors", Type)
            : AssetThemes.DoorOf(draft.Project, b, place.Horizontal) ?? throw new OperationException("op.error.noDoorType", new { building = b.DisplayName });
        var id = Uids.New(Uids.Door, Doors.Ids(b));
        var at = At ?? place.Length / 2;
        draft.Set(Edge != null
            ? b with { Doors = [.. b.Doors ?? [], new Door { Id = id, Name = Texts.Clean(Name), Edge = draft.Edge(b, Edge).Id, At = Texts.Round(at), Type = type, Doorless = doorless ? true : null }] }
            : Doors.EditPartition(b, Partition!.Value, list => [.. list, new PartitionDoor { Id = id, Name = Texts.Clean(Name), At = Texts.Round(at), Type = type }]));
        Doors.Change(draft, draft.Building(b.Id), id, Set ?? new Patch<DoorSettings>(new JsonObject()));
        return id;
    }
}

[Operation("door.set", "op.label.setDoor")]
public sealed record SetDoor : BuildingOperation
{
    public required string Door { get; init; }
    public required Patch<DoorSettings> Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        Doors.Change(draft, b, Doors.Find(draft, b, Door), Set);
        return null;
    }
}

[Operation("door.remove", "door.remove")]
public sealed record RemoveDoor : BuildingOperation
{
    public required string Door { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var id = Doors.Find(draft, b, Door);
        if (Doors.PartitionOf(b, id) is { } pi) { draft.Set(Doors.EditPartition(b, pi, list => list.Where(d => !Names.Same(d.Id, id)))); return null; }
        var door = draft.Door(b, id);
        DoorUse.CheckFree(draft, b, door);
        if (MapDraft.Outline(b).WallOverrides?.Any(w => w.Range.Any(r => r.Door != null && Names.Same(r.Door, id))) == true)
            throw new OperationException("op.error.doorInOverride", new { door = door.DisplayName });
        draft.Set(b with { Doors = ListEdits.OrNull(b.Doors!.Where(d => d != door)) });
        return null;
    }
}

/// <summary>ドアを置く所の長さと向き</summary>
sealed record DoorPlace(double Length, bool Horizontal)
{
    public static DoorPlace OnEdge(Building b, string vertex)
    {
        var vs = MapDraft.Outline(b).Vertices;
        int i = vs.FindIndex(v => Names.Same(v.Id, vertex));
        if (vs[i].Edge?.Curve != null) throw new OperationException("op.error.doorOnCurve", new { edge = Named.VertexLabel(b, vertex) });
        return Of([vs[i].At, vs[(i + 1) % vs.Count].At]);
    }

    public static DoorPlace OnPartition(Building b, int index) => Of(Indexed.At(b.Interior?.Partitions, index).Points);

    static DoorPlace Of(IReadOnlyList<RoomPoint> points)
    {
        double length = points.Zip(points.Skip(1), (a, c) => Math.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y))).Sum();
        var (first, last) = (points[0], points[^1]);
        return new DoorPlace(length, Math.Abs(last.X - first.X) >= Math.Abs(last.Y - first.Y));
    }

    /// <summary>ドアが、置く所からはみ出さないか</summary>
    public void Check(double at, double width)
    {
        if (at < width / 2 - 1e-6 || at > Length - width / 2 + 1e-6)
            throw new OperationException("op.error.doorRange", new { at = Texts.Round(at), width, min = Texts.Round(width / 2), max = Texts.Round(Length - width / 2) });
    }
}

/// <summary>輪郭の辺のドア（doors）と、領域の境界のドア（interior.partitions[].doors）を、同じように扱う</summary>
static class Doors
{
    static IEnumerable<PartitionDoor> OnPartitions(Building b) => (b.Interior?.Partitions ?? new()).SelectMany(p => p.Doors ?? new());

    public static IEnumerable<string> Ids(Building b) => (b.Doors ?? new()).Select(d => d.Id).Concat(OnPartitions(b).Select(d => d.Id));

    public static string Find(MapDraft draft, Building b, string selector)
    {
        var inner = OnPartitions(b).Where(d => Names.Same(d.Id, selector) || d.Name != null && Names.Same(d.Name, selector)).ToList();
        return inner.Count == 1 && !(b.Doors ?? new()).Any(d => Names.Same(d.Id, selector) || d.Name != null && Names.Same(d.Name, selector)) ? inner[0].Id : draft.Door(b, selector).Id;
    }

    public static int? PartitionOf(Building b, string id)
    {
        int i = (b.Interior?.Partitions ?? new()).FindIndex(p => p.Doors?.Any(d => Names.Same(d.Id, id)) == true);
        return i < 0 ? null : i;
    }

    public static Building EditPartition(Building b, int index, Func<List<PartitionDoor>, IEnumerable<PartitionDoor>> edit)
    {
        var ps = b.Interior!.Partitions!.ToList();
        ps[index] = ps[index] with { Doors = ListEdits.OrNull(edit(ps[index].Doors ?? new())) };
        return b with { Interior = b.Interior with { Partitions = ps } };
    }

    static readonly string[] OnlyDoor = ["type", "functional", "mechanism", "distance", "opening", "closeSeconds", "room", "override"], OnlyDoorless = ["width", "threshold"];

    public static void Change(MapDraft draft, Building b, string id, Patch<DoorSettings> set)
    {
        string? Room(string? r) => set.Has("room") && r != null ? draft.Room(r).Id : r;
        string Type(string? t) => t == null ? throw new OperationException("op.error.missing", new { path = "door.set.type" }) : set.Has("type") ? draft.Asset("doors", t) : t;
        if (PartitionOf(b, id) is { } pi)
        {
            if (set.Has("edge") || set.Has("override") || set.Has("doorless") || OnlyDoorless.Any(set.Has)) throw new OperationException("op.error.partitionDoorKeys");
            draft.Set(EditPartition(b, pi, list => list.Select(d =>
            {
                if (!Names.Same(d.Id, id)) return d;
                var s = set.Apply(new DoorSettings { Name = d.Name, At = d.At, Type = d.Type, Functional = d.Functional, Mechanism = d.Mechanism, Distance = d.Distance, Opening = d.Opening, CloseSeconds = d.CloseSeconds, Room = d.Room });
                var place = DoorPlace.OnPartition(b, pi);
                var n = d with { Name = Texts.Clean(s.Name), At = Texts.Round(s.At ?? place.Length / 2), Type = Type(s.Type), Functional = s.Functional, Mechanism = s.Mechanism, Distance = s.Mechanism == DoorMechanisms.Sensor ? s.Distance : null, Opening = s.Opening, CloseSeconds = s.CloseSeconds, Room = Room(s.Room) };
                place.Check(n.At, MapLayout.DoorWidth(draft.Project, new Door { Type = n.Type }, place.Horizontal));
                return n;
            })));
            return;
        }
        draft.Set(b with
        {
            Doors = b.Doors!.Select(d =>
            {
                if (!Names.Same(d.Id, id)) return d;
                var s = set.Apply(new DoorSettings
                {
                    Name = d.Name, Edge = d.Edge, At = d.At, Type = d.Type, Functional = d.Functional, Mechanism = d.Mechanism, Distance = d.Distance, Opening = d.Opening, CloseSeconds = d.CloseSeconds, Room = d.Room, Override = d.Override?.DeepClone().AsObject(),
                    Doorless = d.Doorless, Width = d.Width, Threshold = d.Threshold,
                });
                bool doorless = s.Doorless == true;
                if ((doorless ? OnlyDoor : OnlyDoorless).Where(set.Has).FirstOrDefault() is { } wrong) throw new OperationException(doorless ? "op.error.doorlessKey" : "op.error.doorKey", new { key = wrong });
                if (s.Width is <= 0) throw new OperationException("op.error.doorWidth");
                var edge = set.Has("edge") && s.Edge != null ? draft.Edge(b, s.Edge).Id : d.Edge;
                var place = DoorPlace.OnEdge(b, edge);
                // 通行口とドアを切り替えたら、もう一方だけの設定は外す
                var n = doorless ? new Door
                {
                    Id = d.Id, Name = Texts.Clean(s.Name), Edge = edge, At = Texts.Round(s.At ?? place.Length / 2), Doorless = true, Width = s.Width, Threshold = set.Has("threshold") && s.Threshold != null ? draft.Asset("patterns", s.Threshold) : s.Threshold,
                } : d with
                {
                    Doorless = null, Width = null, Threshold = null,
                    Name = Texts.Clean(s.Name), Edge = edge, At = Texts.Round(s.At ?? place.Length / 2), Type = s.Type is null or "" ? AssetThemes.DoorOf(draft.Project, b, place.Horizontal) ?? throw new OperationException("op.error.noDoorType", new { building = b.DisplayName }) : Type(s.Type), Functional = s.Functional, Mechanism = s.Mechanism, Distance = s.Mechanism == DoorMechanisms.Sensor ? s.Distance : null, Opening = s.Opening,
                    CloseSeconds = s.CloseSeconds, Room = Room(s.Room), Override = s.Override,
                };
                if (n.At != d.At || edge != d.Edge || n.Type != d.Type || n.Width != d.Width || set.Has("override") || set.Has("at")) place.Check(n.At, MapLayout.DoorWidth(draft.Project, n, place.Horizontal));
                return n;
            }).ToList(),
        });
    }
}
