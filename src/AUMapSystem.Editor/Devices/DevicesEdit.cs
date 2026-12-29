using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Operations;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>コンソールとして使えるオブジェクト 1 つと、受け付けるタスクの種類</summary>
public sealed record PlacedConsole(string Name, WorldPoint At, IReadOnlyList<string> TaskTypes);

/// <summary>ベントのタイプとつながり・サボタージュ・タスクの、まだ保存していない編集。ベントとコンソールを置くのは、建物エディタと、主な画面（屋外）</summary>
public sealed class DevicesEdit(MapProject project) : PendingEdit("devices", project)
{
    public static readonly string[] TaskLists = ["common", "long", "short"];

    MapDocument Map => Project.Map;

    protected override bool Adds(string op) => false;

    // ---------------------------------------------------------------- 今の中身

    public IReadOnlyList<PlacedVent> Vents => Devices.Vents(Project).ToList();
    public IReadOnlyList<VentLink> Links => Map.Vents?.Links ?? new();
    public IReadOnlyList<SabotageSpec> Sabotages => Map.Sabotages ?? new();
    public SabotageSpec? Sabotage(string kind) => Sabotages.FirstOrDefault(s => s.Kind == kind);
    public IReadOnlyList<TaskRef> Tasks(string list) => (list switch { "common" => Map.Tasks?.Common, "long" => Map.Tasks?.Long, _ => Map.Tasks?.Short }) ?? new();
    /// <summary>タスクの種類（付け直していなければ、アセットの種類）</summary>
    public string? TypeOf(TaskRef t) => t.TaskType ?? (string?)Project.AssetType("tasks", t.Task)?.Def["taskType"];

    /// <summary>タスクの種類 type を受け付けるコンソール</summary>
    public IReadOnlyList<PlacedConsole> Consoles(string? type)
    {
        if (type == null) return [];
        var outp = new List<PlacedConsole>();
        foreach (var host in ObjectHost.All(Project))
            foreach (var o in host.Objects)
            {
                if (o.Console is not { } c) continue;
                var usual = ObjectInfo.Of(Project, o)?.Def["console"] as JsonObject;
                var types = (c.TaskTypes ?? (usual?["taskTypes"] as JsonArray)?.Select(x => (string)x!) ?? []).Concat(c.ValidTasks?.Select(v => v.TaskType) ?? (usual?["validTasks"] as JsonArray)?.Select(x => (string)x!["taskType"]!) ?? []).Distinct().ToList();
                if (types.Contains(type)) outp.Add(new PlacedConsole($"{host.Name} {Named.ObjectLabel(Project, o)}", o.At.Place(host.Origin), types));
            }
        return outp;
    }

    // ---------------------------------------------------------------- 操作

    static JsonNode Ref(ObjectRef r) => Value(r)!;
    bool Do(string label, JsonObject op) => Apply(UiText.T(label), op) != null;

    public bool SetVentStyle(string style) => Do("vent.style.label", Op("map.set", ("set", Of(("ventStyle", style == VentStyles.Skeld ? null : style)))));
    public bool Link(ObjectRef from, ObjectRef to) => Do("vent.link.label", Op("vent.link", ("from", Ref(from)), ("to", Ref(to))));
    public bool Unlink(ObjectRef from, ObjectRef to) => Do("vent.unlink.label", Op("vent.unlink", ("from", Ref(from)), ("to", Ref(to))));
    public bool SetSabotage(string kind, params (string, JsonNode?)[] set) => Do("sabotage.set.label", Op("sabotage.set", ("kind", kind), ("set", Of(set))));
    public bool RemoveSabotage(string kind) => Do("sabotage.remove", Op("sabotage.remove", ("kind", kind)));

    public bool SetTasks(string label, string list, IEnumerable<TaskRef> tasks)
    {
        var all = tasks.ToList();
        return Do(label, Op("map.set", ("set", Of(("tasks", Of((list, all.Count == 0 ? null : Value(all))))))));
    }

    // ---------------------------------------------------------------- 外部の変更

    /// <summary>重なりを見る単位: ベントのタイプ・つながり・サボタージュの種類ごと・タスクの表ごと</summary>
    static Dictionary<string, string> Parts(MapProject project)
    {
        var d = DeviceLayout.Of(project);
        var parts = new Dictionary<string, string> { ["style"] = VentStyles.Of(project.Map), ["links"] = ModelJson.Write(d.Vents?.Links ?? new()) };
        foreach (var s in d.Sabotages ?? new()) parts["sabotage/" + s.Kind] = ModelJson.Write(s);
        foreach (var (name, list) in new[] { ("common", d.Tasks?.Common), ("long", d.Tasks?.Long), ("short", d.Tasks?.Short) }) parts["tasks/" + name] = ModelJson.Write(list ?? new());
        return parts;
    }

    public override bool Conflicts(MapProject next)
    {
        var (start, mine, theirs) = (Parts(Origin), Parts(Settled), Parts(next));
        return start.Keys.Union(mine.Keys).Union(theirs.Keys).Any(k => start.GetValueOrDefault(k) != mine.GetValueOrDefault(k) && start.GetValueOrDefault(k) != theirs.GetValueOrDefault(k));
    }

    protected override JsonArray Restore(MapProject next) => new(Op("devices.replace", ("content", ModelJson.ToNode(DeviceLayout.Of(Origin)))));
    public override IReadOnlyList<string> WrittenFiles => [Origin.AumapFile];
    public override HeldEdit Held(MapProject external, IReadOnlyList<ChangeRecord> changes) => new("devices", Map.Id, UiText.T("devices.title"), Origin.AumapFile, Edits,
        ModelJson.ToNode(DeviceLayout.Of(Origin)), ModelJson.ToNode(DeviceLayout.Of(Settled)), ModelJson.ToNode(DeviceLayout.Of(external)), changes);
}
