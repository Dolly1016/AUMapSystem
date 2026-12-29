using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>通路の設定（corridor.set で変える所）</summary>
public sealed record CorridorSettings
{
    /// <inheritdoc cref="Building.Name"/>
    public string? Name { get; init; }
    /// <inheritdoc cref="LinkOutline.Ends"/>
    public List<LinkEnd>? Ends { get; init; }
    /// <inheritdoc cref="LinkOutline.Via"/>
    public List<WorldPoint>? Via { get; init; }
    /// <inheritdoc cref="LinkOutline.Width"/>
    public double? Width { get; init; }
    /// <inheritdoc cref="LinkOutline.Corner"/>
    [Choices("square", "bevel", "round")]
    public string? Corner { get; init; }
    /// <inheritdoc cref="LinkOutline.CornerSize"/>
    public double? CornerSize { get; init; }
    /// <inheritdoc cref="LinkOutline.Frames"/>
    public CorridorFrames? Frames { get; init; }
    /// <inheritdoc cref="Building.Walls"/>
    public Walls? Walls { get; init; }
    /// <inheritdoc cref="RegionItem.Floor"/>
    public FloorSpec? Floor { get; init; }
    /// <inheritdoc cref="RegionItem.Room"/>
    public string? Room { get; init; }
    /// <inheritdoc cref="RegionItem.Sounds"/>
    public AreaSounds? Sounds { get; init; }
    /// <inheritdoc cref="Building.Minimap"/>
    public BuildingMinimap? Minimap { get; init; }
}

/// <summary>つなぐ建物を決めて、通路を足す</summary>
[Operation("corridor.add", "add.corridorLabel")]
public sealed record AddCorridor : Operation
{
    public string? Name { get; init; }
    public required List<LinkEnd> Ends { get; init; }
    public Patch<CorridorSettings>? Set { get; init; }

    public override string Apply(MapDraft draft)
    {
        var b = new Building { Id = draft.NewBuildingId(), Name = Texts.Clean(Name), Outline = new LinkOutline { Ends = SetCorridor.Resolve(draft, Ends, null) } };
        if (Set != null) b = SetCorridor.Change(draft, b, Set, null);
        draft.Create(b);
        draft.Place(b.Id, null);
        return b.Id;
    }

    protected override string LabelName(MapDraft draft) => Texts.Clean(Name) ?? "";
}

[Operation("corridor.set", "op.label.set")]
public sealed record SetCorridor : Operation
{
    public required string Corridor { get; init; }
    public required Patch<CorridorSettings> Set { get; init; }
    public List<string>? Clear { get; init; }
    string name = "";

    public override string? Apply(MapDraft draft)
    {
        var b = Change(draft, draft.Corridor(Corridor), Set, Clear);
        draft.Set(b);
        name = b.DisplayName;
        return null;
    }

    protected override string LabelName(MapDraft draft) => name;   // 表示名が変わると、Corridor では引けない

    /// <summary>通路の端: マップに置いた部屋の建物と、決めてあればドア（ほかの接続・通路で使っていれば、エラー）</summary>
    internal static List<LinkEnd> Resolve(MapDraft draft, List<LinkEnd> ends, string? corridor)
    {
        if (ends.Count < 2) throw new OperationException("op.error.missing", new { path = "ends" });
        return ends.Select(e =>
        {
            var b = draft.PlacedBuilding(draft.RoomBuilding(e.Building).Id);
            if (e.Door == null) return e with { Building = b.Id };
            var d = draft.Door(b, e.Door);
            DoorUse.CheckFree(draft, b, d, exceptCorridor: corridor);
            return e with { Building = b.Id, Door = d.Id };
        }).ToList();
    }

    internal static Building Change(MapDraft draft, Building b, Patch<CorridorSettings> set, List<string>? clear)
    {
        var o = b.Outline.NeedLink();
        var regions = b.Interior?.Regions?.Default;
        var s = set.Apply(new CorridorSettings
        {
            Name = b.Name, Ends = o.Ends, Via = o.Via, Width = o.Width, Corner = o.Corner, CornerSize = o.CornerSize, Frames = o.Frames,
            Walls = b.Walls, Floor = regions?.Floor, Room = regions?.Room.Value, Sounds = regions?.Sounds, Minimap = b.Minimap,
        }, clear);
        var frames = s.Frames;
        if (set.Has("frames") && frames != null)
        {
            if (string.IsNullOrEmpty(frames.Type)) throw new OperationException("op.error.missing", new { path = "set.frames.type" });
            frames = frames with { Type = draft.Asset(FrameStyle.Section, frames.Type), Values = SetEdge.Written(frames.Values) };
        }
        var walls = set.Has("walls") && s.Walls?.Pattern is { } pattern ? s.Walls with { Pattern = draft.Asset("patterns", pattern) } : s.Walls;
        var floor = set.Has("floor") ? Assets.Floor(draft, s.Floor) : s.Floor;
        var room = set.Has("room") && s.Room != null ? draft.Room(s.Room).Id : s.Room;
        var sounds = set.Has("sounds") ? SoundReferences.Resolve(draft, s.Sounds) : s.Sounds;
        var def = floor == null && room == null && sounds == null ? null : new RegionSettings { Room = room == null ? Maybe<string>.Unset : Maybe<string>.Of(room), Floor = floor, Sounds = sounds };
        return b with
        {
            Name = Texts.Clean(s.Name), Walls = walls, Minimap = s.Minimap,
            Outline = o with { Ends = set.Has("ends") || s.Ends == null ? Resolve(draft, s.Ends ?? [], b.Id) : s.Ends, Via = s.Via, Width = s.Width, Corner = s.Corner, CornerSize = s.CornerSize, Frames = frames },
            Interior = def == null && b.Interior == null ? null : (b.Interior ?? new Interior()) with { Regions = def == null ? null : (b.Interior?.Regions ?? new Regions()) with { Default = def } },
        };
    }
}

/// <summary>ドアの使われ方（接続・通路の端）。1 つのドアは、どれか 1 つにだけ使える</summary>
static class DoorUse
{
    /// <summary>使っている物の名前（無ければ null）</summary>
    public static string? Of(MapDraft draft, Building b, Door d, string? exceptChild = null, string? exceptCorridor = null)
    {
        foreach (var (corridor, end) in draft.CorridorEnds())
            if (!Names.Same(corridor.Id, exceptCorridor ?? "") && end.Uses(b.Id, d.Id)) return corridor.DisplayName;
        foreach (var pl in draft.Map.Buildings)
        {
            if (pl.Attach is not { } a || Names.Same(pl.Id, exceptChild ?? "")) continue;
            if (Names.Same(pl.Id, b.Id) && Names.Same(a.Door, d.Id)) return draft.Building(a.To.Building).DisplayName;
            if (Names.Same(a.To.Building, b.Id) && Names.Same(a.To.Door, d.Id)) return draft.Building(pl.Id).DisplayName;
        }
        return null;
    }

    public static void CheckFree(MapDraft draft, Building b, Door d, string? exceptChild = null, string? exceptCorridor = null)
    {
        if (Of(draft, b, d, exceptChild, exceptCorridor) is { } other)
            throw new OperationException("op.error.doorUsed", new { building = b.DisplayName, door = d.DisplayName, other });
    }
}
