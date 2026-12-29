using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;

namespace AUMapSystem.Editor;

/// <summary>「ベント・サボタージュ・タスク」のウィンドウの右: 選んだ物の設定。何も選んでいなければ、ベントのタイプ</summary>
public sealed class DevicesPanel : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    readonly PropertySheet sheet = new(120) { Margin = new Thickness(10, 8) };
    readonly DevicesEdit edit;
    DeviceSelection? selected;

    /// <summary>別の物を選ぶ</summary>
    public event Action<DeviceSelection?>? Picked;

    public DevicesPanel(DevicesEdit edit)
    {
        this.edit = edit;
        (Content, Width, Background) = (sheet, 320, AppTheme.Panel);
        edit.Changed += Refresh;
        Refresh();
    }

    static string T(string key) => UiText.T(key);
    static string N(double v) => PropertySheet.N(v);
    string Label(ObjectRef r) => Named.ObjectLabel(edit.Project, r);
    /// <summary>断られたら、欄を今の値に戻す</summary>
    void Do(bool done) { if (!done) Refresh(); }

    public void Show(DeviceSelection? s) { selected = s; Refresh(); }

    public void Refresh()
    {
        sheet.Clear();
        if (selected?.Exists(edit) == true) selected.Show(this);
        else
        {
            sheet.Title(T("devices.title"));
            VentStyle();
        }
        sheet.Refocus();
    }

    void VentStyle()
    {
        sheet.Section(T("devices.map"));
        sheet.Choice(T("vent.style"), VentStyles.All.Select(s => T("vent.style." + s)).ToList(), Array.IndexOf(VentStyles.All, VentStyles.Of(edit.Project.Map)), i => Do(edit.SetVentStyle(VentStyles.All[i])));
    }

    internal void ShowLink(DeviceSelection.Link link)
    {
        sheet.Title(T("vent.link.title"));
        sheet.Row(T("device.vent"), Label(link.From));
        sheet.Row(T("device.vent"), Label(link.To));
        sheet.Button(T("vent.unlink.label"), () => link.Remove(edit));
    }

    internal void ShowVent(ObjectRef vent)
    {
        var v = edit.Vents.First(x => x.Ref.Is(vent));
        sheet.Title(Label(v.Ref), T("device.vent"));
        var next = edit.Links.Where(l => l.From.Is(v.Ref) || l.To.Is(v.Ref)).Select(l => l.From.Is(v.Ref) ? l.To : l.From).ToList();
        sheet.Section(UiText.T("vent.links", new { n = next.Count, max = Devices.MaxVentLinks }));
        foreach (var r in next) sheet.Buttons((UiText.T("vent.unlink.from", new { name = Label(r) }), () => edit.Unlink(v.Ref, r), true, null));
        var others = edit.Vents.Where(x => !x.Ref.Is(v.Ref) && !next.Any(r => r.Is(x.Ref))).ToList();
        if (next.Count < Devices.MaxVentLinks && others.Count > 0)
            sheet.Choice(T("vent.link.add"), others.Select(x => Label(x.Ref)).Prepend("").ToList(), 0, i => { if (i > 0) Do(edit.Link(v.Ref, others[i - 1].Ref)); });
        VentStyle();
    }

    internal void ShowSabotage(string id)
    {
        if (SabotageKind.Of(id) is not { } kind) { sheet.Title(id); return; }
        var s = edit.Sabotage(id)!;
        var fix = kind.FixOf(s.Fix);
        sheet.Title(kind.Name, T("sabotage.title"));
        sheet.Section(T("sabotage.section"));
        if (kind.Fixes.Length > 1)
            sheet.Choice(T("sabotage.fix"), kind.Fixes.Select(f => SabotageKind.FixName(kind.Id, f.Id)).ToList(), Array.IndexOf(kind.Fixes, fix), i => Do(edit.SetSabotage(kind.Id, ("fix", i == 0 ? null : kind.Fixes[i].Id))));
        else sheet.Row(T("sabotage.fix"), SabotageKind.FixName(kind.Id, fix.Id));
        if (kind.Seconds is { } usual) sheet.NumberField(T("sabotage.seconds"), s.Seconds, N(usual), v => Do(edit.SetSabotage(kind.Id, ("seconds", v))));
        sheet.AssetField(T("task.minigame"), s.Minigame, T("task.minigame.own"), AssetPurpose.MinigameType, edit.Project, r => Do(edit.SetSabotage(kind.Id, ("minigame", r))));
        Consoles(kind.TaskType, UiText.T(fix.Exact ? "sabotage.count.exact" : "sabotage.count.least", new { n = fix.Consoles }));
        if (s.ButtonAt != null) sheet.Button(T("sabotage.button.reset"), () => Do(edit.SetSabotage(kind.Id, ("buttonAt", null))));
        sheet.Button(T("sabotage.remove"), () => edit.RemoveSabotage(kind.Id));
    }

    void Consoles(string? type, string? need)
    {
        var consoles = edit.Consoles(type);
        sheet.Section(UiText.T("devices.consoles", new { n = consoles.Count }));
        if (need != null) sheet.Row(T("devices.consoles.need"), need);
        foreach (var c in consoles) sheet.Note(c.Name);
    }

    internal void ShowTask(DeviceSelection.Task at)
    {
        var all = edit.Tasks(at.List);
        var t = all[at.Index];
        void Set(TaskRef next, string label = "task.set") => Do(edit.SetTasks(label, at.List, all.Select((x, i) => i == at.Index ? next : x)));
        sheet.Title(AssetCatalog.Label(edit.Project, t.Task), T("task.list." + at.List));
        // 表を替えると、表の最後に移る
        sheet.Choice(T("asset.task.length"), DevicesEdit.TaskLists.Select(l => T("task.list." + l)).ToList(), Array.IndexOf(DevicesEdit.TaskLists, at.List), i => Move(at, t, DevicesEdit.TaskLists[i]));
        var types = GameTypes.SystemTypes.Concat(edit.Project.Map.Definition?.SystemTypes?.Select(x => x.Name) ?? []).ToHashSet();
        var rooms = (edit.Project.Map.Rooms ?? new()).Where(r => r.SystemType is { } st && types.Contains(st)).ToList();
        sheet.Choice(T("task.startAt"), rooms.Select(r => r.DisplayName).Prepend(T("task.startAt.auto")).ToList(), t.StartAt == null ? 0 : rooms.FindIndex(r => r.SystemType == t.StartAt) is var k and >= 0 ? k + 1 : -1,
            i => Set(t with { StartAt = i == 0 ? null : rooms[i - 1].SystemType }));
        sheet.AssetField(T("task.minigame"), t.Minigame, T("task.minigame.own"), AssetPurpose.MinigameType, edit.Project, r => Set(t with { Minigame = r }));
        // 種類を付け直すと、同じタスクを別のコンソールで使える。ゲームが種類を見て進めるタスクは変えられない
        var own = (string?)edit.Project.AssetType("tasks", t.Task)?.Def["taskType"];
        var custom = (edit.Project.Map.Definition?.TaskTypes ?? new()).Select(x => x.Name).ToList();
        if (own != null && !GameTypes.FixedTaskTypes.Contains(own) && custom.Count > 0)
            sheet.Choice(T("task.type"), custom.Prepend(UiText.T("task.type.own", new { type = own })).ToList(), t.TaskType == null ? 0 : custom.IndexOf(t.TaskType) is var c and >= 0 ? c + 1 : -1, i => Set(t with { TaskType = i == 0 ? null : custom[i - 1] }));
        Consoles(edit.TypeOf(t), null);
        sheet.Button(T("task.remove"), () => at.Remove(edit));
    }

    void Move(DeviceSelection.Task at, TaskRef t, string to)
    {
        if (to == at.List) return;
        List<TaskRef> from = edit.Tasks(at.List).Where((_, i) => i != at.Index).ToList(), next = [.. edit.Tasks(to), t];
        var moved = new DeviceSelection.Task(to, next.Count - 1);
        if (edit.Apply(T("task.move"), Ops.Op("map.set", ("set", Ops.Of(("tasks", Ops.Of((at.List, from.Count == 0 ? null : Ops.Value(from)), (to, Ops.Value(next)))))))) == null) Refresh();
        else Picked?.Invoke(moved);
    }
}
