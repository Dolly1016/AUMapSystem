using AUMapSystem.Core;
using AUMapSystem.Geometry;

namespace AUMapSystem.Operations;

/// <summary>
/// 通路を 1 つにまとめる。始めに書いた通路が残り（UID・名前・壁・床）、ほかの通路の接続先も受け持つ。ほかの通路は消える。
/// どう組んでも 1 つにつながらなければ、エラー
/// </summary>
[Operation("corridor.merge", "op.label.mergeCorridors")]
public sealed record MergeCorridors : Operation
{
    public required List<string> Corridors { get; init; }
    public string? Name { get; init; }
    string label = "";

    public override string? Apply(MapDraft draft)
    {
        var all = Corridors.Select(c => draft.PlacedBuilding(draft.Corridor(c).Id)).DistinctBy(b => Names.Normalize(b.Id)).ToList();
        if (all.Count < 2) throw new OperationException("op.error.mergeCount");
        label = string.Join("・", all.Select(b => b.DisplayName));
        var outline = LinkCorridors.Merge(draft.Project, all.Select(b => draft.Project.Buildings[b.Id]).ToList())
            ?? throw new OperationException("op.error.mergeCorridors", new { names = string.Join("、", all.Select(b => $"「{b.DisplayName}」")) });
        var kept = all[0];
        // 部屋の割り当ては、残す通路に無ければ、ほかの通路の物を引き継ぐ
        var region = kept.Interior?.Regions?.Default;
        if (region?.Room.Value == null && all.Select(b => b.Interior?.Regions?.Default?.Room.Value).FirstOrDefault(r => r != null) is { } room)
            kept = kept with { Interior = (kept.Interior ?? new Interior()) with { Regions = (kept.Interior?.Regions ?? new Regions()) with { Default = (region ?? new RegionSettings()) with { Room = Maybe<string>.Of(room) } } } };
        foreach (var b in all.Skip(1))
        {
            draft.Unplace(b.Id);
            draft.Delete(b.Id);
        }
        draft.Set(kept with { Name = Texts.Clean(Name) ?? kept.Name, Outline = outline });
        return null;
    }

    protected override string LabelName(MapDraft draft) => label;
}
