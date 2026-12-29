using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>マップの部屋を選ぶ欄。first（自動など）を選んだら null</summary>
public static class RoomChoices
{
    public static void Field(PropertySheet sheet, MapProject project, string label, List<ChoiceItem> first, string? room, Action<string?> commit)
    {
        var rooms = project.Map.Rooms ?? new();
        int k = room == null ? 0 : rooms.FindIndex(r => Names.Same(r.Id, room));
        sheet.Choice(label, first.Concat(rooms.Select(r => new ChoiceItem(r.DisplayName, r.SystemType))).ToList(), room == null ? 0 : k < 0 ? -1 : k + first.Count,
            i => commit(i < first.Count ? null : rooms[i - first.Count].Id));
    }
}
