using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;

namespace AUMapSystem.Drawing;

/// <summary>出力に写すオブジェクトの画像（出力のファイル名 → パックの中のファイル）</summary>
/// <param name="Part">前面マスクで分けた画像の、どちら側か（null なら、分けていない画像）</param>
public sealed record ObjectImage(string File, AssetPack Pack, string Inner, bool FlipX = false, FrontPart? Part = null)
{
    /// <summary>ゲームの画像か（出力には写さない）</summary>
    public bool IsGame => Pack.IsGame;
    /// <summary>ゲームの画像を前面マスクで分けるときの、マスクのファイル</summary>
    public string MaskFile => File[..^4] + "_mask.png";

    /// <summary>画像の中身（前面マスクで分けるなら分けた物、左右に反転するなら反転した物）</summary>
    public byte[]? Read()
    {
        if (Pack.Read(Inner) is not { } bytes || Part == null && !FlipX) return Pack.Read(Inner);
        var image = Png.Decode(bytes);
        if (Part != null) image = Part.Of(image);
        return Png.Encode(FlipX ? ImageTurns.Turn(image, RoomTurn.Flip(RoomTurn.Horizontal)!.Value) : image);
    }
}

/// <summary>出力に書いたコンソール 1 つ（タスクの検査に使う）</summary>
/// <remarks>Output は出力の console（ベントは null）、Number は書いてある番号、Pointer は Host のファイルの中の場所、At はワールド座標</remarks>
public sealed record BuiltConsole(ObjectHost Host, string Id, List<string> TaskTypes, List<string> ValidTaskTypes, string Room, WorldPoint At, JsonObject? Output = null, int? Number = null, string Pointer = "");

/// <summary>
/// 建物と屋外のオブジェクト（装飾・コンソール・装置）を、ゲーム用の出力（部屋・屋外の JSON の objects）にする。
/// 絵は、アセット（パックの objects か、objects/ ディレクトリの画像）の image・ppu（1 ワールド単位あたりの画素）・pivot（左下からの割合）。
/// コンソールの設定は、アセットの console を既定値にして、置いたオブジェクトの console で上書きする。部屋を書かないコンソールは、置いた位置の領域の部屋。
/// 描く位置: 背面は部屋の画像のすぐ手前（部屋の z − 0.0005 ＋ y / 10^6。部屋どうしの z の間 0.001 に収まる）、
/// ジャストは z = y / 1000（y は基準点）、前面は z = −1 ＋ y / 1000。
/// 前面マスクを塗った物は、塗った所の画像を、マスクの決めた z（書かなければ前面）にもう 1 つ置く（コンソール・装置の働きは、もとの方だけが持つ）。
/// 背面の装飾は、絵が部屋の画像の範囲に収まれば焼き込む。焼き込む装飾は objects に書かない（RoomRenderer が部屋の画像に描く）。
/// はみ出すなら（焼き込むと画像が大きくなるので）焼き込まず、背面の z で置く。
/// 当たり判定・影は、ここでは書かない。RoomBuilder が Solids の面を部屋の壁・影の面と合わせて、walls・shadows の輪郭にする（焼き込んでも置く）
/// </summary>
public static class ObjectsBuilder
{
    /// <summary>前面に描く物の、ジャストからのずらし（手前へ。前面の物どうしの前後は、ジャストと同じになる）</summary>
    public const double FrontZ = -1;
    /// <summary>背面に描くオブジェクトの、部屋の z からのずらし（手前へ）</summary>
    public const double BackOffset = 5e-4;
    /// <summary>背景の後ろのオブジェクトの、屋外の背面のオブジェクトからの差（どの背景よりも奥になる）</summary>
    public const double UnderOffset = 0.5;

    /// <summary>
    /// オブジェクトの当たり判定・影の面（ワールド座標）。建物の物は、部屋の壁・影の面と合わせる。
    /// 自分と交わる形は、交わりを直して使い、警告する（AUM2611）。形の誤りは ObjectsBuilder.Build の Info で知らせる
    /// </summary>
    public static (List<Polygon> Collider, List<Polygon> Shadow) Solids(MapProject project, ObjectHost host, DiagnosticLog diags)
    {
        var col = new List<Polygon>(); var sh = new List<Polygon>();
        var objs = host.Objects;
        for (int i = 0; i < objs.Count; i++)
        {
            var o = objs[i];
            if (ObjectInfo.Of(project, o) is not { } info) continue;
            void Add(List<Polygon> to, List<(double X, double Y)>? pts, string key, string what)
            {
                if (pts == null) return;
                var ring = pts.Append(pts[0]).Select(q => new Coordinate(Math.Round(host.Origin.X + o.At.X + q.X, 6), Math.Round(host.Origin.Y + o.At.Y + q.Y, 6))).ToArray();
                var poly = Shapes.F.CreatePolygon(ring);
                if (poly.IsValid) { to.Add(poly); return; }
                var ptr = ObjectShapeUses.Of(key == "collider" ? o.Collider : o.Shadow) == ObjectShapeUses.Custom ? $"/objects/{i}/{key}/points" : $"/objects/{i}/object";
                diags.Add(DiagnosticCode.ObjectShapeSelfIntersecting, host.File, ptr, new { id = o.Id, what });
                to.AddRange(Shapes.Polys(NetTopologySuite.Geometries.Utilities.GeometryFixer.Fix(poly)));
            }
            Add(col, info.Collider, "collider", UiText.T("ObjectsBuilder.Shape.collider"));
            Add(sh, info.Shadow, "shadow", UiText.T("ObjectsBuilder.Shape.shadow"));
        }
        return (col, sh);
    }

    /// <summary>部屋の画像の範囲（出力の min・size を建物の座標系で）。ObjectInfo.Of の canvas に渡す</summary>
    public static double[] LocalCanvas(RoomBuildResult r, LoadedBuilding lb)
    {
        var ((x, y), (w, h)) = (r.Canvas.Min, r.Canvas.Size);
        return [x - lb.Origin.X, y - lb.Origin.Y, x - lb.Origin.X + w, y - lb.Origin.Y + h];
    }

    /// <param name="z0">背面のオブジェクトの z（y = 0 のとき）</param>
    public static JsonArray Build(MapProject project, ObjectHost host, RoomBuildResult? room, double z0, DiagnosticLog diags,
        Dictionary<string, ObjectImage> images, List<BuiltConsole> consoles)
    {
        var outp = new JsonArray();
        var (file, origin) = (host.File, host.Origin);
        for (int i = 0; i < host.Objects.Count; i++)
        {
            var o = host.Objects[i];
            if (o.Device == Devices.Vent) continue;   // 目録に書く（DeviceBuilder）
            string ptr = $"/objects/{i}";
            if (ObjectInfo.Of(project, o, diags, file, ptr, room != null ? LocalCanvas(room, host.Loaded!) : null) is not { } info) continue;
            double R(double v) => Math.Round(v, 9);
            double wx = R(o.At.X + origin.X), wy = R(o.At.Y + origin.Y);
            if (info.Bake) continue;   // 部屋の画像に描いた
            var mask = info.FrontMask is { } own ? FrontMasks.Read(project, own.Pack, own.File, diags, file, ptr) : null;
            ObjectImage Picture(bool? front, string inner)
            {
                var outFile = OutputFile("obj", info.Pack.Id, inner, info.FlipX);
                var name = front == null ? outFile : $"{outFile[..^4]}_{host.Building ?? "outdoor"}_{o.Id}_{(front == true ? "front" : "rest")}.png";
                return images[name] = new ObjectImage(name, info.Pack, inner, info.FlipX, front is { } side ? new FrontPart(mask!, side, o.Console != null || o.Device != null) : null);
            }
            // 動き: 前面マスクで分けた画像の両方に、同じ動きを書く
            var clock = info.Animation?.Clock(host.Building, o.Id, info.FlipX);
            void Move(JsonObject to, bool? front)
            {
                if (clock != null) to["motion"] = MotionOutput.Write(clock, (info.Animation!.Frames ?? []).Where(f => info.Pack.ImageSize(f) != null).Select(f => Picture(front, f).File).ToList(), info.Layer is ObjectLayers.Just or ObjectLayers.Front);
            }
            var outFile = Picture(mask == null ? null : false, info.Image).File;
            double z = info.Layer switch
            {
                ObjectLayers.Back => z0 + wy / 1e6,
                ObjectLayers.Front => FrontZ + wy / 1000,
                ObjectLayers.Under when room == null => z0 + UnderOffset + wy / 1e6,
                _ => wy / 1000,
            };
            var obj = new JsonObject
            {
                ["id"] = o.Id, ["image"] = outFile, ["ppu"] = info.Ppu, ["pivot"] = new JsonArray(info.PivotX, info.PivotY),
                ["at"] = new JsonArray(Math.Round(wx, 4), Math.Round(wy, 4)),
                ["layer"] = info.Layer, ["z"] = Math.Round(z, 7),
            };
            if (o.Console is { } c)
                obj["console"] = Console(project, host, room, o, c, info.Def["console"] as JsonObject, ptr, diags, consoles, wx, wy);
            if (DeviceInfo.Of(project, o) is { } device) obj["device"] = Device(project, o, device, info, images, wx, wy);
            if (o.Decontaminating == true) obj["decontaminating"] = "";   // どの除染室かは、後で書く（DoorSystemBuilder）
            if (info.Particles != null)
            {
                var particles = info.Def[ParticleSpec.Key]!.DeepClone();
                (particles["map"], particles["path"]) = (info.Def["source"]!["map"]!.DeepClone(), info.Def["source"]!["path"]!.DeepClone());
                obj["particles"] = particles;
            }
            if (o.Parallax is { } shift && room == null) obj["parallax"] = ParallaxOutput.Write(shift, wx, wy);
            Move(obj, mask == null ? null : false);
            outp.Add(obj);
            if (mask == null) continue;
            var forward = new JsonObject
            {
                ["id"] = o.Id + "_front", ["image"] = Picture(true, info.Image).File, ["ppu"] = info.Ppu, ["pivot"] = new JsonArray(info.PivotX, info.PivotY),
                ["at"] = obj["at"]!.DeepClone(), ["layer"] = FrontMaskDepths.Of(o.FrontMask) == FrontMaskDepths.Front ? ObjectLayers.Front : ObjectLayers.Just, ["z"] = Math.Round(FrontMasks.Z(o.FrontMask, wy / 1000, wy), 7),
            };
            if (o.Decontaminating == true) forward["decontaminating"] = "";
            if (obj["parallax"] is { } same) forward["parallax"] = same.DeepClone();
            Move(forward, true);
            outp.Add(forward);
        }
        return outp;
    }

    /// <summary>
    /// 調べる装置の出力。カメラは、写す範囲の中心（ワールド座標）と高さの半分・切り替える画面に出す名前・使っている間に点滅させる画像
    /// </summary>
    static JsonObject Device(MapProject project, PlacedObject o, DeviceInfo device, ObjectInfo info, Dictionary<string, ObjectImage> images, double wx, double wy)
    {
        var d = new JsonObject { ["kind"] = device.Kind.Id };
        if (device.Kind.Usable) (d["usableDistance"], d["onlyFromBelow"]) = (device.UsableDistance, device.OnlyFromBelow);
        if (o.Device == Devices.Monitor) d["screen"] = device.Screen;
        if (o.Device != Devices.Camera) return d;
        d["name"] = Named.ObjectLabel(project, o);
        d["view"] = new JsonArray(Math.Round(wx + device.ViewOffset.X, 4), Math.Round(wy + device.ViewOffset.Y, 4));
        d["size"] = device.ViewSize;
        if (device.ActiveImage is { } active && info.Pack.ImageSize(active) != null)
        {
            var file = OutputFile("obj", info.Pack.Id, active, info.FlipX);
            images[file] = new ObjectImage(file, info.Pack, active, info.FlipX);
            d["activeImage"] = file;
        }
        return d;
    }

    static JsonObject Console(MapProject project, ObjectHost host, RoomBuildResult? r, PlacedObject o, ConsoleSpec c, JsonObject? defaults, string ptr,
        DiagnosticLog diags, List<BuiltConsole> consoles, double wx, double wy)
    {
        var file = host.File;
        List<string> Strings(JsonNode? n) => n is JsonArray a ? a.Select(x => x!.GetValue<string>()).ToList() : new();
        var taskTypes = c.TaskTypes ?? Strings(defaults?["taskTypes"]);
        var valid = c.ValidTasks?.Select(v => (v.TaskType, Min: v.Steps.ElementAtOrDefault(0), Max: v.Steps.ElementAtOrDefault(1))).ToList()
                    ?? (defaults?["validTasks"] as JsonArray ?? new JsonArray()).Select(v => (v!["taskType"]!.GetValue<string>(),
                        (int)v["steps"]![0].Number()!.Value, (int)v["steps"]![1].Number()!.Value)).ToList();
        bool Bool(bool? own, string key) => own ?? defaults?[key]?.GetValue<bool>() ?? false;
        if (taskTypes.Count == 0 && valid.Count == 0) diags.Add(DiagnosticCode.ConsoleNoTasks, file, ptr + "/console", new { id = o.Id });
        foreach (var t in taskTypes.Concat(valid.Select(v => v.Item1)).Distinct())
            if (!GameTypes.TaskTypes.Contains(t) && project.Map.Definition?.TaskTypes?.Any(x => x.Name == t) != true)
                diags.Add(DiagnosticCode.ConsoleTaskTypeUnknown, file, ptr + "/console", new { taskType = t });

        // 部屋: 書いた部屋か、置いた位置の領域の部屋。部屋の systemType がコンソールの部屋になる
        var systemType = c.Room != null ? Named.Room(project, c.Room)?.SystemType : RoomTypeAt(project, host, r, wx, wy);
        if (systemType == null)
        {
            diags.Add(DiagnosticCode.ConsoleNoRoom, file, ptr + "/console", new { id = o.Id });
            systemType = "Hallway";
        }
        var outp = new JsonObject
        {
            ["taskTypes"] = new JsonArray(taskTypes.Select(t => (JsonNode)t).ToArray()),
            ["validTasks"] = new JsonArray(valid.Select(v => (JsonNode)new JsonObject { ["taskType"] = v.Item1, ["min"] = v.Min, ["max"] = v.Max }).ToArray()),
            ["consoleId"] = c.ConsoleId ?? (defaults?["consoleId"] is { } cid ? (int)cid.Number()!.Value : 0),
            ["room"] = systemType,
            ["usableDistance"] = c.UsableDistance ?? (defaults?["usableDistance"] is { } ud ? ud.Number()!.Value : 1.0),
            ["checkWalls"] = Bool(c.CheckWalls, "checkWalls"),
            ["onlyFromBelow"] = Bool(c.OnlyFromBelow, "onlyFromBelow"),
            // 屋外には部屋の範囲が無い（ゲームは、部屋の一覧から範囲を引くので、無いと例外になる）
            ["onlySameRoom"] = systemType != ObjectHost.OutdoorRoom && Bool(c.OnlySameRoom, "onlySameRoom"),
        };
        // サボタージュの復旧は、インポスターもできる
        if (taskTypes.Any(t => SabotageKind.OfTask(t) != null)) outp["fixesSabotage"] = true;
        consoles.Add(new BuiltConsole(host, o.Id, taskTypes, valid.Select(v => v.Item1).ToList(), systemType, new WorldPoint(wx, wy), outp, c.ConsoleId, ptr + "/console"));
        return outp;
    }

    /// <summary>置いた位置（ワールド座標）の領域の、部屋の種類（部屋が無ければ null。屋外なら「屋外」）</summary>
    internal static string? RoomTypeAt(MapProject project, ObjectHost host, RoomBuildResult? r, double wx, double wy)
    {
        if (host.Loaded is not { } lb) return ObjectHost.OutdoorRoom;
        var pt = Shapes.F.CreatePoint(new Coordinate(wx, wy));
        var hit = r?.Regions.FirstOrDefault(x => x.Shape.Buffer(1e-6).Contains(pt));
        return hit?.Shape != null && MapRooms.RoomOf(lb.Building, hit.Value.Item) is { } id ? Named.Room(project, id)?.SystemType : null;
    }

    /// <summary>パックの画像の、出力のファイル名</summary>
    internal static string OutputFile(string prefix, string pack, string inner, bool flipX = false) => $"{prefix}_{Sanitize($"{pack}_{inner[..^4]}")}{(flipX ? "_flipX" : "")}.png";

    /// <summary>
    /// マップのタスクを、ゲーム用の出力（目録の tasks）にする。タスクを受け付けるコンソールが無い・足りないタスクは、
    /// ゲームで配ったときに止まるのでエラーにする（TaskNoConsole / TaskTooFewConsoles）
    /// </summary>
    public static JsonObject? Tasks(MapProject project, List<BuiltConsole> consoles, DiagnosticLog diags, Dictionary<string, ObjectImage>? images = null)
    {
        if (project.Map.Tasks is not { } mt) return null;
        var aumap = Path.GetFileName(project.AumapPath);
        var outp = new JsonObject();
        foreach (var (list, key) in new[] { (mt.Common, "common"), (mt.Long, "long"), (mt.Short, "short") })
        {
            var arr = new JsonArray();
            for (int i = 0; i < (list?.Count ?? 0); i++)
            {
                var t = list![i];
                string ptr = $"/tasks/{key}/{i}";
                if (project.AssetType("tasks", t.Task) is not { } def) continue;   // 参照の検査で知らせている
                var d = def.Def;
                string? Need(string k)
                {
                    var v = d[k]?.ToString();
                    if (v == null) diags.Add(DiagnosticCode.TaskDefinitionInvalid, aumap, ptr, new { task = t.Task, key = k });
                    return v;
                }
                var map = Need("map"); var name = Need("task"); var type = Need("taskType");
                if (map == null || name == null || type == null) continue;
                var given = t.TaskType ?? type;   // コンソールが受け付ける種類
                var accepting = consoles.Where(c => c.TaskTypes.Contains(given) || c.ValidTaskTypes.Contains(given)).ToList();
                if (accepting.Count == 0) diags.Add(DiagnosticCode.TaskNoConsole, aumap, ptr, new { task = t.Task, taskType = given });
                int maxStep = d["maxStep"] is { } ms ? (int)ms.Number()!.Value : 1;
                if (type is "FixWiring" or "VentCleaning")
                {
                    int have = consoles.Count(c => c.TaskTypes.Contains(type));
                    if (have < maxStep) diags.Add(DiagnosticCode.TaskTooFewConsoles, aumap, ptr, new { task = t.Task, taskType = type, need = maxStep, have });
                }
                var o = new JsonObject
                {
                    ["map"] = map, ["mapId"] = d["mapId"]?.DeepClone(), ["task"] = name, ["taskType"] = given,
                    ["startAt"] = t.StartAt ?? accepting.FirstOrDefault()?.Room,
                };
                if (given != type) o["original"] = type;   // もとのタスクの種類（中身はこの種類で作る）
                if (DeviceBuilder.Minigame(project, t.Minigame, images) is { } g) o["minigame"] = g;
                arr.Add(o);
            }
            outp[key] = arr;
        }
        return outp;
    }


    static string Sanitize(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray());
}
