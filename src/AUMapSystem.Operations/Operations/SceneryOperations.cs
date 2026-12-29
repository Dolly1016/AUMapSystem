using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>景色 1 つを指す操作</summary>
public abstract record SceneryOperation : Operation
{
    /// <summary>景色（UID か表示名）</summary>
    public required string Scenery { get; init; }
    protected string Name { get; set; } = "";
    protected override string LabelName(MapDraft draft) => Name;
}

/// <summary>雲・星・雪を追加する（いちばん手前）</summary>
[Operation("scenery.add", "op.label.addScenery")]
public sealed record AddScenery : Operation
{
    /// <summary>SceneryKinds の種類</summary>
    public required string Kind { get; init; }
    public Patch<ScenerySpec>? Set { get; init; }
    string name = "";

    public override string Apply(MapDraft draft)
    {
        var all = draft.Map.Scenery ?? new();
        var s = SceneryEdits.Check(draft, new ScenerySpec { Id = Uids.New(Uids.Scenery, all.Select(x => x.Id)), Kind = Kind }, Set);
        draft.Map = draft.Map with { Scenery = [s, .. all] };
        name = Named.SceneryLabel(s);
        return s.Id;
    }

    protected override string LabelName(MapDraft draft) => name;
}

[Operation("scenery.set", "op.label.set")]
public sealed record SetScenery : SceneryOperation
{
    public required Patch<ScenerySpec> Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var s = SceneryEdits.Find(draft, Scenery);
        var next = SceneryEdits.Check(draft, s, Set);
        draft.Map = draft.Map with { Scenery = draft.Map.Scenery!.Select(x => ReferenceEquals(x, s) ? next : x).ToList() };
        Name = Named.SceneryLabel(next);
        return null;
    }
}

[Operation("scenery.remove", "op.label.removeScenery")]
public sealed record RemoveScenery : SceneryOperation
{
    public override string? Apply(MapDraft draft)
    {
        var s = SceneryEdits.Find(draft, Scenery);
        Name = Named.SceneryLabel(s);
        draft.Map = draft.Map with { Scenery = ListEdits.OrNull(draft.Map.Scenery!.Where(x => x != s)) };
        return null;
    }
}

[Operation("scenery.order", "op.label.order")]
public sealed record OrderScenery : SceneryOperation
{
    public string? Before { get; init; }
    public string? After { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var (s, target) = (SceneryEdits.Find(draft, Scenery), SceneryEdits.Find(draft, ListEdits.Target(Before, After)));
        Name = Named.SceneryLabel(s);
        draft.Map = draft.Map with { Scenery = ListEdits.Move(draft.Map.Scenery!, x => x.Id, s.Id, target.Id, After != null) };
        return null;
    }
}

static class SceneryEdits
{
    public static ScenerySpec Find(MapDraft draft, string selector) =>
        MapDraft.Pick(draft.Map.Scenery ?? new(), selector, s => s.Id, s => s.Name, "op.error.unknownScenery");

    /// <summary>set を適用した物。使えない値なら断る。種類と UID は変えられない</summary>
    public static ScenerySpec Check(MapDraft draft, ScenerySpec s, Patch<ScenerySpec>? set)
    {
        var next = set == null ? s : set.Apply(s) with { Id = s.Id, Kind = s.Kind };
        foreach (var (key, value) in next.Invalid())
            throw new OperationException("op.error.scenery", new { key, value = ModelJson.ToNode(value)?.ToJsonString() ?? "", kinds = string.Join(", ", SceneryKinds.All.Select(k => k.Id)) });
        return next with
        {
            Name = Texts.Clean(next.Name), Images = next.Images is { Count: > 0 } images ? images.Select(i => draft.Asset("objects", i)).ToList() : null,
            Colors = next.Colors is { Count: > 0 } ? next.Colors : null, Indoors = next.Indoors == true ? true : null,
        };
    }
}
