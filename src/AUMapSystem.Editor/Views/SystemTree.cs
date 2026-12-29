using AUMapSystem.Core;
using Avalonia.Controls;

namespace AUMapSystem.Editor;

/// <summary>
/// システムの一覧（主な画面の左の「システム」）: 除染室・迷路・サボタージュ・ベント・移動装置など（MapSystems）を種類ごとに並べ、その下に構成要素を、ある建物の名前と出す。
/// 選ぶと Picked、構成要素のダブルクリックかメニューで OpenRequested（建物エディタで開く）
/// </summary>
public sealed class SystemTree : DockPanel
{
    readonly SortableTree tree = new();
    readonly Dictionary<string, (MapSystem System, SystemPart? Part)> rows = new();
    internal SortableTree List => tree;

    public event Action<MapSystem, SystemPart?>? Picked;
    public event Action<SystemPart>? OpenRequested;
    /// <summary>設定のウィンドウを開く（ベント・サボタージュ・タスク。null なら、何も選ばない）</summary>
    public event Action<MapSystem?>? SettingsRequested;

    public SystemTree()
    {
        Children.Add(tree);
        tree.Selected += k => { if (k != null && rows.TryGetValue(k, out var r)) Picked?.Invoke(r.System, r.Part); };
        tree.Activated += k =>
        {
            if (!rows.TryGetValue(k, out var r)) return;
            if (r.Part is { Building: not null } part) OpenRequested?.Invoke(part);
            else if (r.Part == null && HasSettings(r.System.Kind)) SettingsRequested?.Invoke(r.System);
        };
    }

    /// <summary>「ベント・サボタージュ・タスク」のウィンドウで決める種類</summary>
    public static bool HasSettings(string kind) => kind is MapSystems.Sabotage or MapSystems.Vents or MapSystems.Task;

    /// <summary>選んでいる物</summary>
    public (MapSystem System, SystemPart? Part)? Current => tree.Current is { } k && rows.TryGetValue(k, out var r) ? r : null;
    public void Clear() => tree.Select(null);

    static string KeyOf(MapSystem s, int part) => $"{s.Key}#{part}";

    public void Show(MapProject? p, IReadOnlyList<BuiltDoor> doors)
    {
        var keep = tree.Current;
        rows.Clear();
        if (p == null) { tree.Show([], null); return; }
        var all = MapSystems.Of(p, doors).ToLookup(s => s.Kind);
        tree.Show(MapSystems.Kinds.Where(k => all[k].Any() || HasSettings(k)).Select(kind => new SortNode
        {
            Key = kind + "/", Label = MapSystems.KindName(kind),
            Add = HasSettings(kind) ? _ => SettingsRequested?.Invoke(null) : null, AddTip = HasSettings(kind) ? UiText.T("devices.menu") : null,
            Children = all[kind].Select(s => Row(p, s)).ToList(),
        }).ToList(), keep);
    }

    SortNode Row(MapProject p, MapSystem s)
    {
        rows[s.Key] = (s, null);
        return new SortNode
        {
            Key = s.Key, Label = s.Name, Icon = IconOf(p, s), IsRow = true, Menu = HasSettings(s.Kind) ? Menu("devices.menu", () => SettingsRequested?.Invoke(s)) : null,
            Children = s.Parts.Select((part, i) =>
            {
                rows[KeyOf(s, i)] = (s, part);
                return new SortNode
                {
                    Key = KeyOf(s, i), Label = part.Label, Sub = s.Building == null ? HostName(p, part) : null,
                    Menu = part.Building == null ? null : Menu("HierarchyPanel.BuildingMenu.9", () => OpenRequested?.Invoke(part)),
                };
            }).ToList(),
        };
    }

    public static string HostName(MapProject p, SystemPart part) => part.Building == null ? UiText.T("object.outdoor") : Named.BuildingLabel(p, part.Building);

    static ContextMenu Menu(string key, Action run)
    {
        var item = new MenuItem { Header = UiText.T(key) };
        item.Click += (_, _) => run();
        return new ContextMenu { Items = { item } };
    }

    static string IconOf(MapProject p, MapSystem s) => s.Kind switch
    {
        MapSystems.Decontamination or MapSystems.Maze or MapSystems.Sight => Icons.ModeRegion, MapSystems.Sensor or MapSystems.DoorSabotage => Icons.Door, MapSystems.Sabotage => Icons.Alert,
        MapSystems.Vents => Icons.Vent, MapSystems.Device => Icons.Screen, MapSystems.Task => Icons.Check,
        _ => MapTree.TransportIcon(p.Map.Transports!.First(t => t.Id == s.Id).Kind),
    };
}
