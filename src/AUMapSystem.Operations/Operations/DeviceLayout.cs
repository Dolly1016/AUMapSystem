using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>マップ全体で決める、ベントのタイプとつながり・サボタージュ・タスク。「ベント・サボタージュ・タスク」のウィンドウが編集する範囲</summary>
public sealed record DeviceLayout
{
    /// <inheritdoc cref="MapDocument.Vents"/>
    public VentSpec? Vents { get; init; }
    /// <inheritdoc cref="MapDocument.Sabotages"/>
    public List<SabotageSpec>? Sabotages { get; init; }
    /// <inheritdoc cref="MapDocument.Tasks"/>
    public MapTasks? Tasks { get; init; }

    public static DeviceLayout Of(MapProject project) => new() { Vents = project.Map.Vents, Sabotages = project.Map.Sabotages, Tasks = project.Map.Tasks };
}

[Operation("devices.replace", "op.label.replaceDevices")]
public sealed record ReplaceDevices : Operation
{
    public required DeviceLayout Content { get; init; }

    public override string? Apply(MapDraft draft)
    {
        draft.Map = draft.Map with { Vents = Content.Vents, Sabotages = Content.Sabotages, Tasks = Content.Tasks };
        return null;
    }
}
