using System.Text.Json.Nodes;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;

namespace AUMapSystem.Drawing;

/// <summary>ベントとサボタージュを、ゲーム用の出力（目録の vents・sabotages と、ミニマップの sabotageButtons）にする</summary>
public static class DeviceBuilder
{
    /// <summary>矢印どうしの間を、これより狭くしない（度）</summary>
    const double MinArrowAngle = 50;

    static double R4(double v) => Math.Round(v, 4);
    static JsonArray Pt(WorldPoint p) => new(R4(p.X), R4(p.Y));

    // ---------------------------------------------------------------- ベント

    /// <summary>
    /// 番号（id）は 0 から、建物の順・置いた順。left・right・center はつながるベントの番号（ゲームの Vent の 3 つの欄）、spread は左右の矢印を離す角度。
    /// ベントの掃除のタスクは、ベントをコンソールとして数えるので、consoles に足す
    /// </summary>
    /// <param name="outdoorZ">屋外の背面のオブジェクトの z（y = 0 のとき）</param>
    /// <param name="outdoor">屋外で歩ける所（建物を除く）</param>
    public static JsonObject? Vents(MapProject project, IReadOnlyDictionary<string, RoomBuildResult> rooms, double outdoorZ, NetTopologySuite.Geometries.Geometry outdoor, List<BuiltConsole> consoles, DiagnosticLog diags)
    {
        var vents = Devices.Vents(project).ToList();
        if (vents.Count == 0) return null;
        var links = project.Map.Vents?.Links ?? new();
        var items = new JsonArray();
        for (int i = 0; i < vents.Count; i++)
        {
            var v = vents[i];
            var shape = v.Host.IsOutdoor ? null : rooms.GetValueOrDefault(v.Host.Building!);
            var floor = v.Host.IsOutdoor ? outdoor : shape?.F;
            if (floor?.Buffer(1e-6).Contains(AUMapSystem.Geometry.Shapes.F.CreatePoint(new Coordinate(v.At.X, v.At.Y))) == false)
                diags.Add(v.Host.IsOutdoor ? DiagnosticCode.OutdoorVentUnreachable : DiagnosticCode.VentOutsideFloor, v.Host.File, v.Host.Pointer(v.Object) + "/at", new { vent = Named.ObjectLabel(project, v.Ref) });
            var room = ObjectsBuilder.RoomTypeAt(project, v.Host, shape, v.At.X, v.At.Y);
            var next = links.Where(l => l.From.Is(v.Ref) || l.To.Is(v.Ref)).Select(l => l.From.Is(v.Ref) ? l.To : l.From)
                .Select(r => vents.FindIndex(x => x.Ref.Is(r))).Where(k => k >= 0).Distinct().Take(Devices.MaxVentLinks).ToList();
            var (left, right, center, spread) = Arrows(v.At, next.Select(k => (k, vents[k].At)).ToList());
            consoles.Add(new BuiltConsole(v.Host, v.Object.Id, ConsoleUse.Vent with { Room = room ?? "Hallway" }, v.At));
            items.Add(new JsonObject
            {
                ["id"] = i, ["building"] = v.Host.Building, ["name"] = v.Object.Name ?? v.Object.Id, ["at"] = Pt(v.At),
                ["z"] = Math.Round((v.Host.IsOutdoor ? outdoorZ : (shape?.Output["z"]?.GetValue<double>() ?? MapLayout.ZBase) - ObjectsBuilder.BackOffset) + v.At.Y / 1e6, 7),
                ["room"] = room ?? "Hallway", ["left"] = left, ["right"] = right, ["center"] = center, ["spread"] = spread,
            });
        }
        return new JsonObject { ["style"] = VentStyles.Of(project.Map), ["items"] = items };
    }

    /// <summary>
    /// つながるベントを 3 つの欄に分ける。ゲームは矢印を相手のベントの方に出し、left と right があるときだけ、その間を spread だけ離せる。
    /// 3 つなら、向きの一番近い 2 つを left と right にする
    /// </summary>
    internal static (int? Left, int? Right, int? Center, double Spread) Arrows(WorldPoint at, IReadOnlyList<(int Id, WorldPoint At)> next)
    {
        if (next.Count < 2) return (null, next.Count == 1 ? next[0].Id : null, null, 0);
        double Angle(WorldPoint p) => Math.Atan2(p.Y - at.Y, p.X - at.X);
        static double Between(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 2 * Math.PI)) * 180 / Math.PI;
        var pairs = Enumerable.Range(0, next.Count).SelectMany(i => Enumerable.Range(i + 1, next.Count - i - 1).Select(j => (I: i, J: j))).ToList();
        var (a, b) = pairs.MinBy(p => Between(Angle(next[p.I].At), Angle(next[p.J].At)));
        if (next[a].At.X > next[b].At.X) (a, b) = (b, a);
        int? center = next.Count > 2 ? next[3 - a - b].Id : null;
        double between = Between(Angle(next[a].At), Angle(next[b].At)), spread = 0;
        if (between < MinArrowAngle)
        {
            // ゲームの決め方: 真ん中の向きとの角度の差（360 度の折り返しは見ない）が正なら +spread、負なら −spread だけ回す
            double middle = Angle(new WorldPoint((next[a].At.X + next[b].At.X) / 2, (next[a].At.Y + next[b].At.Y) / 2));
            bool left = Angle(next[a].At) - middle > 0, right = Angle(next[b].At) - middle > 0;
            if (left != right)
            {
                bool away = left == Math.IEEERemainder(Angle(next[a].At) - middle, 2 * Math.PI) > 0;
                spread = Math.Round((MinArrowAngle - between) / 2 * (away ? 1 : -1), 2);
            }
        }
        return (next[a].Id, next[b].Id, center, spread);
    }

    // ---------------------------------------------------------------- 調べる装置

    /// <summary>緊急ボタンがあるか、モニターとカメラが組になっているか。1 つずつ置けるように、操作ではなく生成のときに確かめる</summary>
    public static void CheckInvestigation(MapProject project, DiagnosticLog diags)
    {
        var placed = Devices.Placed(project).ToList();
        List<PlacedDevice> Of(string kind) => placed.Where(x => x.Object.Device == kind).ToList();
        if (Of(Devices.EmergencyButton).Count == 0) diags.Add(DiagnosticCode.EmergencyButtonMissing, Path.GetFileName(project.AumapPath), "/buildings");
        var (cameras, monitors) = (Of(Devices.Camera), Of(Devices.Monitor));
        foreach (var m in monitors)
            if (cameras.Count == 0) diags.Add(DiagnosticCode.MonitorNoCamera, m.File, m.Pointer, new { id = m.Object.Id });
            else if (m.Info.Screen == MonitorScreens.Grid && cameras.Count > MonitorScreens.GridCameras)
                diags.Add(DiagnosticCode.MonitorTooManyCameras, m.File, m.Pointer, new { id = m.Object.Id, n = cameras.Count, max = MonitorScreens.GridCameras });
        if (monitors.Count > 0) return;
        foreach (var c in cameras) diags.Add(DiagnosticCode.CameraNoMonitor, c.File, c.Pointer, new { id = c.Object.Id });
    }

    // ---------------------------------------------------------------- サボタージュ

    /// <summary>復旧するコンソールを数えて番号を付け、サボタージュの出力を作る。番号は、書いてあればその値、書いていなければ 0 から空いている物</summary>
    public static JsonArray? Sabotages(MapProject project, IReadOnlyList<BuiltConsole> consoles, DiagnosticLog diags, Dictionary<string, ObjectImage>? images = null)
    {
        var aumap = Path.GetFileName(project.AumapPath);
        var specs = project.Map.Sabotages ?? new();
        var outp = new JsonArray();
        for (int i = 0; i < specs.Count; i++)
        {
            if (SabotageKind.Of(specs[i].Kind) is not { } kind) continue;
            var fix = kind.FixOf(specs[i].Fix);
            var own = consoles.Where(c => c.TaskTypes.Contains(kind.TaskType)).ToList();
            if (fix.Exact ? own.Count != fix.Consoles : own.Count < fix.Consoles)
                diags.Add(DiagnosticCode.SabotageConsoleCount, aumap, $"/sabotages/{i}", new { sabotage = kind.Name, need = UiText.T(fix.Exact ? "sabotage.count.exact" : "sabotage.count.least", new { n = fix.Consoles }), have = own.Count });
            var used = own.Where(c => c.Number != null).Select(c => c.Number!.Value).ToHashSet();
            foreach (var c in own.Where(c => c.Number == null))
            {
                int n = Enumerable.Range(0, int.MaxValue).First(used.Add);
                c.Output!["consoleId"] = n;
            }
            var numbers = own.Select(c => (int)c.Output!["consoleId"]!).Order().ToList();
            if (!numbers.SequenceEqual(Enumerable.Range(0, own.Count))) diags.Add(DiagnosticCode.SabotageConsoleNumber, aumap, $"/sabotages/{i}", new { sabotage = kind.Name, numbers = string.Join(", ", numbers) });
            var o = new JsonObject
            {
                ["kind"] = kind.Id, ["system"] = kind.System, ["taskType"] = kind.TaskType, ["seconds"] = specs[i].Seconds ?? kind.Seconds,
                ["map"] = fix.Map, ["mapId"] = fix.MapId, ["task"] = fix.Task, ["fix"] = fix.Id, ["consoles"] = own.Count,
            };
            if (Minigame(project, specs[i].Minigame, images) is { } g) o["minigame"] = g;
            outp.Add(o);
        }
        // 復旧にしか使えないのに、そのサボタージュがマップに無いコンソール
        foreach (var c in consoles.Where(c => c.Output != null && c.TaskTypes.Count > 0 && c.Use.Steps.Count == 0 && c.TaskTypes.All(t => SabotageKind.OfTask(t) is { } k && specs.All(s => s.Kind != k.Id))))
            diags.Add(DiagnosticCode.SabotageConsoleUnused, c.Host.File, c.Pointer, new { id = c.Id, sabotage = string.Join("・", c.TaskTypes.Select(t => SabotageKind.OfTask(t)!.Name)) });
        return outp.Count > 0 ? outp : null;
    }

    /// <summary>
    /// ミニマップのボタンの位置（ワールド座標）。書いていなければ、最初の復旧のコンソールの部屋の、ドアのボタンの下
    /// （同じ部屋の 2 つ目からは、さらに右へ並べる）。屋外のコンソールしか無ければ、その場所。コンソールも無ければ null
    /// </summary>
    public static List<(SabotageKind Kind, WorldPoint? At, bool Default)> Buttons(MapProject project, IReadOnlyList<BuiltConsole> consoles, IReadOnlyList<RoomShape> rooms, IReadOnlySet<string> doorRooms, double mapScale)
    {
        const double Step = 0.42;   // ミニマップの単位
        var used = new Dictionary<string, int>();
        var outp = new List<(SabotageKind, WorldPoint?, bool)>();
        foreach (var s in project.Map.Sabotages ?? new())
        {
            if (SabotageKind.Of(s.Kind) is not { } kind) continue;
            if (s.ButtonAt is { } at) { outp.Add((kind, at, false)); continue; }
            var room = consoles.Where(c => c.TaskTypes.Contains(kind.TaskType)).Select(c => rooms.FirstOrDefault(r => r.Room.SystemType == c.Room)).FirstOrDefault(r => r != null);
            if (room == null)
            {
                // 部屋の無い所（屋外など）のコンソールなら、その場所
                outp.Add((kind, consoles.FirstOrDefault(c => c.Host.IsOutdoor && c.TaskTypes.Contains(kind.TaskType))?.At, true));
                continue;
            }
            int k = used[room.Room.Id] = used.GetValueOrDefault(room.Room.Id, doorRooms.Contains(room.Room.SystemType!) ? 0 : -1) + 1;
            outp.Add((kind, new WorldPoint(R4(room.DoorAt.X + k * Step * mapScale), room.DoorAt.Y), true));
        }
        return outp;
    }

    public static JsonArray ButtonOutput(IEnumerable<(SabotageKind Kind, WorldPoint? At, bool Default)> buttons) =>
        new(buttons.Where(b => b.At != null).Select(b => (JsonNode)new JsonObject { ["kind"] = b.Kind.Id, ["world"] = Pt(b.At!.Value) }).ToArray());

    // ---------------------------------------------------------------- ミニゲーム

    /// <summary>置き換えた画像の、出力のファイル名</summary>
    static string FileOf(MinigameInfo g, MinigameImage i) => ObjectsBuilder.OutputFile("minigame", g.Pack.Id, i.Inner);

    /// <summary>ミニゲームの出力: どのタスクの物か（source）か、プラグインの型（plugin）と、置き換える画像（スプライトの名前 → ファイル）。reference が無ければ null</summary>
    public static JsonObject? Minigame(MapProject project, string? reference, Dictionary<string, ObjectImage>? images = null)
    {
        if (MinigameInfo.Of(project, reference) is not { } g) return null;
        var o = new JsonObject { ["class"] = g.Class };
        if (g.Plugin) o["plugin"] = true;
        if (g.Source is { } s) o["source"] = s.DeepClone();
        if (g.Changed) o["images"] = new JsonObject(g.Images.Where(i => i.Replaced).Select(i => KeyValuePair.Create(i.Sprite, (JsonNode?)FileOf(g, i))));
        if (images != null)
            foreach (var i in g.Images.Where(i => i.Replaced)) images[FileOf(g, i)] = new ObjectImage(FileOf(g, i), i.Pack, i.Inner);
        return o;
    }
}
