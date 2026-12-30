namespace AUMapSystem.Core;

/// <summary>タスクの表と、タスクに必要なコンソールの検査</summary>
public static class TaskValidator
{
    internal static void Validate(FileCheck c)
    {
        var p = c.Project;
        var consoles = ConsoleUse.All(p);
        (List<TaskRef>? List, string Key)[] lists = [(p.Map.Tasks?.Common, "common"), (p.Map.Tasks?.Long, "long"), (p.Map.Tasks?.Short, "short")];
        var seen = new HashSet<string>();
        foreach (var (list, key) in lists)
            foreach (var (i, t) in (list ?? new()).Index())
            {
                string ptr = $"/tasks/{key}/{i}";
                c.Asset(t.Task, AssetKind.Task.Section, ptr);
                c.Asset(t.Minigame, MinigameInfo.Section, ptr);
                c.TaskType(t.TaskType, ptr);
                if (t.TaskType != null && p.AssetType(AssetKind.Task.Section, t.Task)?.Def["taskType"]?.ToString() is { } original && original != t.TaskType && GameTypes.FixedTaskTypes.Contains(original))
                    c.Add(DiagnosticCode.TaskTypeFixed, ptr, new { task = AssetCatalog.Label(p, t.Task), taskType = t.TaskType, original });
                if (!seen.Add(Names.Normalize(t.Task) + "|" + t.TaskType)) c.Add(DiagnosticCode.TaskDuplicate, ptr, new { task = AssetCatalog.Label(p, t.Task) });
                if (t.StartAt != null && !GameTypes.SystemTypes.Contains(t.StartAt) && p.Map.Definition?.SystemTypes?.Any(x => x.Name == t.StartAt) != true)
                    c.Add(DiagnosticCode.TaskStartAtUnknown, ptr, new { task = AssetCatalog.Label(p, t.Task), startAt = t.StartAt });
                Consoles(c, t, consoles, ptr);
            }
        if (seen.Count == 0) return;
        Unused(c, lists.SelectMany(x => x.List ?? []));
        // タスクを使うマップなのに、1 つも無い種類
        foreach (var (list, key) in lists)
            if (list is not { Count: > 0 }) c.Add(DiagnosticCode.TaskListEmpty, "/tasks", new { list = UiText.T("task.list." + key) });
    }

    /// <summary>タスクに必要なコンソールがそろっているか</summary>
    static void Consoles(FileCheck c, TaskRef task, List<ConsoleUse> consoles, string pointer)
    {
        if (TaskNeeds.Of(c.Project, task, consoles) is not { } needs) return;
        int have = consoles.Count(x => x.Mentions(needs.Type));
        if (have == 0) c.Add(DiagnosticCode.TaskNoConsole, pointer, new { task = AssetCatalog.Label(c.Project, task.Task), taskType = needs.Type });
        else if (needs.Missing(consoles) is { Count: > 0 } missing) Mismatch(c.Log, c.Project, c.File, task, needs, missing, pointer);
        else if (have < needs.Count) c.Add(DiagnosticCode.TaskTooFewConsoles, pointer, new { task = AssetCatalog.Label(c.Project, task.Task), taskType = needs.Type, need = needs.Count, have });
    }

    /// <summary>
    /// 領域の形から部屋が決まった後の検査（built）。形を調べる前の検査（Validate）では分からなかった、部屋の合わない物だけを知らせる
    /// </summary>
    public static void Rooms(MapProject project, TaskRef task, IReadOnlyList<ConsoleUse> built, DiagnosticLog log, string file, string pointer)
    {
        var before = ConsoleUse.All(project);
        if (TaskNeeds.Of(project, task, built) is not { } needs || !built.Any(x => x.Mentions(needs.Type)) || TaskNeeds.Of(project, task, before)!.Missing(before).Count > 0) return;
        if (needs.Missing(built) is { Count: > 0 } missing) Mismatch(log, project, file, task, needs, missing, pointer);
    }

    static void Mismatch(DiagnosticLog log, MapProject project, string file, TaskRef task, TaskNeeds needs, List<ConsoleNeed> missing, string pointer)
    {
        foreach (var need in missing) log.Add(DiagnosticCode.TaskConsoleMismatch, file, pointer, new { task = AssetCatalog.Label(project, task.Task), taskType = needs.Type, need = need.Describe(project.Map) });
    }

    /// <summary>置いてあるのに、受け付けるタスクがマップに 1 つも無いコンソール（サボタージュの復旧に使う物は除く）</summary>
    static void Unused(FileCheck c, IEnumerable<TaskRef> tasks)
    {
        var given = tasks.Select(t => TaskNeeds.Of(c.Project, t, [])?.Type).OfType<string>().ToHashSet();
        foreach (var host in ObjectHost.All(c.Project))
            foreach (var o in host.Objects)
            {
                if (ConsoleUse.Of(c.Project, o) is not { } use) continue;
                var types = use.TaskTypes.Concat(use.Steps.Select(s => s.TaskType)).Distinct().ToList();
                if (types.Count > 0 && !types.Any(t => given.Contains(t) || SabotageKind.OfTask(t) != null))
                    c.For(host.File).Add(DiagnosticCode.ConsoleTaskUnused, host.Pointer(o) + "/console", new { name = Named.ObjectLabel(c.Project, o), tasks = string.Join("・", types) });
            }
    }
}
