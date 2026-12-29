using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>マップの設定（map.set で変える所）</summary>
public sealed record MapSettings
{
    /// <inheritdoc cref="MapDocument.Id"/>
    public string? Id { get; init; }
    /// <inheritdoc cref="MapDocument.Definition"/>
    public MapDefinitionSpec? Definition { get; init; }
    /// <inheritdoc cref="MapDocument.Style"/>
    public MapStyle? Style { get; init; }
    /// <inheritdoc cref="MapDocument.BackgroundColor"/>
    [ColorValue]
    public string? BackgroundColor { get; init; }
    /// <inheritdoc cref="MapDocument.Ground"/>
    public GroundSpec? Ground { get; init; }
    /// <inheritdoc cref="MapDocument.Spawn"/>
    public SpawnSpec? Spawn { get; init; }
    /// <inheritdoc cref="MapDocument.DoorOpening"/>
    [Choices("auto", "minigame")]
    public string? DoorOpening { get; init; }
    /// <inheritdoc cref="MapDocument.DoorCloseSeconds"/>
    public double? DoorCloseSeconds { get; init; }
    /// <inheritdoc cref="VentSpec.Style"/>
    [Choices("skeld", "polus")]
    public string? VentStyle { get; init; }
    /// <inheritdoc cref="MapDocument.Tasks"/>
    public MapTasks? Tasks { get; init; }
    /// <inheritdoc cref="MapDocument.Sounds"/>
    public MapSounds? Sounds { get; init; }
    /// <inheritdoc cref="MapDocument.Minimap"/>
    public MinimapSpec? Minimap { get; init; }
}

[Operation("map.set", "op.label.setMap")]
public sealed record SetMap : Operation
{
    public required Patch<MapSettings> Set { get; init; }
    public List<string>? Clear { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var m = draft.Map;
        var s = Set.Apply(new MapSettings
        {
            Id = m.Id, Definition = m.Definition, Style = m.Style, BackgroundColor = m.BackgroundColor, Ground = m.Ground, Spawn = m.Spawn, DoorOpening = m.DoorOpening, DoorCloseSeconds = m.DoorCloseSeconds, VentStyle = m.Vents?.Style, Tasks = m.Tasks, Sounds = m.Sounds, Minimap = m.Minimap,
        }, Clear);
        if (Set.Has("id") && !string.IsNullOrEmpty(s.Id) && NewProjects.MapIdProblem(s.Id) != null) throw new OperationException("op.error.mapId", new { id = s.Id });
        if (Set.Has("backgroundColor") && s.BackgroundColor is { } color && !MapColor.TryParse(color, out _)) throw new OperationException("op.error.badValue", new { path = "backgroundColor" });
        if (Set.Has("style") && s.Style != null) s = s with { Style = Resolve(draft, s.Style) };
        if (Set.Has("sounds")) s = s with { Sounds = SoundReferences.Resolve(draft, s.Sounds) };
        if (!VentStyles.Known(s.VentStyle)) throw new OperationException(DiagnosticCode.VentStyleUnknown, new { value = s.VentStyle });
        if (Set.Has("tasks") && s.Tasks is { } t) s = s with { Tasks = new MapTasks { Common = Tasks(draft, t.Common), Long = Tasks(draft, t.Long), Short = Tasks(draft, t.Short) } };
        draft.Map = m with
        {
            Sounds = s.Sounds, Id = s.Id ?? "", Definition = s.Definition, Style = s.Style, BackgroundColor = s.BackgroundColor, Ground = s.Ground, Spawn = s.Spawn, DoorOpening = s.DoorOpening, DoorCloseSeconds = s.DoorCloseSeconds, Vents = Vents.OrNull((m.Vents ?? new()) with { Style = s.VentStyle }), Tasks = s.Tasks, Minimap = s.Minimap,
        };
        return null;
    }

    static List<TaskRef>? Tasks(MapDraft draft, List<TaskRef>? list) => list == null ? null : ListEdits.OrNull(list.Select(t => t with { Task = draft.Asset("tasks", t.Task), Minigame = t.Minigame == null ? null : draft.Asset(MinigameInfo.Section, t.Minigame) }));

    static MapStyle Resolve(MapDraft draft, MapStyle s)
    {
        string? Asset(string section, string? r) => r == null ? null : draft.Asset(section, r);
        return s with
        {
            Themes = s.Themes is { } t && (t.Map ?? t.Building) != null ? new ThemeRefs { Map = Asset(AssetThemes.Section, t.Map), Building = Asset(AssetThemes.Section, t.Building) } : null,
            Patterns = s.Patterns is { } p ? new PatternStyle { Floor = Asset("patterns", p.Floor), Wall = Asset("patterns", p.Wall), Exterior = Asset("patterns", p.Exterior), Passage = Asset("patterns", p.Passage) } : null,
        };
    }
}

// ---------------------------------------------------------------- アセットパック

[Operation("pack.add", "op.label.addPack")]
public sealed record AddPack : Operation
{
    public required string Id { get; init; }
    public required string Version { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var packs = draft.Map.Assets?.Packs ?? new();
        if (packs.Any(p => Names.Same(p.Id, Id) && p.Version == Version)) throw new OperationException("op.error.packExists", new { id = Id });
        var found = new AssetStore().Find(Id, Version, draft.Project.Root) ?? throw new OperationException("op.error.packMissing", new { id = Id, version = Version });
        var pack = new PackRef { Id = Id, Version = Version, Sha256 = File.Exists(found.Path) ? AssetStore.Sha256(found.Path) : null };
        // 同じパックの別の版は、同じ所で置き換える（1 つのマップで、版は 1 つ）
        var next = packs.ToList();
        if (next.FindIndex(p => Names.Same(p.Id, Id)) is >= 0 and var at) next[at] = pack;
        else next.Add(pack);
        draft.SetPack(Id, AssetStore.Read(found.Path, Id, Version));
        draft.Map = draft.Map with { Assets = (draft.Map.Assets ?? new AssetRefs()) with { Packs = next } };
        return null;
    }

    protected override string LabelName(MapDraft draft) => Id;
}

[Operation("pack.remove", "op.label.removePack")]
public sealed record RemovePack : Operation
{
    public required string Id { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var packs = draft.Map.Assets?.Packs ?? new();
        if (!packs.Any(p => Names.Same(p.Id, Id))) throw new OperationException("op.error.unknownPack", new { name = Id });
        draft.SetPack(Id, null);
        draft.Map = draft.Map with { Assets = draft.Map.Assets! with { Packs = packs.Where(p => !Names.Same(p.Id, Id)).ToList() } };
        return null;
    }

    protected override string LabelName(MapDraft draft) => Id;
}

// ---------------------------------------------------------------- 背景

[Operation("background.add", "add.backgroundLabel")]
public sealed record AddBackground : Operation
{
    public required Patch<BackgroundSpec> Set { get; init; }
    string added = "";

    /// <summary>背景を足す（一番手前）。id を書かなければ background1, background2, … のうち使っていない物</summary>
    public override string Apply(MapDraft draft)
    {
        var all = draft.Map.Backgrounds ?? new();
        var bg = Backgrounds.Resolve(draft, Set.Apply(new BackgroundSpec()));
        if (bg.Id == "") bg = bg with { Id = Enumerable.Range(1, int.MaxValue).Select(i => $"background{i}").First(x => all.All(b => !Names.Same(b.Id, x))) };
        if (all.Any(b => Names.Same(b.Id, bg.Id))) throw new OperationException(DiagnosticCode.BackgroundIdDuplicate, new { id = bg.Id });
        draft.Map = draft.Map with { Backgrounds = [bg, .. all] };
        return added = bg.Id;
    }

    protected override string LabelName(MapDraft draft) => added;
}

[Operation("background.set", "op.label.set")]
public sealed record SetBackground : Operation
{
    public required string Background { get; init; }
    public required Patch<BackgroundSpec> Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        if (Set.Has("id")) throw new OperationException("op.error.backgroundId");
        var bg = draft.Background(Background);
        var next = Backgrounds.Resolve(draft, Set.Apply(bg));
        Backgrounds.Put(draft, bg, next);
        return null;
    }

    protected override string LabelName(MapDraft draft) => Background;
}

[Operation("background.remove", "op.label.removeBackground")]
public sealed record RemoveBackground : Operation
{
    public required string Background { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var bg = draft.Background(Background);
        draft.Map = draft.Map with { Backgrounds = ListEdits.OrNull(draft.Map.Backgrounds!.Where(b => b != bg)) };
        return null;
    }

    protected override string LabelName(MapDraft draft) => Background;
}

[Operation("background.order", "op.label.order")]
public sealed record OrderBackground : Operation
{
    public required string Background { get; init; }
    public string? Before { get; init; }
    public string? After { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var (bg, target) = (draft.Background(Background), draft.Background(ListEdits.Target(Before, After)));
        draft.Map = draft.Map with { Backgrounds = ListEdits.Move(draft.Map.Backgrounds!, b => b.Id, bg.Id, target.Id, After != null) };
        return null;
    }

    protected override string LabelName(MapDraft draft) => Background;
}

static class Backgrounds
{
    public static void Put(MapDraft draft, BackgroundSpec before, BackgroundSpec after) =>
        draft.Map = draft.Map with { Backgrounds = draft.Map.Backgrounds!.Select(b => ReferenceEquals(b, before) ? after : b).ToList() };

    /// <summary>描き込みの散布ブラシ・メッシュスタンプの参照を UID にする</summary>
    public static BackgroundSpec Resolve(MapDraft draft, BackgroundSpec bg)
    {
        if (bg.Outline?.Width is <= 0) throw new OperationException("op.error.badValue", new { path = "outline.width" });
        if (bg.Parallax is { } shift && (!ScenerySpec.Valid(shift) || bg.Outdoor != null)) throw new OperationException("op.error.parallax", new { name = bg.Id });
        bg = bg with { Sounds = SoundReferences.Resolve(draft, bg.Sounds) };
        return bg.Paint == null ? bg : bg with { Paint = bg.Paint.Select(q => Resolve(draft, q)).ToList() };
    }

    public static PaintSpec Resolve(MapDraft draft, PaintSpec q) => q with
    {
        Brush = q.Brush == null ? null : draft.Asset(MeshAssets.BrushSection, q.Brush), Stamp = q.Stamp == null ? null : draft.Asset(MeshAssets.StampSection, q.Stamp),
    };
}
