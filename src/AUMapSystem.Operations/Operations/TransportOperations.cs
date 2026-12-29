using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>移動装置の設定（transport.add・transport.set で変える所）</summary>
public sealed record TransportSettings
{
    /// <inheritdoc cref="TransportSpec.Name"/>
    public string? Name { get; init; }
    /// <inheritdoc cref="TransportSpec.Style"/>
    public string? Style { get; init; }
    /// <inheritdoc cref="TransportSpec.From"/>
    public TransportEnd From { get; init; } = new();
    /// <inheritdoc cref="TransportSpec.To"/>
    public TransportEnd To { get; init; } = new();
    /// <inheritdoc cref="TransportSpec.UpSeconds"/>
    public double? UpSeconds { get; init; }
    /// <inheritdoc cref="TransportSpec.DownSeconds"/>
    public double? DownSeconds { get; init; }
    /// <inheritdoc cref="TransportSpec.StopDistance"/>
    public double? StopDistance { get; init; }
}

/// <summary>移動装置 1 つを指す操作</summary>
public abstract record TransportOperation : Operation
{
    public override bool ShapesTransports => true;
    /// <summary>移動装置（UID か表示名）</summary>
    public required string Transport { get; init; }
    protected string Name { get; set; } = "";
    protected override string LabelName(MapDraft draft) => Name;
}

[Operation("transport.add", "op.label.addTransport")]
public sealed record AddTransport : Operation
{
    /// <summary>TransportKinds の種類</summary>
    public required string Kind { get; init; }
    public required TransportEnd From { get; init; }
    public required TransportEnd To { get; init; }
    public Patch<TransportSettings>? Set { get; init; }
    string name = "";

    public override string Apply(MapDraft draft)
    {
        var t = Transports.Check(draft, new TransportSpec { Id = Transports.NewId(draft), Kind = Kind, From = From, To = To }, Set, true);
        draft.Map = draft.Map with { Transports = [.. draft.Map.Transports ?? new(), t] };
        name = Named.TransportLabel(t);
        return t.Id;
    }

    protected override string LabelName(MapDraft draft) => name;
}

/// <summary>移動装置の設定を変える。はしごの片方の端だけを動かすと、もう片方の端の x も合わせる</summary>
[Operation("transport.set", "op.label.set")]
public sealed record SetTransport : TransportOperation
{
    public required Patch<TransportSettings> Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var t = Transports.Find(draft, Transport);
        var next = Transports.Check(draft, t, Set, Set.Has("from") && Set.Has("to"));
        Transports.Change(draft, x => ReferenceEquals(x, t) ? next : x);
        Name = Named.TransportLabel(next);
        return null;
    }
}

[Operation("transport.remove", "op.label.removeTransport")]
public sealed record RemoveTransport : TransportOperation
{
    public override string? Apply(MapDraft draft)
    {
        var t = Transports.Find(draft, Transport);
        Name = Named.TransportLabel(t);
        Transports.Change(draft, x => ReferenceEquals(x, t) ? null : x);
        return null;
    }
}

[Operation("transport.duplicate", "op.label.duplicateTransport")]
public sealed record DuplicateTransport : TransportOperation
{
    /// <summary>もとの位置からのずれ</summary>
    public required Offset By { get; init; }

    public override string Apply(MapDraft draft)
    {
        var t = Transports.Find(draft, Transport);
        TransportEnd Moved(TransportEnd e) => e with { At = Texts.Round(new RoomPoint(e.At.X + By.X, e.At.Y + By.Y)) };
        var copy = t with { Id = Transports.NewId(draft), Name = DuplicateBuilding.NextName(t.Name, draft.Map.Transports!.Select(x => x.Name)), From = Moved(t.From), To = Moved(t.To) };
        draft.Map = draft.Map with { Transports = [.. draft.Map.Transports!, copy] };
        Name = Named.TransportLabel(t);
        return copy.Id;
    }
}

static class Transports
{
    public static string NewId(MapDraft draft) => Uids.New(Uids.Transport, (draft.Map.Transports ?? new()).Select(t => t.Id));

    public static TransportSpec Find(MapDraft draft, string selector) =>
        MapDraft.Pick(draft.Map.Transports ?? new(), selector, t => t.Id, t => t.Name, "op.error.unknownTransport");

    /// <summary>f で変える（null にした物は削除する）</summary>
    public static void Change(MapDraft draft, Func<TransportSpec, TransportSpec?> f)
    {
        if (draft.Map.Transports is not { } all) return;
        var next = all.Select(f).OfType<TransportSpec>().ToList();
        if (!next.SequenceEqual(all)) draft.Map = draft.Map with { Transports = ListEdits.OrNull(next) };
    }

    /// <summary>set を適用した物。使えない値なら断る。bothEnds は、2 つの端の両方を書いたか</summary>
    public static TransportSpec Check(MapDraft draft, TransportSpec t, Patch<TransportSettings>? set, bool bothEnds)
    {
        var kind = TransportKinds.Of(t.Kind) ?? throw new OperationException(DiagnosticCode.TransportKindUnknown, new { value = t.Kind, kinds = string.Join(", ", TransportKinds.All.Select(k => k.Id)) });
        var s = new TransportSettings { Name = t.Name, Style = t.Style, From = t.From, To = t.To, UpSeconds = t.UpSeconds, DownSeconds = t.DownSeconds, StopDistance = t.StopDistance };
        if (set != null) s = set.Apply(s);
        TransportEnd End(TransportEnd e) => new() { Building = e.Building == null ? null : draft.RoomBuilding(e.Building).Id, At = Texts.Round(e.At) };
        t = t with { Name = Texts.Clean(s.Name), Style = s.Style, From = End(s.From), To = End(s.To), UpSeconds = s.UpSeconds, DownSeconds = s.DownSeconds, StopDistance = s.StopDistance };
        var name = Named.TransportLabel(t);
        if (t.Style != null && !kind.Styles.Contains(t.Style)) throw new OperationException(DiagnosticCode.TransportStyleUnknown, new { name, value = t.Style, styles = string.Join(", ", kind.Styles) });
        if (TransportSettingsCheck(t) is { } bad) throw new OperationException(DiagnosticCode.TransportSettingInvalid, new { name, key = bad.Key, value = bad.Value });
        if (bothEnds && PlacedTransport.Of(draft.Project, t) is { IsStraight: false }) throw new OperationException(DiagnosticCode.LadderNotVertical, new { name });
        return t;
    }

    static (string Key, double Value)? TransportSettingsCheck(TransportSpec t)
    {
        foreach (var (key, value, ok) in TransportKinds.Settings(t)) if (!ok) return (key, value);
        return null;
    }

    // ---------------------------------------------------------------- 建物に合わせる

    /// <summary>建物を消す: 端が 2 つとも建物の中にある物は消し、片方だけの物は、その端を今の位置に残す</summary>
    public static void Release(MapDraft draft, string building)
    {
        if (draft.Map.Transports == null) return;
        var project = draft.Project;
        TransportEnd? End(TransportEnd e) => !e.In(building) ? e : PlacedTransport.At(project, e) is { } at ? new() { At = Texts.Round(new RoomPoint(at.X, at.Y)) } : null;
        Change(draft, t => t.From.In(building) && t.To.In(building) || End(t.From) is not { } from || End(t.To) is not { } to ? null : t with { From = from, To = to });
    }

    /// <summary>建物の向きを変えた: 中の端を移す。はしごは立てたままなので、90 度回した建物では、下の端の位置から上に伸ばし直す</summary>
    public static void Turn(MapDraft draft, string building, RoomTurn turn, Func<RoomPoint, RoomPoint> place)
    {
        if (turn == RoomTurn.None) return;
        Change(draft, t =>
        {
            TransportEnd Moved(TransportEnd e) => e.In(building) ? e with { At = Texts.Round(place(e.At)) } : e;
            var moved = t with { From = Moved(t.From), To = Moved(t.To) };
            if (!turn.Swaps || t.Kind != TransportKinds.Ladder || !t.From.In(building) || !t.To.In(building)) return moved;
            draft.Note("turn.note.ladder", new { name = Named.TransportLabel(t) });
            bool up = t.To.At.Y >= t.From.At.Y;
            double height = Math.Abs(t.To.At.Y - t.From.At.Y);
            TransportEnd Above(TransportEnd low) => low with { At = Texts.Round(new RoomPoint(low.At.X, low.At.Y + height)) };
            return up ? moved with { To = Above(moved.From) } : moved with { From = Above(moved.To) };
        });
    }

    /// <summary>建物の複製: 端が 2 つとも中にある物を写す</summary>
    public static void Copy(MapDraft draft, string from, string to)
    {
        foreach (var t in (draft.Map.Transports ?? new()).Where(t => t.From.In(from) && t.To.In(from)).ToList())
            draft.Map = draft.Map with { Transports = [.. draft.Map.Transports!, t with { Id = NewId(draft), From = t.From with { Building = to }, To = t.To with { Building = to } }] };
    }

    /// <summary>位置の決まった、まっすぐなはしご</summary>
    public static Dictionary<string, PlacedTransport> Ladders(MapDraft draft) =>
        draft.Map.Transports?.Any(t => t.Kind == TransportKinds.Ladder) == true
            ? PlacedTransport.All(draft.Project).Where(t => t.Kind.Id == TransportKinds.Ladder && t.IsStraight).DistinctBy(t => t.Spec.Id).ToDictionary(t => t.Spec.Id) : new();

    /// <summary>操作で建物か片方の端が動いて、まっすぐでなくなったはしごの、動いていない方の端の x を合わせる</summary>
    public static void Straighten(MapDraft draft, IReadOnlyDictionary<string, PlacedTransport> before, bool note)
    {
        if (before.Count == 0) return;
        var bent = PlacedTransport.All(draft.Project).Where(t => !t.IsStraight && before.ContainsKey(t.Spec.Id)).ToDictionary(t => t.Spec.Id);
        if (bent.Count == 0) return;
        Change(draft, t =>
        {
            if (bent.GetValueOrDefault(t.Id) is not { } now) return t;
            if (note) draft.Note("transport.note.straight", new { name = Named.TransportLabel(t) });
            TransportEnd Shift(TransportEnd e, double by) => e with { At = Texts.Round(new RoomPoint(e.At.X + by, e.At.Y)) };
            bool moved = Math.Abs(now.From.X - before[t.Id].From.X) >= PlacedTransport.Straight;
            return moved ? t with { To = Shift(t.To, now.From.X - now.To.X) } : t with { From = Shift(t.From, now.To.X - now.From.X) };
        });
    }
}
