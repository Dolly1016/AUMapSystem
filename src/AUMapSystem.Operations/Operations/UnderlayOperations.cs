using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>参考画像を追加する。PNG を map/underlays/ に写す</summary>
[Operation("underlay.add", "op.label.addUnderlay")]
public sealed record AddUnderlay : Operation
{
    /// <summary>PNG（プロジェクトのディレクトリからの相対パスか絶対パス）</summary>
    public required string File { get; init; }
    public Patch<UnderlaySpec>? Set { get; init; }
    string added = "";

    public override string Apply(MapDraft draft)
    {
        byte[] bytes;
        try { bytes = System.IO.File.ReadAllBytes(draft.Files.FullPath(File)); }
        catch (Exception e) when (Faults.IsFile(e) || e is ArgumentException) { throw new OperationException("op.error.imageFile", new { file = File, message = e.Message }); }
        ReadOnlySpan<byte> png = [0x89, (byte)'P', (byte)'N', (byte)'G'];
        if (!bytes.AsSpan().StartsWith(png)) throw new OperationException("op.error.mediaFormat", new { file = File });
        var all = draft.Map.Underlays ?? new();
        var stem = Path.GetFileNameWithoutExtension(File);
        var names = Enumerable.Range(1, int.MaxValue).Select(i => i == 1 ? stem : $"{stem} {i}");
        var file = names.Select(n => $"map/underlays/{n}.png").First(f => !draft.Files.Exists(f));
        draft.SetImage(file, new FileBytes(bytes));
        var u = Underlays.Check((Set ?? new Patch<UnderlaySpec>(new())).Apply(new UnderlaySpec()) with { Image = file });
        if (u.Id == "") u = u with { Id = names.First(n => all.All(x => !Names.Same(x.Id, n))) };
        draft.Map = draft.Map with { Underlays = [.. all, u] };
        return added = u.Id;
    }

    protected override string LabelName(MapDraft draft) => added;
}

[Operation("underlay.set", "op.label.set")]
public sealed record SetUnderlay : Operation
{
    public required string Underlay { get; init; }
    public required Patch<UnderlaySpec> Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var u = Underlays.Find(draft, Underlay);
        var next = Underlays.Check(Set.Apply(u)) with { Id = u.Id, Image = u.Image };
        draft.Map = draft.Map with { Underlays = draft.Map.Underlays!.Select(x => ReferenceEquals(x, u) ? next : x).ToList() };
        return null;
    }

    protected override string LabelName(MapDraft draft) => Underlay;
}

[Operation("underlay.remove", "op.label.removeUnderlay")]
public sealed record RemoveUnderlay : Operation
{
    public required string Underlay { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var u = Underlays.Find(draft, Underlay);
        draft.Map = draft.Map with { Underlays = ListEdits.OrNull(draft.Map.Underlays!.Where(x => x != u)) };
        return null;
    }

    protected override string LabelName(MapDraft draft) => Underlay;
}

static class Underlays
{
    public static UnderlaySpec Find(MapDraft draft, string id) =>
        draft.Map.Underlays?.FirstOrDefault(u => Names.Same(u.Id, id)) ?? throw new OperationException("op.error.unknownUnderlay", new { name = id });

    public static UnderlaySpec Check(UnderlaySpec u) =>
        u.Width is <= 0 || u.Opacity is < 0 or > 1 ? throw new OperationException("op.error.badValue", new { path = "underlay" }) : u with { At = Texts.Round(u.At) };
}
