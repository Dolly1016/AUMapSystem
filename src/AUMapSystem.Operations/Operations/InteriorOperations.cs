using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;

namespace AUMapSystem.Operations;

/// <summary>領域の境界の設定（partition.set で変える所。ドアは door.*）</summary>
public sealed record PartitionSettings
{
    /// <inheritdoc cref="Partition.Points"/>
    public List<RoomPoint> Points { get; init; } = new();
    /// <inheritdoc cref="Partition.Wall"/>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Maybe<PartitionWall> Wall { get; init; }
    /// <inheritdoc cref="Partition.Passages"/>
    public List<Passage>? Passages { get; init; }
    /// <inheritdoc cref="Partition.Railing"/>
    public Railing? Railing { get; init; }
    /// <inheritdoc cref="Partition.Curve"/>
    public List<CurvePoint>? Curve { get; init; }
    /// <inheritdoc cref="Partition.Sight"/>
    public PartitionSight? Sight { get; init; }
}

[Operation("partition.add", "BuildingCanvas.AddPartitionAtView.1")]
public sealed record AddPartition : BuildingOperation
{
    public required List<RoomPoint> Points { get; init; }
    public Patch<PartitionSettings>? Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var p = new Partition { Points = Points };
        draft.Set(Interiors.Partitions(b, [.. b.Interior?.Partitions ?? [], Partitions.Change(draft, p, Set, null)]));
        return null;
    }
}

[Operation("partition.set", "op.label.setPartition")]
public sealed record SetPartition : BuildingOperation
{
    public required int Partition { get; init; }
    public required Patch<PartitionSettings> Set { get; init; }
    public List<string>? Clear { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var p = Indexed.At(b.Interior?.Partitions, Partition);
        draft.Set(Interiors.Partitions(b, b.Interior!.Partitions!.Select(x => ReferenceEquals(x, p) ? Partitions.Change(draft, p, Set, Clear) : x)));
        return null;
    }
}

[Operation("partition.remove", "BuildingCanvas.DeleteSelected.5")]
public sealed record RemovePartition : BuildingOperation
{
    public required int Partition { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var p = Indexed.At(b.Interior?.Partitions, Partition);
        draft.Set(Interiors.Partitions(b, b.Interior!.Partitions!.Where(x => !ReferenceEquals(x, p))));
        return null;
    }
}

static class Partitions
{
    const int MinPoints = 2;

    public static Partition Change(MapDraft draft, Partition p, Patch<PartitionSettings>? set, List<string>? clear)
    {
        var s = new PartitionSettings { Points = p.Points, Wall = p.Wall, Passages = p.Passages, Railing = p.Railing, Curve = p.Curve, Sight = p.Sight };
        if (set != null) s = set.Apply(s, clear);
        if (s.Points.Count < MinPoints) throw new OperationException(DiagnosticCode.EditTooFewPartitionPoints);
        var wall = s.Wall;
        if (set?.Has("wall") == true && wall.Value?.Pattern is { } pattern) wall = Maybe<PartitionWall>.Of(wall.Value with { Pattern = draft.Asset("patterns", pattern) });
        return p with { Points = s.Points.Select(Texts.Round).ToList(), Wall = wall, Passages = s.Passages, Curve = s.Curve, Sight = s.Sight is { } sight ? sight with { IgnoreImpostors = sight.IgnoreImpostors == true && sight.From != SightSides.Both ? true : null } : null, Railing = set?.Has("railing") == true && s.Railing != null ? s.Railing with { Type = draft.Asset("railings", s.Railing.Type), Values = SetEdge.Written(s.Railing.Values) } : s.Railing };
    }
}

static class Interiors
{
    public static Building Partitions(Building b, IEnumerable<Partition> items) => b with { Interior = (b.Interior ?? new Interior()) with { Partitions = ListEdits.OrNull(items) } };
    public static Building Pillars(Building b, List<Pillar>? items) => b with { Interior = (b.Interior ?? new Interior()) with { Pillars = items } };
    public static Building Regions(Building b, Func<Regions, Regions> f)
    {
        var r = f(b.Interior?.Regions ?? new Regions());
        return b with { Interior = (b.Interior ?? new Interior()) with { Regions = r.Default == null && r.Items == null ? null : r } };
    }

    public static VertexSpan Span(MapDraft draft, Building b, VertexSpan s) => new() { From = draft.Vertex(b, s.From).Id, To = draft.Vertex(b, s.To).Id };
}

// ---------------------------------------------------------------- 領域の設定

/// <summary>領域の設定。id・seed・walls は、建物の既定の設定（region を書かないとき）には書けない</summary>
public sealed record RegionValues
{
    /// <inheritdoc cref="RegionItem.Id"/>
    public string? Id { get; init; }
    /// <inheritdoc cref="RegionItem.Seed"/>
    public RoomPoint? Seed { get; init; }
    /// <inheritdoc cref="RegionItem.Room"/>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Maybe<string> Room { get; init; }
    /// <inheritdoc cref="RegionItem.Floor"/>
    public FloorSpec? Floor { get; init; }
    /// <inheritdoc cref="RegionItem.Walls"/>
    public RegionWalls? Walls { get; init; }
    /// <inheritdoc cref="RegionItem.Depth"/>
    public double? Depth { get; init; }
    /// <inheritdoc cref="RegionItem.NoFloor"/>
    public bool? NoFloor { get; init; }
    /// <inheritdoc cref="RegionItem.Side"/>
    public FloorSide? Side { get; init; }
    /// <inheritdoc cref="RegionItem.Decontamination"/>
    public Decontamination? Decontamination { get; init; }
    /// <inheritdoc cref="RegionItem.Light"/>
    public RegionLight? Light { get; init; }
    /// <inheritdoc cref="RegionItem.Sounds"/>
    public AreaSounds? Sounds { get; init; }
}

[Operation("region.add", "BuildingEditPanel.ShowRegionAt.6")]
public sealed record AddRegion : BuildingOperation
{
    public required RoomPoint Seed { get; init; }
    public Patch<RegionValues>? Set { get; init; }

    public override string Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var used = (b.Interior?.Regions?.Items ?? new()).Select(r => Names.Normalize(r.Id)).ToHashSet();
        var id = Enumerable.Range(1, int.MaxValue).Select(n => $"region{n}").First(x => !used.Contains(x));
        var item = new RegionItem { Id = id, Seed = Texts.Round(Seed) };
        if (Set != null) item = SetRegion.Change(draft, item, Set, null);
        if (used.Contains(Names.Normalize(item.Id))) throw new OperationException("op.error.regionId", new { id = item.Id });
        draft.Set(Interiors.Regions(b, r => r with { Items = [.. r.Items ?? [], item] }));
        return item.Id;
    }
}

[Operation("region.set", "op.label.setRegion")]
public sealed record SetRegion : BuildingOperation
{
    public string? Region { get; init; }
    public required Patch<RegionValues> Set { get; init; }
    public List<string>? Clear { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        if (Region != null)
        {
            var item = draft.Region(b, Region);
            var changed = Change(draft, item, Set, Clear);
            if (!Names.Same(changed.Id, item.Id) && b.Interior!.Regions!.Items!.Any(x => Names.Same(x.Id, changed.Id))) throw new OperationException("op.error.regionId", new { id = changed.Id });
            b = Interiors.Regions(b, r => r with { Items = r.Items!.Select(x => x == item ? changed : x).ToList() });
            draft.Set(changed.Id == item.Id ? b : RenameInMasks(b, item.Id, changed.Id));
            return null;
        }
        if (Set.Has("id") || Set.Has("seed") || Set.Has("walls") || Set.Has("depth")) throw new OperationException("op.error.regionDefaultKeys");
        var d = b.Interior?.Regions?.Default ?? new RegionSettings();
        var s = Resolve(draft, Set, Set.Apply(new RegionValues { Room = d.Room, Floor = d.Floor, NoFloor = d.NoFloor, Side = d.Side, Decontamination = d.Decontamination, Light = d.Light, Sounds = d.Sounds }, Clear));
        var (none, side) = Lowered(s);
        draft.Set(Interiors.Regions(b, r => r with { Default = !s.Room.IsSet && s.Floor == null && none == null && side == null && s.Decontamination == null && s.Light == null && s.Sounds == null ? null : new RegionSettings { Room = s.Room, Floor = s.Floor, NoFloor = none, Side = side, Decontamination = s.Decontamination, Light = s.Light, Sounds = s.Sounds } }));
        return null;
    }

    internal static RegionItem Change(MapDraft draft, RegionItem item, Patch<RegionValues> set, List<string>? clear)
    {
        var s = Resolve(draft, set, set.Apply(new RegionValues { Id = item.Id, Seed = item.Seed, Room = item.Room, Floor = item.Floor, Walls = item.Walls, Depth = item.Depth, NoFloor = item.NoFloor, Side = item.Side, Decontamination = item.Decontamination, Light = item.Light, Sounds = item.Sounds }, clear));
        var (none, side) = Lowered(s);
        return item with { Id = Texts.Clean(s.Id) ?? item.Id, Seed = Texts.Round(s.Seed ?? item.Seed), Room = s.Room, Floor = s.Floor, Walls = s.Walls, Depth = none == true || s.Depth == 0 ? null : s.Depth, NoFloor = none, Side = side, Decontamination = s.Decontamination, Light = s.Light, Sounds = s.Sounds };
    }

    /// <summary>既定と同じ値は書かない</summary>
    static (bool? NoFloor, FloorSide? Side) Lowered(RegionValues s) => (s.NoFloor == true ? true : null, s.Side is { Height: null, Color: null } ? null : s.Side);

    static Building RenameInMasks(Building b, string from, string to)
    {
        List<string>? List(List<string>? ids) => ids?.Select(x => Names.Same(x, from) ? to : x).ToList();
        JsonObject? Layers(JsonObject? layers)
        {
            var copy = layers?.DeepClone().AsObject();
            foreach (var layer in copy?.Select(kv => kv.Value).OfType<JsonObject>() ?? [])
                if (layer["regions"] is JsonArray ids)
                    layer["regions"] = new JsonArray(ids.Select(x => (JsonNode?)(Names.Same((string?)x ?? "", from) ? to : (string?)x)).ToArray());
            return copy;
        }
        return b with { Masks = b.Masks?.Select(m => m with { Regions = List(m.Regions), Layers = Layers(m.Layers) }).ToList() };
    }

    static RegionValues Resolve(MapDraft draft, Patch<RegionValues> set, RegionValues s) => s with
    {
        Room = set.Has("room") && s.Room.Value is { } r ? Maybe<string>.Of(draft.Room(r).Id) : s.Room,
        Floor = set.Has("floor") ? Assets.Floor(draft, s.Floor) : s.Floor,
        Walls = set.Has("walls") && s.Walls is { } w ? new RegionWalls
        {
            Pattern = w.Pattern == null ? null : draft.Asset("patterns", w.Pattern), Exterior = w.Exterior == null ? null : draft.Asset("patterns", w.Exterior),
        } : s.Walls,
        Sounds = set.Has("sounds") ? SoundReferences.Resolve(draft, s.Sounds) : s.Sounds,
    };
}

[Operation("region.remove", "BuildingEditPanel.ShowRegionItem.23")]
public sealed record RemoveRegion : BuildingOperation
{
    public required string Region { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var item = draft.Region(b, Region);
        draft.Set(Interiors.Regions(b, r => r with { Items = ListEdits.OrNull(r.Items!.Where(x => x != item)) }));
        return null;
    }
}

// ---------------------------------------------------------------- 柱・壁の影

[Operation("pillar.add", "op.label.addPillar")]
public sealed record AddPillar : BuildingOperation
{
    public required Patch<Pillar> Set { get; init; }
    public override string? Apply(MapDraft draft) { Pillars.Edit(draft, Building, null, Set); return null; }
}

[Operation("pillar.set", "op.label.setPillar")]
public sealed record SetPillar : BuildingOperation
{
    public required int Index { get; init; }
    public required Patch<Pillar> Set { get; init; }
    public override string? Apply(MapDraft draft) { Pillars.Edit(draft, Building, Index, Set); return null; }
}

[Operation("pillar.remove", "BuildingEditPanel.ShowPillar.17")]
public sealed record RemovePillar : BuildingOperation
{
    public required int Index { get; init; }
    public override string? Apply(MapDraft draft) { Pillars.Edit(draft, Building, Index, null); return null; }
}

[Operation("pillar.place", "op.label.placePillar")]
public sealed record PlacePillar : BuildingOperation
{
    public required int Index { get; init; }
    public override string? Apply(MapDraft draft) { Pillars.Place(draft, Building, Index); return null; }
}

[Operation("pillar.opposite", "op.label.oppositePillar")]
public sealed record OppositePillar : BuildingOperation
{
    public required int Index { get; init; }
    public override string? Apply(MapDraft draft) { Pillars.Opposite(draft, Building, Index); return null; }
}

static class Pillars
{
    public static void Edit(MapDraft draft, string building, int? index, Patch<Pillar>? set)
    {
        var b = draft.RoomBuilding(building);
        draft.Set(Interiors.Pillars(b, Indexed.Edit(b.Interior?.Pillars, index, set, () => new Pillar(), p => p with
        {
            Type = p.Type != null && set!.Has("type") ? draft.Asset("pillars", p.Type) : p.Type,
            Along = p.Along == null ? null : Interiors.Span(draft, b, p.Along),
            Edge = p.Edge == null ? null : draft.Edge(b, p.Edge).Id,
            Positions = p.Positions?.Select(Texts.Round).Order().ToList(),
            Values = SetEdge.Written(p.Values),
        })));
    }

    /// <summary>壁に付く柱と、その位置</summary>
    static (Building Building, Pillar Pillar, List<PillarSpot> Spots) OnWall(MapDraft draft, string building, int index)
    {
        var b = draft.RoomBuilding(building);
        var p = Indexed.At(b.Interior?.Pillars, index);
        if (!p.OnWall) throw new OperationException("op.error.pillarNotOnWall", new { index });
        return (b, p, PillarSpots.Of(draft.Project, b, p));
    }

    /// <summary>位置を決めた柱。辺ごとに 1 つ</summary>
    static IEnumerable<Pillar> Placed(Building b, Pillar p, IEnumerable<PillarSpot> spots) => spots.GroupBy(s => s.Edge).Select(g => p with
    {
        Along = null, Count = null, Span = null, Edge = MapDraft.Outline(b).Vertices[g.Key].Id, Positions = g.Select(s => Texts.Round(s.At)).Order().ToList(),
    });

    /// <summary>自動で並べた柱を、今の位置のまま、位置を決めた柱にする</summary>
    public static void Place(MapDraft draft, string building, int index)
    {
        var (b, p, spots) = OnWall(draft, building, index);
        if (p.Edge != null) throw new OperationException("op.error.pillarPlaced", new { index });
        draft.Set(Interiors.Pillars(b, ListEdits.OrNull(b.Interior!.Pillars!.SelectMany((x, i) => i == index ? Placed(b, p, spots) : [x]))));
    }

    /// <summary>向かいの壁の同じ所に、同じ柱を足す</summary>
    public static void Opposite(MapDraft draft, string building, int index)
    {
        var (b, p, spots) = OnWall(draft, building, index);
        var found = spots.Select(s => PillarSpots.Opposite(draft.Project, b, s, p.Outside)).OfType<PillarSpot>().ToList();
        if (found.Count == 0) throw new OperationException("op.error.pillarNoOpposite", new { index });
        draft.Set(Interiors.Pillars(b, [.. b.Interior!.Pillars!, .. Placed(b, p, found)]));
    }

    /// <summary>辺を頂点 v で 2 つに分けたとき、その先の柱を、新しい辺に移す</summary>
    public static Building Divide(Building b, Vertex from, Vertex v)
    {
        if (b.Interior?.Pillars is not { } list) return b;
        double length = Math.Sqrt(Math.Pow(v.At.X - from.At.X, 2) + Math.Pow(v.At.Y - from.At.Y, 2));
        return Interiors.Pillars(b, list.SelectMany<Pillar, Pillar>(p =>
        {
            if (p.Edge == null || !Names.Same(p.Edge, from.Id) || p.Positions?.Where(x => x > length).ToList() is not { Count: > 0 } past) return [p];
            var moved = p with { Edge = v.Id, Positions = past.Select(x => Texts.Round(x - length)).ToList() };
            return p.Positions.Except(past).ToList() is { Count: > 0 } kept ? [p with { Positions = kept }, moved] : [moved];
        }).ToList());
    }
}

[Operation("wallShading.add", "BuildingEditPanel.ShowEdges.9")]
public sealed record AddWallShading : BuildingOperation
{
    public required Patch<WallShadingLayer> Set { get; init; }
    public override string? Apply(MapDraft draft) { WallShadings.Edit(draft, Building, null, Set); return null; }
}

[Operation("wallShading.set", "op.label.setWallShading")]
public sealed record SetWallShading : BuildingOperation
{
    public required int Index { get; init; }
    public required Patch<WallShadingLayer> Set { get; init; }
    public override string? Apply(MapDraft draft) { WallShadings.Edit(draft, Building, Index, Set); return null; }
}

[Operation("wallShading.remove", "BuildingEditPanel.ShowShading.15")]
public sealed record RemoveWallShading : BuildingOperation
{
    public required int Index { get; init; }
    public override string? Apply(MapDraft draft) { WallShadings.Edit(draft, Building, Index, null); return null; }
}

/// <summary>壁の影（walls.shading）</summary>
static class WallShadings
{
    public static void Edit(MapDraft draft, string building, int? index, Patch<WallShadingLayer>? set)
    {
        var b = draft.RoomBuilding(building);
        // 形を書かなければ、全体に一様
        var list = Indexed.Edit(b.Walls?.Shading, index, set, () => new WallShadingLayer { Profile = new ShadingProfile { Points = [[0, 1], [1, 1]] } },
            l => l with { Along = Interiors.Span(draft, b, l.Along) });
        draft.Set(b with { Walls = (b.Walls ?? new Walls()) with { Shading = list } });
    }
}
