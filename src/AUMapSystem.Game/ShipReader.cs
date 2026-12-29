using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;
using AssetsTools.NET.Extra;
using AssetsTools.NET;

namespace AUMapSystem.Game;

public sealed record TaskData(string Name, string Class, string TaskType, string StartAt, int MaxStep, string Minigame);
public sealed record ValidTask(string TaskType, int Min, int Max);
public sealed record ConsoleData(string Path, string Class, int ConsoleId, string Room, List<string> TaskTypes, List<ValidTask> ValidTasks,
    float UsableDistance, bool OnlyFromBelow, bool OnlySameRoom, bool CheckWalls, SpriteImage? Image);
/// <summary>コンソールの画像。Image はスプライトの矩形（rect）の大きさ。Pivot は左下からの割合。Scale は船の中での拡大（lossyScale の x）</summary>
public sealed record SpriteImage(string Sprite, Rgba8Image Image, float PixelsPerUnit, float PivotX, float PivotY, float Scale);
public sealed record ShipData(string Map, int MapId, string Ship, List<TaskData> Common, List<TaskData> Long, List<TaskData> Short, List<ConsoleData> Consoles);
/// <summary>ドアの部品: Path は船からの道のり、ScaleX は lossyScale の x、Open・Closed は開け閉めのアニメーションの最後のコマの画像</summary>
public sealed record DoorPart(string Path, float ScaleX, bool FlipX, bool FlipY, SpriteImage Open, SpriteImage Closed);

/// <summary>船に置いてある、調べる装置。Kind は Devices の種類、Active は、使っている間のカメラの画像</summary>
public sealed record DeviceData(string Map, string Path, string Kind, float? UsableDistance, bool OnlyFromBelow, string? Screen, SpriteImage Image, SpriteImage? Active);

/// <summary>
/// マップのアセットバンドルから、各マップの船のプレハブ（ShipStatus）を読む:
///   タスクの表（CommonTasks / LongTasks / ShortTasks の NormalPlayerTask）と、船の下のすべてのコンソール（Console とその派生）。
/// MonoBehaviour の中身は、バンドルに入っている型の木（typetree）で読む。
/// </summary>
public static class ShipReader
{
    /// <summary>船のプレハブの GameObject の名前 → マップの名前と番号（AmongUsClient.ShipPrefabs の番号。3 の dleks は読まない）</summary>
    static readonly Dictionary<string, (string Map, int Id)> ShipMaps = new()
    {
        ["SkeldShip"] = ("Skeld", 0), ["MiraShip"] = ("Mira", 1), ["PolusShip"] = ("Polus", 2), ["Airship"] = ("Airship", 4), ["FungleShip"] = ("Fungle", 5),
    };

    public static List<ShipData> Read(string bundlePath, GameEnums enums, Action<string> log)
    {
        using var b = new BundleAssets(bundlePath, log);
        return new Reader(b, enums, log).Ships();
    }

    /// <summary>アドミンの人数の印の画像（CounterArea の pool の Prefab の SpriteRenderer の Sprite。色付け前の、赤と青の画像）。無ければ null</summary>
    public static Rgba8Image? CountIcon(string bundlePath, Action<string> log)
    {
        using var b = new BundleAssets(bundlePath, log);
        return new Reader(b, null!, log).CountIcon();
    }

    /// <summary>
    /// Polus の船のすべてのドアの部品（PlainDoor）と、その開き切った画像・閉じ切った画像（プラグインの DoorPlacer は、ドアの種類の template の部品を複製して置く）
    /// </summary>
    public static List<DoorPart> PolusDoors(string bundlePath, Action<string> log)
    {
        using var b = new BundleAssets(bundlePath, log);
        var reader = new Reader(b, null!, log);
        return [.. reader.Doors("PolusShip"), .. ShipDoor.All.Select(reader.ShipDoorPart).OfType<DoorPart>()];
    }

    /// <summary>船のタスク（復旧のタスクを含む）のミニゲーム。同じプレハブは 1 つだけ（マップの番号の順で、最初のタスク）</summary>
    public static List<MinigameData> Minigames(string bundlePath, Action<string> log)
    {
        using var b = new BundleAssets(bundlePath, log);
        return new Reader(b, null!, log).Minigames();
    }

    /// <summary>すべての船の、調べる装置（マップの番号の順）</summary>
    public static List<DeviceData> InvestigationDevices(string bundlePath, Action<string> log)
    {
        using var b = new BundleAssets(bundlePath, log);
        return new Reader(b, null!, log).InvestigationDevices();
    }

    /// <summary>ゲームの音と、足音の組・環境音の設定</summary>
    public static SoundSources Sounds(string bundlePath, Action<string> log)
    {
        using var b = new BundleAssets(bundlePath, log);
        return new Reader(b, null!, log).Sounds();
    }

    /// <summary>ベントの見た目（VentStyles）→ 閉じたベントの画像。Skeld は、覗くアニメーションの始めのコマが閉じたベント</summary>
    public static Dictionary<string, SpriteImage> Vents(string bundlePath, Action<string> log)
    {
        using var b = new BundleAssets(bundlePath, log);
        var r = new Reader(b, null!, log);
        return new[] { (VentStyles.Skeld, "SkeldShip"), (VentStyles.Polus, "PolusShip") }.Select(x => (Style: x.Item1, Image: r.Vent(x.Item2))).Where(x => x.Image != null).ToDictionary(x => x.Style, x => x.Image!);
    }

    /// <summary>船に置いてある画像を、スプライトの名前で読む（同じ名前なら、最初の物）</summary>
    public static Dictionary<string, SpriteImage> Sprites(string bundlePath, IReadOnlySet<string> names, Action<string> log)
    {
        using var b = new BundleAssets(bundlePath, log);
        return new Reader(b, null!, log).Named(names);
    }

    /// <summary>煙などのパーティクル（ParticlePack.Sources）</summary>
    public static List<ParticleData> Particles(string bundlePath, Action<string> log)
    {
        using var b = new BundleAssets(bundlePath, log);
        var r = new Reader(b, null!, log);
        return ParticlePack.Sources.Select(s => r.Particle(s.Ship, s.Path)).OfType<ParticleData>().ToList();
    }

    sealed class Reader(BundleAssets b, GameEnums enums, Action<string> log)
    {
        readonly Dictionary<long, string> _scripts = new();

        static long Ptr(AssetTypeValueField f) => BundleAssets.Ptr(f);
        AssetTypeValueField? Field(long id) => b.Field(id);
        int TypeOf(long id) => b.TypeOf(id);

        public Rgba8Image? CountIcon()
        {
            foreach (var id in b.OfType(AssetClassID.MonoBehaviour))
            {
                var mb = Field(id)!;
                if (mb["pool"].IsDummy || mb["XOffset"].IsDummy || mb["RoomType"].IsDummy) continue;   // CounterArea だけ
                var pool = Field(Ptr(mb["pool"]));
                if (pool == null || pool["Prefab"].IsDummy) continue;
                var prefab = Field(Ptr(pool["Prefab"]));
                if (prefab == null) continue;
                var sr = Components(Ptr(prefab["m_GameObject"])).FirstOrDefault(x => TypeOf(x) == (int)AssetClassID.SpriteRenderer);
                if (Field(sr) is { } f && b.Sprite(Ptr(f["m_Sprite"])) is { } sp) return sp.Image;
            }
            return null;
        }

        static IEnumerable<AssetTypeValueField> Items(AssetTypeValueField f) => f["Array"].IsDummy ? f.Children : f["Array"].Children;

        string ScriptOf(AssetTypeValueField mb)
        {
            var id = Ptr(mb["m_Script"]);
            if (_scripts.TryGetValue(id, out var s)) return s;
            return _scripts[id] = Field(id)?["m_ClassName"].AsString ?? "";
        }

        string NameOfGameObject(long goId) => Field(goId)?["m_Name"].AsString ?? "";

        /// <summary>GameObject の部品（Transform・MonoBehaviour など）の pathId</summary>
        IEnumerable<long> Components(long goId) =>
            Field(goId) is { } go ? Items(go["m_Component"]).Select(c => Ptr(c["component"])) : Enumerable.Empty<long>();

        long TransformOf(long goId) => Components(goId).FirstOrDefault(c => TypeOf(c) is (int)AssetClassID.Transform or (int)AssetClassID.RectTransform);

        public List<ShipData> Ships()
        {
            var outp = new List<ShipData>();
            foreach (var id in b.OfType(AssetClassID.MonoBehaviour))
            {
                var mb = Field(id)!;
                if (mb["CommonTasks"].IsDummy || mb["LongTasks"].IsDummy || mb["ShortTasks"].IsDummy) continue;   // ShipStatus だけ
                var goId = Ptr(mb["m_GameObject"]);
                var name = NameOfGameObject(goId);
                if (name == "AprilShip") continue;   // dleks（Skeld の左右反転。タスクとコンソールは Skeld と同じ）
                if (!ShipMaps.TryGetValue(name, out var m)) { log(UiText.T("gameImport.unknownShip", new { name = name })); continue; }
                var ship = new ShipData(m.Map, m.Id, name, Tasks(mb["CommonTasks"]), Tasks(mb["LongTasks"]), Tasks(mb["ShortTasks"]), new());
                Walk(TransformOf(goId), "", true, ship.Consoles);
                log(UiText.T("gameImport.ship", new { map = m.Map, tasks = ship.Common.Count + ship.Long.Count + ship.Short.Count, consoles = ship.Consoles.Count }));
                outp.Add(ship);
            }
            return outp.OrderBy(s => s.MapId).ToList();
        }

        public List<DoorPart> Doors(string ship)
        {
            var outp = new List<DoorPart>();
            foreach (var id in b.OfType(AssetClassID.GameObject))
                if (NameOfGameObject(id) == ship) { WalkDoors(TransformOf(id), "", true, outp); break; }
            return outp;
        }

        /// <summary>Polus のほかの船のドア。閉じた画像は、左右に開くドアなら 2 枚を並べた物、開いた画像は何も無い画像</summary>
        public DoorPart? ShipDoorPart(ShipDoor part)
        {
            var ship = b.OfType(AssetClassID.GameObject).FirstOrDefault(id => NameOfGameObject(id) == part.ShipName && Field(TransformOf(id)) is { } t && Field(Ptr(t["m_Father"])) == null);
            var at = ship == 0 ? 0 : TransformOf(ship);
            foreach (var name in part.Path.Split('/')) at = at == 0 ? 0 : Child(at, name);
            if (at == 0) return null;
            var go = Ptr(Field(at)!["m_GameObject"]);
            long Component(long id, string field) => Components(id).FirstOrDefault(c => TypeOf(c) == (int)AssetClassID.MonoBehaviour && Field(c) is { } mb && !mb[field].IsDummy);
            SpriteImage Cut(SpriteImage s, int[] r) => (r.Length == 0 ? s : s with { Image = Crop(s.Image, r[0], r[1], r[2] - r[0], r[3] - r[1]) }) with { PivotX = 0.5f, PivotY = (float)part.PivotY };
            if (part.Kind == ShipDoorKind.Animated)
            {
                var found = new List<DoorPart>();
                WalkDoors(at, "", true, found);
                return found.FirstOrDefault() is { } d ? d with { Path = part.Key, Open = Cut(d.Open, part.Open), Closed = Cut(d.Closed, part.Closed) } : null;
            }
            if (part.Kind == ShipDoorKind.Sliding)
            {
                if (Component(go, "ActivationDistance") is not (not 0 and var id)) return null;
                var halves = new List<Rgba8Image>();
                float ppu = 100;
                foreach (var key in new[] { "LeftSide", "RightSide" })
                {
                    if (Field(Ptr(Field(id)![key])) is not { } sr || b.Sprite(Ptr(sr["m_Sprite"])) is not { } half) return null;
                    halves.Add(sr["m_FlipX"].AsBool ? Mirror(half.Image) : half.Image);
                    ppu = half.PixelsPerUnit;
                }
                var both = Beside(halves[0], halves[1]);
                var name = part.Key[(part.Key.LastIndexOf('/') + 1)..];
                return new DoorPart(part.Key, ScaleOf(go), false, false, new SpriteImage(name + "Open", new Rgba8Image(both.Width, both.Height), ppu, 0.5f, 0.5f, 1), new SpriteImage(name + "Closed", both, ppu, 0.5f, 0.5f, 1));
            }
            if (Component(go, "OpenDoorImage") is not (not 0 and var door)) return null;
            SpriteImage? Picture(string key) => b.Sprite(Ptr(Field(door)![key]));
            return Picture("OpenDoorImage") is { } open && Picture("CloseDoorImage") is { } closed ? new DoorPart(part.Key, ScaleOf(go), false, false, Cut(open, part.Open), Cut(closed, part.Closed)) : null;
        }

        public ParticleData? Particle(string ship, string path)
        {
            var root = b.OfType(AssetClassID.GameObject).FirstOrDefault(id => NameOfGameObject(id) == ship && Field(TransformOf(id)) is { } t && Field(Ptr(t["m_Father"])) == null);
            var at = root == 0 ? 0 : TransformOf(root);
            foreach (var name in path.Split('/')) at = at == 0 ? 0 : Child(at, name);
            if (at == 0) return null;
            var parts = Components(Ptr(Field(at)!["m_GameObject"])).ToList();
            AssetTypeValueField? Of(AssetClassID type) => Field(parts.FirstOrDefault(c => TypeOf(c) == (int)type));
            if (Of(AssetClassID.ParticleSystem) is not { } p || Of(AssetClassID.ParticleSystemRenderer) is not { } renderer) return null;
            var material = Field(Ptr(Items(renderer["m_Materials"]).First()));
            var texture = material == null ? 0 : Items(material["m_SavedProperties"]["m_TexEnvs"]).Where(e => e["first"].AsString == "_MainTex").Select(e => Ptr(e["second"]["m_Texture"])).FirstOrDefault();
            if (b.Picture(texture) is not { } image) return null;
            static double R(double v) => Math.Round(v, 4);
            // 範囲で決まる値は、小さい方と大きい方（minMaxState 3）。決まった値なら、同じ値を 2 つ
            static double[] Range(AssetTypeValueField f) => f["minMaxState"].AsInt == 3 ? [R(f["minScalar"].AsFloat), R(f["scalar"].AsFloat)] : [R(f["scalar"].AsFloat), R(f["scalar"].AsFloat)];
            static JsonArray List(params double[] v) => new(v.Select(x => (JsonNode)x).ToArray());
            var (start, shape) = (p["InitialModule"], p["ShapeModule"]);
            bool speed = p["SizeBySpeedModule"]["enabled"].AsBool;
            var size = speed ? p["SizeBySpeedModule"] : p["SizeModule"];
            var curve = size["enabled"].AsBool ? Items(size["curve"]["maxCurve"]["m_Curve"]).Select(k => R(k["value"].AsFloat * size["curve"]["scalar"].AsFloat)).ToArray() : [1, 1];
            var force = p["ForceModule"];
            var settings = new JsonObject
            {
                ["rate"] = Range(p["EmissionModule"]["rateOverTime"])[1], ["max"] = start["maxNumParticles"].AsInt,
                ["lifetime"] = Range(start["startLifetime"])[1], ["speed"] = List(Range(start["startSpeed"])), ["size"] = Range(start["startSize"])[1], ["sizeCurve"] = List(curve[0], curve[^1]),
                ["rotation"] = List(Range(start["startRotation"])), ["force"] = force["enabled"].AsBool ? List(Range(force["x"])[1], Range(force["y"])[1]) : List(0, 0),
                ["radius"] = R(shape["radius"]["value"].AsFloat), ["arc"] = R(shape["arc"]["value"].AsFloat), ["direction"] = R(shape["m_Rotation"]["z"].AsFloat + Turn(at)),
            };
            if (speed) settings["sizeBySpeed"] = true;
            return new ParticleData(ShipMaps[ship].Map, path, image, settings);
        }

        /// <summary>左回りの向き（度。親の向きも足す）</summary>
        double Turn(long transform)
        {
            double a = 0;
            for (var t = Field(transform); t != null; t = Field(Ptr(t["m_Father"])))
            {
                var q = t["m_LocalRotation"];
                a += 2 * Math.Atan2(q["z"].AsFloat, q["w"].AsFloat) * 180 / Math.PI;
            }
            return a;
        }

        long Child(long transform, string name) =>
            Items(Field(transform)!["m_Children"]).Select(Ptr).FirstOrDefault(c => Field(c) is { } t && NameOfGameObject(Ptr(t["m_GameObject"])) == name);

        static Rgba8Image Crop(Rgba8Image im, int x, int y, int width, int height)
        {
            var outp = new Rgba8Image(width, height);
            for (int row = 0; row < height; row++) Array.Copy(im.Data, ((y + row) * im.Width + x) * 4, outp.Data, row * width * 4, width * 4);
            return outp;
        }

        static Rgba8Image Mirror(Rgba8Image im)
        {
            var outp = new Rgba8Image(im.Width, im.Height);
            for (int y = 0; y < im.Height; y++)
                for (int x = 0; x < im.Width; x++) Array.Copy(im.Data, (y * im.Width + x) * 4, outp.Data, (y * im.Width + im.Width - 1 - x) * 4, 4);
            return outp;
        }

        static Rgba8Image Beside(Rgba8Image a, Rgba8Image c)
        {
            var outp = new Rgba8Image(a.Width + c.Width, Math.Max(a.Height, c.Height));
            foreach (var (im, x) in new[] { (a, 0), (c, a.Width) })
                for (int row = 0; row < im.Height; row++) Array.Copy(im.Data, row * im.Width * 4, outp.Data, (row * outp.Width + x) * 4, im.Width * 4);
            return outp;
        }

        public List<MinigameData> Minigames()
        {
            var ships = new List<(string Map, int Id, AssetTypeValueField Ship)>();
            foreach (var id in b.OfType(AssetClassID.MonoBehaviour))
            {
                var mb = Field(id)!;
                if (mb["SpecialTasks"].IsDummy || mb["CommonTasks"].IsDummy) continue;
                if (ShipMaps.TryGetValue(NameOfGameObject(Ptr(mb["m_GameObject"])), out var m)) ships.Add((m.Map, m.Id, mb));
            }
            var seen = new HashSet<long>();
            var outp = new List<MinigameData>();
            foreach (var (map, mapId, ship) in ships.OrderBy(s => s.Id))
                foreach (var list in new[] { "CommonTasks", "LongTasks", "ShortTasks", "SpecialTasks" })
                    foreach (var p in Items(ship[list]))
                    {
                        if (Field(Ptr(p)) is not { } task || Field(Ptr(task["MinigamePrefab"])) is not { } game || !seen.Add(Ptr(task["MinigamePrefab"]))) continue;
                        var go = Ptr(game["m_GameObject"]);
                        var sprites = new List<SpriteImage>();
                        Sprites(TransformOf(go), sprites, new());
                        outp.Add(new MinigameData(NameOfGameObject(go), ScriptOf(game), map, mapId, NameOfGameObject(Ptr(task["m_GameObject"])), list == "SpecialTasks", sprites));
                    }
            return outp;
        }

        public SoundSources Sounds()
        {
            var clips = new Dictionary<long, SoundClip>();
            foreach (var id in b.OfType(AssetClassID.AudioClip))
            {
                var f = Field(id)!;
                var data = f["m_Resource"];
                clips[id] = new SoundClip(f["m_Name"].AsString, Math.Round(f["m_Length"].AsFloat, 2), () => b.Data(data["m_Source"].AsString, data["m_Offset"].AsLong, (int)data["m_Size"].AsLong));
            }
            var groups = new List<(string, List<SoundClip>)>();
            var ambients = new List<AmbientData>();
            foreach (var id in b.OfType(AssetClassID.MonoBehaviour))
            {
                var mb = Field(id)!;
                if (!mb["Clips"].IsDummy && ScriptOf(mb) == "SoundGroup") groups.Add((mb["m_Name"].AsString, Items(mb["Clips"]).Select(c => clips[Ptr(c)]).ToList()));
                if (mb["AmbientSound"].IsDummy || !clips.TryGetValue(Ptr(mb["AmbientSound"]), out var clip) || !ShipMaps.TryGetValue(ShipOf(Ptr(mb["m_GameObject"])), out var m)) continue;
                bool area = !mb["MaxVolume"].IsDummy;   // 範囲の中で鳴る音か、離れるほど小さくなる音
                double Of(string key, double other) => mb[key].IsDummy ? other : Math.Round(mb[key].AsFloat, 3);
                double reach = area ? Of("DistanceFallOff", -1) : Of("AmbientMaxDist", 8);
                ambients.Add(new AmbientData(clip, m.Id, area ? Of("MaxVolume", 1) : Of("AmbientVolume", 1), reach is > 0 and < 100 ? reach : null, area ? null : Of("HitModifier", 0.25),
                    !mb["useMuffled"].IsDummy && mb["useMuffled"].AsBool, Of("FallOffRate", 1)));
            }
            return new SoundSources(clips.OrderBy(c => c.Value.Name, StringComparer.Ordinal).ThenBy(c => c.Value.Length).ThenBy(c => c.Key).Select(c => SoundPack.Decoded(c.Value)).ToList(),
                groups.OrderBy(g => g.Item1, StringComparer.Ordinal).ToList(), ambients.OrderBy(a => a.MapId).ThenBy(a => a.Clip.Name, StringComparer.Ordinal).ThenByDescending(a => a.Volume).ToList());
        }

        public List<DeviceData> InvestigationDevices()
        {
            var outp = new List<DeviceData>();
            var roots = b.OfType(AssetClassID.GameObject).Select(id => (Id: id, Name: NameOfGameObject(id))).Where(x => ShipMaps.ContainsKey(x.Name)).ToList();
            foreach (var (id, name) in roots.OrderBy(r => ShipMaps[r.Name].Id)) WalkDevices(TransformOf(id), "", true, ShipMaps[name].Map, outp);
            return outp;
        }

        void WalkDevices(long trId, string path, bool isRoot, string map, List<DeviceData> outp)
        {
            if (Field(trId) is not { } tr) return;
            var goId = Ptr(tr["m_GameObject"]);
            var here = isRoot ? "" : path.Length == 0 ? NameOfGameObject(goId) : path + "/" + NameOfGameObject(goId);
            foreach (var c in Components(goId))
                if (TypeOf(c) == (int)AssetClassID.MonoBehaviour && Field(c) is { } mb && Device(mb, goId, map, here) is { } d) outp.Add(d);
            foreach (var child in Items(tr["m_Children"])) WalkDevices(Ptr(child), here, false, map, outp);
        }

        /// <summary>部品が調べる装置なら、その設定と画像。開く画面（MinigamePrefab）のクラスで種類が決まる</summary>
        DeviceData? Device(AssetTypeValueField mb, long goId, string map, string path)
        {
            (string Kind, string? Screen)? kind = null;
            if (!mb["CamSize"].IsDummy) kind = (Devices.Camera, null);
            else if (!mb["SafePositionLocal"].IsDummy && Field(Ptr(mb["MinigamePrefab"])) is { } game)
                kind = ScriptOf(game) switch
                {
                    "EmergencyMinigame" => (Devices.EmergencyButton, null),
                    "SurveillanceMinigame" => (Devices.Monitor, MonitorScreens.Grid),
                    "PlanetSurveillanceMinigame" => (Devices.Monitor, MonitorScreens.Switch),
                    "VitalsMinigame" => (Devices.Vitals, null),
                    _ => null,   // 自由練習のタスク選択・ドアの記録・双眼鏡
                };
            else if (ScriptOf(mb) == "MapConsole") kind = (Devices.AdminMap, null);
            if (kind is not { } k) return null;
            var sr = mb["Image"].IsDummy ? 0 : Ptr(mb["Image"]);
            if (sr == 0) sr = Components(goId).FirstOrDefault(x => TypeOf(x) == (int)AssetClassID.SpriteRenderer);
            if (Field(sr) is not { } f || b.Sprite(Ptr(f["m_Sprite"])) is not { } sprite) return null;
            var image = sprite with { Scale = ScaleOf(Ptr(f["m_GameObject"])) };
            bool camera = k.Kind == Devices.Camera;
            // カメラが使われている間のアニメーションの、ふだんと違う画像
            var active = !camera || Field(Ptr(mb["OnAnim"])) is not { } clip ? null
                : Items(clip["m_ClipBindingConstant"]["pptrCurveMapping"]).Select(Ptr).Distinct().Select(b.Sprite).FirstOrDefault(s => s != null && s.Sprite != sprite.Sprite);
            return new DeviceData(map, path, k.Kind, camera ? null : mb["usableDistance"].AsFloat, !camera && !mb["onlyFromBelow"].IsDummy && mb["onlyFromBelow"].AsBool, k.Screen, image, active == null ? null : active with { Scale = image.Scale });
        }

        /// <summary>プレハブの部品が指すスプライト（描く部品・ミニゲームの差分の並び）。同じ名前の物は、最初の 1 つ</summary>
        void Sprites(long trId, List<SpriteImage> outp, HashSet<long> seen)
        {
            if (Field(trId) is not { } tr) return;
            void Search(AssetTypeValueField f)
            {
                if (f.TypeName is "PPtr<Sprite>" or "PPtr<$Sprite>")
                {
                    if (Ptr(f) is var id and not 0 && seen.Add(id) && b.Sprite(id) is { } s && outp.All(o => o.Sprite != s.Sprite)) outp.Add(s);
                    return;
                }
                if (f.TypeName.StartsWith("PPtr<", StringComparison.Ordinal)) return;
                foreach (var c in f.Children ?? []) Search(c);
            }
            foreach (var c in Components(Ptr(tr["m_GameObject"])))
                if (TypeOf(c) is (int)AssetClassID.MonoBehaviour or (int)AssetClassID.SpriteRenderer && Field(c) is { } f) Search(f);
            foreach (var child in Items(tr["m_Children"])) Sprites(Ptr(child), outp, seen);
        }

        /// <summary>船の最初のベント（Vent を持つ GameObject）の画像</summary>
        public SpriteImage? Vent(string ship)
        {
            foreach (var id in b.OfType(AssetClassID.MonoBehaviour))
            {
                var mb = Field(id)!;
                if (mb["spreadAmount"].IsDummy || mb["CleaningIndicators"].IsDummy) continue;   // Vent だけ
                var go = Ptr(mb["m_GameObject"]);
                if (ShipOf(go) != ship || Field(Components(go).FirstOrDefault(x => TypeOf(x) == (int)AssetClassID.SpriteRenderer)) is not { } sr) continue;
                if (b.Sprite(Ptr(sr["m_Sprite"])) is { } sp) return sp with { Scale = ScaleOf(go) };
            }
            return null;
        }

        public Dictionary<string, SpriteImage> Named(IReadOnlySet<string> names)
        {
            var outp = new Dictionary<string, SpriteImage>();
            foreach (var id in b.OfType(AssetClassID.SpriteRenderer))
            {
                if (outp.Count == names.Count) break;
                if (Field(id) is not { } sr || Ptr(sr["m_Sprite"]) is var sprite && Field(sprite)?["m_Name"].AsString is not { } name || !names.Contains(name) || outp.ContainsKey(name)) continue;
                if (!ShipMaps.ContainsKey(ShipOf(Ptr(sr["m_GameObject"]))) || b.Sprite(sprite) is not { } image) continue;
                outp[name] = image with { Scale = ScaleOf(Ptr(sr["m_GameObject"])) };
            }
            return outp;
        }

        string ShipOf(long goId)
        {
            var tr = Field(TransformOf(goId));
            while (tr != null && Field(Ptr(tr["m_Father"])) is { } up) tr = up;
            return tr == null ? "" : NameOfGameObject(Ptr(tr["m_GameObject"]));
        }

        /// <summary>Transform の木をたどり、開け閉めのアニメーション（OpenDoorAnim・CloseDoorAnim）を持つ部品を集める</summary>
        void WalkDoors(long trId, string path, bool isRoot, List<DoorPart> outp)
        {
            if (Field(trId) is not { } tr) return;
            var goId = Ptr(tr["m_GameObject"]);
            var here = isRoot ? "" : path.Length == 0 ? NameOfGameObject(goId) : path + "/" + NameOfGameObject(goId);
            foreach (var c in Components(goId))
            {
                if (TypeOf(c) != (int)AssetClassID.MonoBehaviour || Field(c) is not { } mb) continue;
                if (mb["OpenDoorAnim"].IsDummy || mb["CloseDoorAnim"].IsDummy) continue;   // PlainDoor とその派生だけ
                var srId = Components(goId).FirstOrDefault(x => TypeOf(x) == (int)AssetClassID.SpriteRenderer);
                if (Field(srId) is not { } sr) continue;
                SpriteImage? Last(AssetTypeValueField anim) => Field(Ptr(anim)) is { } clip && AnimationClips.LastSprite(clip) is var sp and not 0 ? b.Sprite(sp) : null;
                if (Last(mb["OpenDoorAnim"]) is not { } open || Last(mb["CloseDoorAnim"]) is not { } closed) continue;
                outp.Add(new DoorPart(here, ScaleOf(goId), sr["m_FlipX"].AsBool, sr["m_FlipY"].AsBool, open, closed));
            }
            foreach (var child in Items(tr["m_Children"])) WalkDoors(Ptr(child), here, false, outp);
        }

        List<TaskData> Tasks(AssetTypeValueField list)
        {
            var outp = new List<TaskData>();
            foreach (var p in Items(list))
            {
                if (Field(Ptr(p)) is not { } t) continue;
                var minigame = Field(Ptr(t["MinigamePrefab"])) is { } mg ? NameOfGameObject(Ptr(mg["m_GameObject"])) : "";
                outp.Add(new TaskData(NameOfGameObject(Ptr(t["m_GameObject"])), ScriptOf(t), enums.Task(t["TaskType"].AsLong),
                    enums.System(t["StartAt"].AsLong), t["MaxStep"].AsInt, minigame));
            }
            return outp;
        }

        /// <summary>Transform の木を深さ優先でたどり（GetComponentsInChildren と同じ順）、コンソールを集める。path は船からの道のり</summary>
        void Walk(long trId, string path, bool isRoot, List<ConsoleData> outp)
        {
            if (Field(trId) is not { } tr) return;
            var goId = Ptr(tr["m_GameObject"]);
            var here = isRoot ? "" : path.Length == 0 ? NameOfGameObject(goId) : path + "/" + NameOfGameObject(goId);
            foreach (var c in Components(goId))
            {
                if (TypeOf(c) != (int)AssetClassID.MonoBehaviour || Field(c) is not { } mb) continue;
                if (mb["ConsoleId"].IsDummy || mb["TaskTypes"].IsDummy || mb["Image"].IsDummy) continue;   // Console とその派生だけ
                outp.Add(Console(mb, here, goId));
            }
            foreach (var child in Items(tr["m_Children"])) Walk(Ptr(child), here, false, outp);
        }

        ConsoleData Console(AssetTypeValueField c, string path, long goId)
        {
            // 画像は Image（無ければ同じ GameObject の SpriteRenderer）。拡大は、描いている GameObject（コンソールの子のこともある）の lossyScale
            var srId = Ptr(c["Image"]);
            if (srId == 0) srId = Components(goId).FirstOrDefault(x => TypeOf(x) == (int)AssetClassID.SpriteRenderer);
            SpriteImage? image = null;
            if (Field(srId) is { } sr && b.Sprite(Ptr(sr["m_Sprite"])) is { } sp)
                image = sp with { Scale = ScaleOf(Ptr(sr["m_GameObject"])) };
            return new ConsoleData(path, ScriptOf(c), c["ConsoleId"].AsInt, enums.System(c["Room"].AsLong),
                Items(c["TaskTypes"]).Select(t => enums.Task(t.AsLong)).ToList(),
                Items(c["ValidTasks"]).Select(v => new ValidTask(enums.Task(v["taskType"].AsLong), v["taskStep"]["min"].AsInt, v["taskStep"]["max"].AsInt)).ToList(),
                c["usableDistance"].AsFloat, c["onlyFromBelow"].AsBool, c["onlySameRoom"].AsBool, c["checkWalls"].AsBool, image);
        }

        /// <summary>GameObject の lossyScale の x（親の拡大をすべて掛ける）</summary>
        float ScaleOf(long goId)
        {
            float s = 1f;
            for (var tr = Field(TransformOf(goId)); tr != null; tr = Field(Ptr(tr["m_Father"])))
                s *= tr["m_LocalScale"]["x"].AsFloat;
            return s;
        }
    }
}
