using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>建物の設定（building.set で変える所）</summary>
public sealed record BuildingSettings
{
    /// <inheritdoc cref="Building.Name"/>
    public string? Name { get; init; }
    /// <inheritdoc cref="Building.Theme"/>
    public string? Theme { get; init; }
    /// <inheritdoc cref="Building.Walls"/>
    public Walls? Walls { get; init; }
    /// <inheritdoc cref="VertexOutline.ModeValue"/>
    [Choices("visible", "floor")]
    public string? Mode { get; init; }
    /// <inheritdoc cref="VertexOutline.DoorSideLines"/>
    public bool? DoorSideLines { get; init; }
    /// <inheritdoc cref="VertexOutline.WallTopOverlay"/>
    public WallTopOverlay? WallTopOverlay { get; init; }
    /// <inheritdoc cref="Building.Artwork"/>
    public Artwork? Artwork { get; init; }
    /// <inheritdoc cref="Building.Minimap"/>
    public BuildingMinimap? Minimap { get; init; }
    /// <inheritdoc cref="Building.Masks"/>
    public List<Mask>? Masks { get; init; }

    public static BuildingSettings Of(Building b)
    {
        var o = MapDraft.Outline(b);
        return new() { Name = b.Name, Theme = b.Theme, Walls = b.Walls, Mode = o.ModeValue, DoorSideLines = o.DoorSideLines, WallTopOverlay = o.WallTopOverlay, Artwork = b.Artwork, Minimap = b.Minimap, Masks = b.Masks };
    }

    public Building ApplyTo(Building b) => b with
    {
        Name = Texts.Clean(Name), Theme = Theme, Walls = Walls, Artwork = Artwork, Minimap = Minimap, Masks = Masks is { Count: > 0 } ? Masks : null,
        Outline = MapDraft.Outline(b) with { ModeValue = Mode, DoorSideLines = DoorSideLines, WallTopOverlay = WallTopOverlay },
    };
}

static class Texts
{
    /// <summary>名前（表示名）を整える: 前後の空白を除き、空なら null</summary>
    public static string? Clean(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    public static double Round(double v) => Math.Round(v, 4);
    public static RoomPoint Round(RoomPoint p) => new(Round(p.X), Round(p.Y));
    public static WorldPoint Round(WorldPoint p) => new(Round(p.X), Round(p.Y));
}

/// <summary>建物 1 つを指す操作</summary>
public abstract record BuildingOperation : Operation
{
    public required string Building { get; init; }
    protected override string LabelName(MapDraft draft) => draft.Building(Building).DisplayName;
}

[Operation("building.add", "op.label.addBuilding")]
public sealed record AddBuilding : Operation
{
    public string? Name { get; init; }
    /// <summary>[幅, 奥行き]（矩形）</summary>
    public double[]? Size { get; init; }
    public List<RoomPoint>? Vertices { get; init; }
    public WorldPoint? Position { get; init; }
    public Patch<BuildingSettings>? Set { get; init; }
    string added = "";

    protected override string LabelName(MapDraft draft) => added;

    public override string Apply(MapDraft draft)
    {
        if (Size == null == (Vertices == null)) throw new OperationException("op.error.oneOf", new { a = "size", b = "vertices" });
        if (Size is { } s && (s.Length != 2 || s[0] <= 0 || s[1] <= 0)) throw new OperationException("op.error.size");
        var points = Vertices ?? [new(0, 0), new(Size![0], 0), new(Size[0], Size[1]), new(0, Size[1])];
        if (points.Count < VertexRules.MinCount) throw new OperationException(DiagnosticCode.OutlineTooFewVertices);
        var b = new Building
        {
            Id = draft.NewBuildingId(), Name = Texts.Clean(Name),
            Outline = new VertexOutline { Vertices = points.Select(p => new Vertex { Id = Uids.New(Uids.Vertex), At = Texts.Round(p), Transient = true }).ToList() },
        };
        if (Set != null) b = SetBuilding.Change(draft, b, Set, null);
        draft.Create(b);
        added = b.DisplayName;
        if (Position is { } at) draft.Place(b.Id, Texts.Round(at));
        return b.Id;
    }
}

[Operation("building.set", "op.label.set")]
public sealed record SetBuilding : BuildingOperation
{
    public required Patch<BuildingSettings> Set { get; init; }
    public List<string>? Clear { get; init; }
    string name = "";

    public override string? Apply(MapDraft draft)
    {
        var b = Change(draft, draft.RoomBuilding(Building), Set, Clear);
        draft.Set(b);
        name = b.DisplayName;
        return null;
    }

    protected override string LabelName(MapDraft draft) => name;   // 表示名が変わると、Building では引けない

    internal static Building Change(MapDraft draft, Building b, Patch<BuildingSettings> set, List<string>? clear)
    {
        var s = set.Apply(BuildingSettings.Of(b), clear);
        if (set.Has("theme") && s.Theme != null) s = s with { Theme = draft.Asset(AssetThemes.Section, s.Theme) };
        if (set.Has("walls") && s.Walls is { } w)
            s = s with { Walls = w with { Pattern = w.Pattern == null ? null : draft.Asset("patterns", w.Pattern), Exterior = Assets.Optional(draft, "patterns", w.Exterior) } };
        if (set.Has("masks")) s = s with { Masks = s.Masks?.Select(m => m with { Anchor = m.Anchor with { Vertex = draft.Vertex(b, m.Anchor.Vertex).Id } }).ToList() };
        if (s.Mode is not (null or "visible" or "floor")) throw new OperationException("op.error.mode", new { mode = s.Mode });
        return s.ApplyTo(b);
    }
}

static class Assets
{
    public static Maybe<string> Optional(MapDraft draft, string section, Maybe<string> reference) =>
        reference.Value is { } r ? Maybe<string>.Of(draft.Asset(section, r)) : reference;

    public static FloorSpec? Floor(MapDraft draft, FloorSpec? floor)
    {
        if (floor == null) return null;
        floor = floor with { Pattern = floor.Pattern is { } p ? draft.Asset("patterns", p) : null, Values = SetEdge.Written(floor.Values) };
        return floor is { Pattern: null, Values: null, Variant: null or { Count: 0 } } ? null : floor;
    }
}

[Operation("building.move", "map.moveLabel")]
public sealed record MoveBuilding : BuildingOperation
{
    public required WorldPoint To { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.PlacedBuilding(draft.RoomBuilding(Building).Id);
        if (draft.Map.Buildings.First(x => Names.Same(x.Id, b.Id)).Attach != null) throw new OperationException("op.error.attached", new { name = b.DisplayName });
        draft.SetPlacement(b.Id, pl => pl with { Position = Texts.Round(To) });
        return null;
    }
}

[Operation("building.place", "add.placeLabel")]
public sealed record PlaceBuilding : BuildingOperation
{
    public required WorldPoint At { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.Building(Building);
        if (draft.IsPlaced(b.Id)) throw new OperationException("op.error.alreadyPlaced", new { name = b.DisplayName });
        draft.Place(b.Id, Texts.Round(At));
        return null;
    }
}

[Operation("building.unplace", "hierarchy.unplaceLabel")]
public sealed record UnplaceBuilding : BuildingOperation
{
    public override string? Apply(MapDraft draft)
    {
        TakeOut(draft, draft.PlacedBuilding(draft.RoomBuilding(Building).Id));
        return null;
    }

    /// <summary>
    /// 配置を外す。この建物に接続していた建物は、接続を外して今の位置に置く。通路の端に使われていればエラー
    /// </summary>
    internal static void TakeOut(MapDraft draft, Building b)
    {
        var used = draft.CorridorEnds().Where(e => Names.Same(e.End.Building, b.Id)).Select(e => e.Corridor.DisplayName).Distinct().ToList();
        if (used.Count > 0) throw new OperationException("op.error.usedByCorridor", new { name = b.DisplayName, corridors = string.Join(", ", used) });
        var project = draft.Project;
        foreach (var pl in project.Map.Buildings.Where(x => x.Attach is { } a && Names.Same(a.To.Building, b.Id)))
            DetachBuilding.Detach(draft, pl.Id, project.Buildings[pl.Id].Origin);
        draft.Unplace(b.Id);
    }
}

[Operation("building.replace", "op.label.replaceBuilding")]
public sealed record ReplaceBuilding : BuildingOperation
{
    public required JsonObject Content { get; init; }
    string name = "";

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        Building content;
        try { content = ModelJson.Read<Building>(Content.ToJsonString()); }
        catch (Exception e) when (Faults.IsJson(e)) { throw new OperationException("op.error.badValue", new { path = "building.replace.content" }); }
        if (Content["format"] == null || content.Format != Core.Building.FormatName || content.Outline.AsVertices() is not { Vertices.Count: >= 3 }) throw new OperationException("op.error.badValue", new { path = "building.replace.content" });
        content = content with { Id = b.Id };
        name = content.DisplayName;
        draft.Set(content);
        return null;
    }

    protected override string LabelName(MapDraft draft) => name;   // 表示名も変わるので、指した名前では探せない
}

[Operation("building.remove", "op.label.removeBuilding")]
public sealed record RemoveBuilding : BuildingOperation
{
    string name = "";

    public override string? Apply(MapDraft draft)
    {
        var b = draft.Building(Building);
        name = b.DisplayName;
        Transports.Release(draft, b.Id);
        if (draft.IsPlaced(b.Id))
            if (!b.Outline.IsRoom) draft.Unplace(b.Id);
            else UnplaceBuilding.TakeOut(draft, b);
        draft.Delete(b.Id);
        Vents.Forget(draft, b.Id);
        return null;
    }

    protected override string LabelName(MapDraft draft) => name;   // もう無いので、消す前の名前
}

[Operation("building.attach", "HierarchyPanel.BuildingMenu.6")]
public sealed record AttachBuilding : BuildingOperation
{
    public required string Door { get; init; }
    public required DoorRef To { get; init; }

    protected override string LabelParent(MapDraft draft) => draft.Building(To.Building).DisplayName;

    public override string? Apply(MapDraft draft)
    {
        var child = draft.RoomBuilding(Building);
        var parent = draft.PlacedBuilding(draft.RoomBuilding(To.Building).Id);
        var (door, parentDoor) = (draft.Door(child, Door), draft.Door(parent, To.Door));
        DoorUse.CheckFree(draft, child, door, exceptChild: child.Id);
        DoorUse.CheckFree(draft, parent, parentDoor, exceptChild: child.Id);
        if (draft.Project.Layout.IsDescendant(parent.Id, child.Id)) throw new OperationException(DiagnosticCode.AttachCycle, new { id = child.DisplayName });
        var project = draft.Project;
        if (MapLayout.Anchor(project, child, door) is { } ca && MapLayout.Anchor(project, parent, parentDoor) is { } pa && ca.Side != MapLayout.Opposite(pa.Side))
            throw new OperationException(DiagnosticCode.AttachSideMismatch, new
            {
                id = child.DisplayName, door = door.DisplayName, side = ca.Side, parent = parent.DisplayName, parentDoor = parentDoor.DisplayName, parentSide = pa.Side, need = MapLayout.Opposite(pa.Side),
            });
        var attach = new DoorAttach { Door = door.Id, To = new DoorRef { Building = parent.Id, Door = parentDoor.Id } };
        if (draft.IsPlaced(child.Id)) draft.SetPlacement(child.Id, pl => pl with { Position = null, Attach = attach });
        else draft.Place(child.Id, null, attach);
        return null;
    }
}

[Operation("building.detach", "HierarchyPanel.BuildingMenu.8")]
public sealed record DetachBuilding : BuildingOperation
{
    public override string? Apply(MapDraft draft)
    {
        var b = draft.PlacedBuilding(Building);
        if (draft.Map.Buildings.First(x => Names.Same(x.Id, b.Id)).Attach == null) throw new OperationException("op.error.notAttached", new { name = b.DisplayName });
        Detach(draft, b.Id, draft.Project.Buildings[b.Id].Origin);
        return null;
    }

    /// <summary>接続を外して、今の位置に置く</summary>
    internal static void Detach(MapDraft draft, string id, WorldPoint at) =>
        draft.SetPlacement(id, pl => pl with { Attach = null, Position = new WorldPoint(Math.Round(at.X, 6), Math.Round(at.Y, 6)) });
}

[Operation("building.order", "op.label.order")]
public sealed record OrderBuilding : BuildingOperation
{
    public string? Before { get; init; }
    public string? After { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.PlacedBuilding(Building);
        var target = draft.PlacedBuilding(ListEdits.Target(Before, After));
        var layout = draft.Project.Layout;
        bool siblings = b.Outline.IsRoom == target.Outline.IsRoom
            && Names.Same(layout.Parent.GetValueOrDefault(b.Id) ?? "", layout.Parent.GetValueOrDefault(target.Id) ?? "");
        if (!siblings) throw new OperationException("op.error.notSiblings", new { a = b.DisplayName, b = target.DisplayName });
        draft.Map = draft.Map with { Buildings = ListEdits.Move(draft.Map.Buildings, x => x.Id, b.Id, target.Id, After != null) };
        return null;
    }
}

/// <summary>並びの変更</summary>
static class ListEdits
{
    /// <summary>before か after のどちらか 1 つ</summary>
    public static string Target(string? before, string? after) =>
        before == null == (after == null) ? throw new OperationException("op.error.oneOf", new { a = "before", b = "after" }) : before ?? after!;

    public static List<T> Move<T>(IReadOnlyList<T> list, Func<T, string> id, string moved, string target, bool after)
    {
        if (Names.Same(moved, target)) return list.ToList();
        var item = list.First(x => Names.Same(id(x), moved));
        var outp = list.Where(x => !Names.Same(id(x), moved)).ToList();
        outp.Insert(outp.FindIndex(x => Names.Same(id(x), target)) + (after ? 1 : 0), item);
        return outp;
    }

    /// <summary>空のリストは書かない</summary>
    public static List<T>? OrNull<T>(IEnumerable<T> items) => items.ToList() is { Count: > 0 } l ? l : null;
}
