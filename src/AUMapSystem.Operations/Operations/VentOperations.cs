using AUMapSystem.Core;

namespace AUMapSystem.Operations;

[Operation("vent.add", "vent.add.label")]
public sealed record AddVent : ObjectOperation
{
    public required RoomPoint At { get; init; }
    public string? Name { get; init; }

    public override string Apply(MapDraft draft)
    {
        var host = draft.Host(Building);
        var o = new PlacedObject { Id = Uids.New(Uids.Object, host.Objects.Select(x => x.Id)), Name = Texts.Clean(Name), Device = Devices.Vent, At = Texts.Round(At) };
        draft.SetObjects(host, [.. host.Objects, o]);
        return o.Id;
    }
}

/// <summary>2 つのベントを指す操作</summary>
public abstract record VentLinkOperation : Operation
{
    /// <summary>つなぐベント（建物とオブジェクト。UID か表示名。屋外なら、建物は書かない）</summary>
    public required ObjectRef From { get; init; }
    public required ObjectRef To { get; init; }

    protected static ObjectRef Resolve(MapDraft draft, ObjectRef r)
    {
        var host = draft.Host(r.Building);
        var o = draft.Object(host, r.Object);
        return o.Device == Devices.Vent ? new ObjectRef { Building = host.Building, Object = o.Id } : throw new OperationException("op.error.notVent", new { name = Named.ObjectLabel(draft.Project, o) });
    }
}

[Operation("vent.link", "vent.link.label")]
public sealed record LinkVents : VentLinkOperation
{
    public override string? Apply(MapDraft draft)
    {
        var (from, to) = (Resolve(draft, From), Resolve(draft, To));
        var links = draft.Map.Vents?.Links ?? new();
        if (from.Is(to) || links.Any(l => l.Joins(from, to)))
            throw new OperationException(DiagnosticCode.VentLinkDuplicate, new { from = Named.ObjectLabel(draft.Project, from), to = Named.ObjectLabel(draft.Project, to) });
        foreach (var end in new[] { from, to })
            if (links.Count(l => l.Uses(end.Building, end.Object)) >= Devices.MaxVentLinks)
                throw new OperationException(DiagnosticCode.VentTooManyLinks, new { vent = Named.ObjectLabel(draft.Project, end), max = Devices.MaxVentLinks });
        draft.Map = draft.Map with { Vents = (draft.Map.Vents ?? new()) with { Links = [.. links, new VentLink { From = from, To = to }] } };
        return null;
    }
}

[Operation("vent.unlink", "vent.unlink.label")]
public sealed record UnlinkVents : VentLinkOperation
{
    public override string? Apply(MapDraft draft)
    {
        var (from, to) = (Resolve(draft, From), Resolve(draft, To));
        var links = draft.Map.Vents?.Links ?? new();
        if (!links.Any(l => l.Joins(from, to))) throw new OperationException("op.error.notLinked", new { from = Named.ObjectLabel(draft.Project, from), to = Named.ObjectLabel(draft.Project, to) });
        Vents.SetLinks(draft, links.Where(l => !l.Joins(from, to)));
        return null;
    }
}

static class Vents
{
    public static VentSpec? OrNull(VentSpec v) => v.Style == null && v.Links is not { Count: > 0 } ? null : v;

    public static void SetLinks(MapDraft draft, IEnumerable<VentLink> links) => draft.Map = draft.Map with { Vents = OrNull(draft.Map.Vents! with { Links = ListEdits.OrNull(links) }) };

    /// <summary>消した建物・オブジェクトのベントの、つながりを消す</summary>
    public static void Forget(MapDraft draft, string? building, string? obj = null)
    {
        if (draft.Map.Vents?.Links is { } links && links.Any(l => l.Uses(building, obj))) SetLinks(draft, links.Where(l => !l.Uses(building, obj)));
    }

    /// <summary>ベントの置き場所が変わった: つながりを、新しい指し方にする</summary>
    public static void Follow(MapDraft draft, ObjectRef before, ObjectRef after)
    {
        if (draft.Map.Vents?.Links is { } links && links.Any(l => l.Uses(before.Building, before.Object)))
            SetLinks(draft, links.Select(l => l with { From = l.From.Is(before) ? after : l.From, To = l.To.Is(before) ? after : l.To }));
    }
}

// ---------------------------------------------------------------- サボタージュ

/// <summary>サボタージュの設定（sabotage.set で変える所）</summary>
public sealed record SabotageSettings
{
    /// <inheritdoc cref="SabotageSpec.Seconds"/>
    public double? Seconds { get; init; }
    /// <inheritdoc cref="SabotageSpec.Fix"/>
    public string? Fix { get; init; }
    /// <inheritdoc cref="SabotageSpec.Minigame"/>
    public string? Minigame { get; init; }
    /// <inheritdoc cref="SabotageSpec.ButtonAt"/>
    public WorldPoint? ButtonAt { get; init; }
}

[Operation("sabotage.set", "op.label.setSabotage")]
public sealed record SetSabotage : Operation
{
    /// <summary>サボタージュの種類（SabotageKind.All）</summary>
    public required string Kind { get; init; }
    public Patch<SabotageSettings>? Set { get; init; }

    /// <summary>マップに無い種類なら追加する</summary>
    public override string? Apply(MapDraft draft)
    {
        var kind = Sabotages.Kind(Kind);
        var all = draft.Map.Sabotages ?? new();
        var before = all.FirstOrDefault(s => s.Kind == Kind) ?? new SabotageSpec { Kind = Kind };
        var s = new SabotageSettings { Seconds = before.Seconds, Fix = before.Fix, Minigame = before.Minigame, ButtonAt = before.ButtonAt };
        if (Set != null) s = Set.Apply(s);
        if (s.Seconds is { } sec && (kind.Seconds == null || !(sec > 0))) throw new OperationException(DiagnosticCode.SabotageSecondsInvalid, new { sabotage = kind.Name, value = sec });
        if (s.Fix != null && kind.Fixes.All(f => f.Id != s.Fix)) throw new OperationException(DiagnosticCode.SabotageFixUnknown, new { sabotage = kind.Name, value = s.Fix, fixes = string.Join(", ", kind.Fixes.Select(f => f.Id)) });
        var next = before with { Seconds = s.Seconds, Fix = s.Fix, Minigame = s.Minigame == null ? null : draft.Asset(MinigameInfo.Section, s.Minigame), ButtonAt = s.ButtonAt };
        // 並びは、いつも種類の順
        draft.Map = draft.Map with { Sabotages = all.Where(x => x.Kind != Kind).Append(next).OrderBy(x => Array.FindIndex(SabotageKind.All, k => k.Id == x.Kind)).ToList() };
        return null;
    }

    protected override string LabelName(MapDraft draft) => Sabotages.Kind(Kind).Name;
}

[Operation("sabotage.remove", "op.label.removeSabotage")]
public sealed record RemoveSabotage : Operation
{
    public required string Kind { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var kind = Sabotages.Kind(Kind);
        if (draft.Map.Sabotages?.Any(s => s.Kind == Kind) != true) throw new OperationException("op.error.noSabotage", new { name = kind.Name });
        draft.Map = draft.Map with { Sabotages = ListEdits.OrNull(draft.Map.Sabotages!.Where(s => s.Kind != Kind)) };
        return null;
    }

    protected override string LabelName(MapDraft draft) => Sabotages.Kind(Kind).Name;
}

static class Sabotages
{
    public static SabotageKind Kind(string id) =>
        SabotageKind.Of(id) ?? throw new OperationException(DiagnosticCode.SabotageKindUnknown, new { value = id, kinds = string.Join(", ", SabotageKind.All.Select(k => k.Id)) });
}
