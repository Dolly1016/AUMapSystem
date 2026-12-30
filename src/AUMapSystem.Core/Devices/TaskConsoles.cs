using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// コンソール 1 つが受け付けるタスク。アセットの既定に、置いたオブジェクトの設定を重ねた物。
/// Steps は段階を限って受け付けるタスク（validTasks）、Room は部屋の種類（領域の形を調べないと決まらなければ null）
/// </summary>
public sealed record ConsoleUse(IReadOnlyList<string> TaskTypes, IReadOnlyList<ValidTaskSpec> Steps, int Number, string? Room = null)
{
    /// <summary>ベントは、ベントの掃除のコンソールになる</summary>
    public static readonly ConsoleUse Vent = new([GameTypes.VentCleaning], [], 0);

    /// <summary>オブジェクトのコンソールの設定。コンソールでなければ null</summary>
    public static ConsoleUse? Of(MapProject project, PlacedObject o)
    {
        if (o.Console is not { } c) return null;
        var usual = project.AssetType(AssetKind.Object.Section, o.Object)?.Def["console"] as JsonObject;
        return new(c.TaskTypes ?? (usual?["taskTypes"] as JsonArray)?.Select(x => (string)x!).ToList() ?? [],
            c.ValidTasks ?? (usual?["validTasks"] as JsonArray)?.Select(Step).ToList() ?? [],
            c.ConsoleId ?? (int?)usual?["consoleId"]?.Number() ?? 0);
    }

    static ValidTaskSpec Step(JsonNode? n) => new() { TaskType = (string)n!["taskType"]!, Steps = [(int)n["steps"]![0].Number()!.Value, (int)n["steps"]![1].Number()!.Value] };

    /// <summary>マップのコンソールとベントのすべて</summary>
    public static List<ConsoleUse> All(MapProject project) =>
        ObjectHost.All(project).SelectMany(h => h.Objects.Select(o => o.Device == Devices.Vent ? Vent : Of(project, o) is { } use ? use with { Room = RoomOf(project, h, o.Console!) } : null)).OfType<ConsoleUse>().ToList();

    /// <summary>領域の形を調べなくても分かる部屋の種類: 書いてある部屋か、屋外か、領域が 1 つだけの建物の部屋</summary>
    static string? RoomOf(MapProject project, ObjectHost host, ConsoleSpec console)
    {
        if (console.Room != null) return Named.Room(project, console.Room)?.SystemType;
        if (host.IsOutdoor) return ObjectHost.OutdoorRoom;
        var inside = host.Loaded!.Building.Interior;
        if (inside?.Partitions is { Count: > 0 } || inside?.Regions?.Items is { Count: > 0 }) return null;
        return inside?.Regions?.Default?.Room.Value is { } room ? Named.Room(project, room)?.SystemType : null;
    }

    /// <summary>この種類のタスクが書いてあるか（段階は問わない）</summary>
    public bool Mentions(string type) => TaskTypes.Contains(type) || Steps.Any(s => s.TaskType == type);
    public bool TakesType(string type) => TaskTypes.Contains(type);
    public bool TakesStep(string type, int step) => Steps.Any(s => Fits(s, type, step));
    /// <summary>始めに書いた段階が合うか（ゲームが、始めの 1 つしか見ないタスクがある）</summary>
    public bool FirstStepIs(string type, int step) => Steps.Count > 0 && Fits(Steps[0], type, step);
    static bool Fits(ValidTaskSpec s, string type, int step) => s.TaskType == type && s.Steps.ElementAtOrDefault(0) <= step && step <= s.Steps.ElementAtOrDefault(1);
}

/// <summary>コンソールの書き方の、どれをゲームが見るか。Id は文章のキー（taskConsole.*）</summary>
public sealed record ConsoleMatch(string Id, Func<ConsoleUse, string, int, bool> Takes)
{
    /// <summary>種類（taskTypes）だけ</summary>
    public static readonly ConsoleMatch Type = new("type", (c, type, _) => c.TakesType(type));
    /// <summary>段階（validTasks）だけ</summary>
    public static readonly ConsoleMatch Step = new("step", (c, type, step) => c.TakesStep(type, step));
    /// <summary>始めに書いた段階だけ</summary>
    public static readonly ConsoleMatch FirstStep = new("firstStep", (c, type, step) => c.FirstStepIs(type, step));
    /// <summary>種類でも段階でもよい</summary>
    public static readonly ConsoleMatch Either = new("either", (c, type, step) => c.TakesType(type) || c.TakesStep(type, step));
}

/// <summary>タスクが、ある段階で必要とするコンソール。First〜Last は番号（null なら問わない）、Room は部屋の種類（null なら問わない）</summary>
public sealed record ConsoleNeed(int Step, ConsoleMatch Match, int? First = null, int? Last = null, string? Room = null)
{
    public bool Accepts(ConsoleUse c, string type) =>
        Match.Takes(c, type, Step) && (First == null || First <= c.Number && c.Number <= Last) && (Room == null || c.Room == null || c.Room == Room);

    /// <summary>画面に出す、必要なコンソールの説明</summary>
    public string Describe(MapDocument map)
    {
        var parts = new List<string> { UiText.T("taskConsole." + Match.Id, new { step = Step }) };
        if (First != null) parts.Add(UiText.T("taskConsole.number", new { number = First == Last ? $"{First}" : $"{First}〜{Last}" }));
        if (Room != null) parts.Add(UiText.T("taskConsole.room", new { room = Named.SystemType(map, Room) }));
        return string.Join(UiText.T("taskConsole.join"), parts);
    }
}

/// <summary>
/// タスク 1 つと、必要なコンソール。ゲームは、コンソールを探す決まりをタスクの種類ごとに持つ（PlayerTask.ValidConsole と NormalPlayerTask.Initialize）。
/// 見つからないと、配られた人の地図が開かなくなるなど、試合の途中で止まる
/// </summary>
/// <param name="Type">配るときのタスクの種類（マップで付け直した種類）</param>
/// <param name="Class">ゲームのタスクのクラス</param>
/// <param name="Room">タスクの始めの部屋の種類（StartAt。決まらなければ null）</param>
public sealed record TaskNeeds(string Type, string? Class, int MaxStep, string? Room)
{
    /// <summary>ゲームのデータの、番号ごとに別のコンソールがある数: 棚の書類・トイレ・ブレーカー・タオル・水車</summary>
    const int Records = 9, Toilets = 4, Breakers = 7, Towels = 14, Valves = 3, TowelBasket = byte.MaxValue;

    /// <summary>クラスで決まりが変わるタスク</summary>
    static readonly Dictionary<string, Func<TaskNeeds, IEnumerable<ConsoleNeed>>> ByClass = new()
    {
        ["UploadDataTask"] = t => [new(0, ConsoleMatch.Step, Room: t.Room), new(1, ConsoleMatch.Type)],
        ["AirshipUploadTask"] = t => [new(0, ConsoleMatch.Step, Room: t.Room), new(1, ConsoleMatch.Type)],
        ["DivertPowerTask"] = _ => [new(0, ConsoleMatch.Type), new(1, ConsoleMatch.Step)],
        ["WeatherNodeTask"] = _ => [new(0, ConsoleMatch.Type), new(1, ConsoleMatch.Step)],
        ["TowelTask"] = _ => [.. Numbered(Towels), Number(TowelBasket)],
        ["WaterWayTask"] = _ => Numbered(Valves),
    };

    /// <summary>種類で決まりが変わるタスク</summary>
    static readonly Dictionary<string, Func<TaskNeeds, IEnumerable<ConsoleNeed>>> ByType = new()
    {
        ["EmptyGarbage"] = t => t.Steps(ConsoleMatch.Step).Select(n => n.Step == 0 ? n with { Room = t.Room } : n),
        // 1 段階につき、入れる所と出す所の 2 か所を使う（1 段階だけのタスクは 1 か所）
        ["FuelEngines"] = t => t.Refuel(),
        ["ExtractFuel"] = t => t.Refuel(),
        ["ReplaceParts"] = t => t.Steps(ConsoleMatch.FirstStep),
        ["CollectSamples"] = t => t.Steps(ConsoleMatch.FirstStep),
        ["HelpCritter"] = t => t.Steps(ConsoleMatch.FirstStep),
        ["CrankGenerator"] = _ => [new(0, ConsoleMatch.Type)],
        ["CollectShells"] = _ => [new(0, ConsoleMatch.Type)],
        [GameTypes.FixWiring] = _ => [new(0, ConsoleMatch.Type)],
        [GameTypes.VentCleaning] = _ => [new(0, ConsoleMatch.Type)],
        ["AlignEngineOutput"] = _ => [Number(0), Number(1) with { Step = 1 }],
        ["StartFans"] = _ => [new(0, ConsoleMatch.Either), new(1, ConsoleMatch.Either, 1, 1)],
        ["RecordTemperature"] = t => [new(0, ConsoleMatch.Type, Room: t.Room)],
        ["CatchFish"] = t => [new(0, ConsoleMatch.Either, Room: t.Room), new(1, ConsoleMatch.Step)],
        ["RoastMarshmallow"] = _ => [new(0, ConsoleMatch.Type, 1, byte.MaxValue), Number(0) with { Step = 1 }],
        ["SortRecords"] = _ => Numbered(Records),
        ["CleanToilet"] = _ => Numbered(Toilets),
        ["ResetBreakers"] = _ => Numbered(Breakers),
    };

    static ConsoleNeed Number(int n) => new(0, ConsoleMatch.Type, n, n);
    static IEnumerable<ConsoleNeed> Numbered(int count) => Enumerable.Range(0, count).Select(Number);
    IEnumerable<ConsoleNeed> Steps(ConsoleMatch match) => Enumerable.Range(0, MaxStep).Select(k => new ConsoleNeed(k, match));
    IEnumerable<ConsoleNeed> Refuel() => Enumerable.Range(0, MaxStep == 1 ? 1 : MaxStep * 2).Select(k => new ConsoleNeed(k, ConsoleMatch.Step));

    public IEnumerable<ConsoleNeed> Needs =>
        (Class != null && ByClass.TryGetValue(Class, out var c) ? c : ByType.GetValueOrDefault(Type))?.Invoke(this) ?? Steps(ConsoleMatch.Either);

    /// <summary>別々のコンソールが必要な数（配線とベントの掃除は、段階の数だけ選ぶ）</summary>
    public int Count => Type is GameTypes.FixWiring or GameTypes.VentCleaning ? MaxStep : 1;

    /// <summary>満たすコンソールが無い物。番号だけが違う物は、続きの番号を 1 つにまとめる</summary>
    public List<ConsoleNeed> Missing(IReadOnlyList<ConsoleUse> consoles)
    {
        var outp = new List<ConsoleNeed>();
        foreach (var need in Needs.Where(n => !consoles.Any(c => n.Accepts(c, Type))))
            if (outp.Count > 0 && outp[^1] is { Last: { } last } before && need.First == last + 1 && before with { First = need.First, Last = need.Last } == need) outp[^1] = before with { Last = need.Last };
            else outp.Add(need);
        return outp;
    }

    /// <summary>
    /// マップのタスク 1 つの、必要なコンソール。アセットの無い・データの足りないタスクは null（ほかの検査で知らせている）。
    /// 部屋を書いていないタスクは、始めの段階を受け付けるコンソールの部屋から始まる
    /// </summary>
    public static TaskNeeds? Of(MapProject project, TaskRef task, IReadOnlyList<ConsoleUse> consoles)
    {
        if (project.AssetType(AssetKind.Task.Section, task.Task)?.Def is not { } def || (task.TaskType ?? (string?)def["taskType"]) is not { } type) return null;
        var needs = new TaskNeeds(type, (string?)def["class"], Math.Max(1, (int?)def["maxStep"]?.Number() ?? 1), task.StartAt);
        return task.StartAt != null || needs.Needs.FirstOrDefault() is not { } first ? needs : needs with { Room = consoles.FirstOrDefault(c => first.Accepts(c, type))?.Room };
    }
}
