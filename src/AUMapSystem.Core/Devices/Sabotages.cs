namespace AUMapSystem.Core;

/// <summary>マップで起こせるサボタージュ 1 つ。同じ種類は 1 つだけ</summary>
public sealed record SabotageSpec
{
    /// <summary>種類。reactor・oxygen・lights・comms・seismic・heli</summary>
    [Choices("reactor", "oxygen", "lights", "comms", "seismic", "heli")]
    public string Kind { get; init; } = "";
    /// <summary>復旧までの制限時間（秒）。書かなければ reactor と oxygen は 30、seismic は 60、heli は 90。lights と comms には無い</summary>
    public double? Seconds { get; init; }
    /// <summary>復旧方法。comms だけ選べる（radio = 周波数を合わせる（既定）、code = 2 か所で番号を入れる）。ほかは書かない</summary>
    public string? Fix { get; init; }
    /// <summary>復旧のミニゲーム（アセット。節は minigames）。書かなければ復旧方法の物</summary>
    public string? Minigame { get; init; }
    /// <summary>ミニマップのボタンの位置（ワールド座標。書かなければ、復旧するコンソールの部屋）</summary>
    public WorldPoint? ButtonAt { get; init; }
}

/// <summary>
/// 復旧方法: ゲームのどの船（Map・MapId）の、どの復旧のタスク（Task。ShipStatus.SpecialTasks）を使うか。
/// Exact なら、コンソールはちょうど Consoles 個。でなければ Consoles 個以上
/// </summary>
public sealed record SabotageFix(string Id, string Map, int MapId, string Task, string MinigameClass, int Consoles, bool Exact);

/// <summary>サボタージュの種類（ゲームにある物）。System は ShipStatus.Systems のキー、Seconds は制限時間の既定（無ければ null）</summary>
public sealed record SabotageKind(string Id, string System, string TaskType, double? Seconds, params SabotageFix[] Fixes)
{
    public const string Reactor = "reactor", Oxygen = "oxygen", Lights = "lights", Comms = "comms", Seismic = "seismic", Heli = "heli";
    /// <summary>通信妨害の復旧方法: 周波数を合わせる・2 か所で番号を入れる</summary>
    public const string Radio = "radio", Code = "code";

    public static readonly SabotageKind[] All =
    {
        new(Reactor, "Reactor", "ResetReactor", 30, new SabotageFix("hands", "Skeld", 0, "ResetReactorTask", "ReactorMinigame", 2, true)),
        new(Oxygen, "LifeSupp", "RestoreOxy", 30, new SabotageFix("keypad", "Skeld", 0, "NoOxyTask", "KeypadGame", 2, true)),
        new(Lights, "Electrical", "FixLights", null, new SabotageFix("switches", "Skeld", 0, "FixLightsTask", "SwitchMinigame", 1, false)),
        new(Comms, "Comms", "FixComms", null, new SabotageFix(Radio, "Skeld", 0, "FixComms", "TuneRadioMinigame", 1, false),
            new SabotageFix(Code, "Mira", 1, "FixHQComms", "AuthGame", 2, true)),
        new(Seismic, "Laboratory", "ResetSeismic", 60, new SabotageFix("hands", "Polus", 2, "SeismicTask", "ReactorMinigame", 2, true)),
        new(Heli, "HeliSabotage", "StopCharles", 90, new SabotageFix("code", "Airship", 4, "HeliCharlesTask", "AirshipAuthGame", 2, true)),
    };

    public static SabotageKind? Of(string? id) => All.FirstOrDefault(k => k.Id == id);
    /// <summary>復旧のタスクの種類から（復旧のタスクでなければ null）</summary>
    public static SabotageKind? OfTask(string taskType) => All.FirstOrDefault(k => k.TaskType == taskType);
    /// <summary>設定の復旧方法（知らない名前なら、最初の方法）</summary>
    public SabotageFix FixOf(string? id) => Fixes.FirstOrDefault(f => f.Id == id) ?? Fixes[0];

    /// <summary>ミニマップのボタンの記号の線（SVG のパスの書き方。0〜24）</summary>
    public static string Icon(string kind) => kind switch
    {
        Reactor => "M12 4 L20 19 L4 19 Z M12 9 L12 14 M12 16.4 L12 16.6",
        Oxygen => "M9 8 A4 4 0 1 0 9 16 A4 4 0 1 0 9 8 M15 13 Q19 11 19 14 L15 19 L20 19",
        Lights => "M13.5 3 L6 13.5 L11 13.5 L9.5 21 L18 10 L12.5 10 Z",
        Comms => "M4.5 10 Q12 3.5 19.5 10 M7.5 13.5 Q12 9.5 16.5 13.5 M12 18 L12 18.2",
        Seismic => "M3 12 L7 12 L9.5 5 L14 19 L16.5 12 L21 12",
        _ => "M4 7 L20 7 M12 7 L12 10 M7 10 L15 10 Q19 11 19 15 L10 15 Q7 14 7 10 Z M7 18 L18 18",
    };

    /// <summary>画面に出す名前</summary>
    public string Name => UiText.T("sabotage." + Id);
    public static string FixName(string kind, string fix) => UiText.T($"sabotage.fix.{kind}.{fix}");
}
