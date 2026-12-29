using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Game;

/// <summary>ゲームから読んだ物: 一覧（pack.json の形）、画像と音、エディタ用のデータ（言語・部屋の種類の訳）、人数の印</summary>
public sealed record GameContent(JsonObject Manifest, GameMedia Media, JsonObject Data, Rgba8Image? CountIcon);

/// <summary>
/// 手元の Among Us から、アセットパック amongUs（GameAssets）の中身を取り出す。ゲームは起動しない。
///   一覧（Manifest）   ゲームの中のどのデータを使うかと、大きさ。ツールに入れる（aumap-game list。開発のときだけ作る）
///   画像と音（Media）  使う人の手元で、その人のゲームから抽出する（aumap-game import）。配布しない
/// </summary>
public static class GameImporter
{
    /// <summary>ゲームを読む。分かっている失敗は PackException（使う人に知らせる文）</summary>
    public static GameContent Read(GameFiles files, Action<string> log)
    {
        log(UiText.T("gameImport.game", new { path = files.Root }));
        var enums = GameEnums.Load(files);
        log(UiText.T("gameImport.enums", new { tasks = enums.TaskTypes.Count, systems = enums.SystemTypes.Count }));
        var media = new GameMedia();

        var consoles = ConsolePack.Build(ShipReader.Read(files.MapsBundle, enums, log), media, log);
        var objects = consoles.Objects;
        var minigames = ShipReader.Minigames(files.MapsBundle, log);
        log(UiText.T("gameImport.minigames", new { n = minigames.Count, sprites = minigames.SelectMany(m => m.Sprites).Distinct().Count() }));
        var (games, gameImages) = MinigamePack.Build(minigames);
        media.Pngs(gameImages);

        var devices = ShipReader.InvestigationDevices(files.MapsBundle, log);
        DevicePack.Add(devices, objects, media);
        log(UiText.T("gameImport.devices", new { n = devices.Count }));
        var particles = ShipReader.Particles(files.MapsBundle, log);
        ParticlePack.Add(particles, objects, media);
        log(UiText.T("gameImport.particles", new { n = particles.Count }));

        var (sounds, soundFiles) = SoundPack.Build(ShipReader.Sounds(files.MapsBundle, log), log);
        foreach (var (inner, bytes) in soundFiles) media.Sound(inner, bytes);
        log(UiText.T("gameImport.sounds", new { n = sounds[SoundAssets.Sounds]!.AsObject().Count, footsteps = sounds[SoundAssets.Footsteps]!.AsObject().Count, ambients = sounds[SoundAssets.Ambients]!.AsObject().Count }));

        var spec = SurfacePack.Spec();
        var sprites = RoomSprites.Read(files.MapsBundle, SurfacePack.Sources(spec), log);
        log(UiText.T("gameImport.rooms", new { n = sprites.Count }));
        var tiles = SurfacePack.Build(spec, sprites, log);
        log(UiText.T("gameImport.surfaces", new { n = tiles.Count }));
        var (patterns, images) = SurfacePack.Content(tiles);
        media.Pngs(images);

        var (data, icon) = GameDataReader.Read(files, enums, log);
        var vents = GameDataReader.Vents(files, log);
        var parts = new JsonObject
        {
            [GameData.DoorsDir] = GameDataReader.DoorParts(GameDataReader.Doors(files, log), media),
            [GameData.VentsDir] = GameDataReader.SpriteParts(vents, GameData.VentsDir, media),
            [GameData.TransportsDir] = GameDataReader.SpriteParts(GameDataReader.Transports(files, log), GameData.TransportsDir, media),
        };

        // ベント: 置くと、マップのベントになる（見た目と音は、マップで 1 種類）
        foreach (var (style, sprite) in parts[GameData.VentsDir]!["sprites"]!.AsObject())
        {
            var name = $"{char.ToUpperInvariant(style[0])}{style[1..]}";   // マップの名前と同じ
            media.Image((string)sprite!["image"]!, vents[style].Image, vents[style], name);
            objects[AssetPack.DerivedUid("objects", $"vents/{style}")] = new JsonObject
            {
                ["name"] = $"ベント/{name}", ["image"] = sprite["image"]!.DeepClone(), ["ppu"] = sprite["ppu"]!.DeepClone(), ["pivot"] = sprite["pivot"]!.DeepClone(),
                ["layer"] = ObjectLayers.Back, [VentStyles.AssetKey] = style,
            };
        }

        var manifest = new JsonObject
        {
            ["format"] = "aumap.pack/1", ["id"] = GameAssets.Id, ["version"] = GameAssets.Version,
            ["name"] = new JsonObject { ["English"] = "Among Us", ["Japanese"] = "Among Us" }, ["author"] = "Innersloth",
            ["patterns"] = patterns, ["doors"] = Doors(), ["objects"] = Items(objects), ["tasks"] = Items(consoles.Tasks), [MinigameInfo.Section] = games,
        };
        foreach (var (section, items) in sounds.ToList()) { sounds.Remove(section); manifest[section] = items; }
        manifest[GameData.PartsSection] = parts;
        manifest[GameAssets.MediaSection] = Items(media.Index);
        return new GameContent(manifest, media, data, icon);
    }

    static JsonObject Items(SortedDictionary<string, JsonObject> items) => new(items.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));

    /// <summary>ドアのアセット（部品の道のり template で、ゲームのドアを指す）</summary>
    static JsonObject Doors()
    {
        static JsonObject Door(string kind, double width, double wallHeight, string template) => new() { ["kind"] = kind, ["width"] = width, ["wallHeight"] = wallHeight, ["template"] = template };
        var glass = Door(DoorKinds.Front, 2.4, 0.7, ShipDoor.MiraGlass);
        glass["shadow"] = false;
        var side = Door(DoorKinds.Side, 0.8, 0.7, ShipDoor.AirshipSide);
        side["scaleX"] = 0.62;   // 画像の幅は Airship の壁の厚さ（0.36）。ふつうの壁（0.3）に合わせる
        return new JsonObject
        {
            ["polusFront"] = Door(DoorKinds.Front, 1.3, 0.7, GameData.FrontDoorPath), ["polusSide"] = Door(DoorKinds.Side, 1.3, 0.7, GameData.SideDoorPath),
            ["airshipFront"] = Door(DoorKinds.Front, 1.3, 0.7, ShipDoor.AirshipFront), ["airshipSide"] = side,
            ["airshipElectricalFront"] = Door(DoorKinds.Front, 1.3, 0.7, ShipDoor.AirshipElectricalFront), ["airshipElectricalSide"] = Door(DoorKinds.Side, 0.7, 0.7, ShipDoor.AirshipElectricalSide),
            ["miraGlass"] = glass,
        };
    }

    /// <summary>抽出する: 画像と音・エディタ用のデータを dir（GameData.Dir）に書く。読み終えてから書くので、途中で失敗しても、前に抽出した物が残る</summary>
    public static void Extract(GameFiles files, string dir, Action<string> log)
    {
        var content = Read(files, log);
        Directory.CreateDirectory(dir);
        string media = Path.Combine(dir, "media"), next = media + ".new", old = media + ".old";
        foreach (var d in new[] { next, old }) if (Directory.Exists(d)) Directory.Delete(d, true);
        foreach (var folder in content.Media.Files.Keys.Select(f => Path.GetDirectoryName(Path.Combine(next, f))!).Distinct()) Directory.CreateDirectory(folder);
        Parallel.ForEach(content.Media.Files, f => File.WriteAllBytes(Path.Combine(next, f.Key), f.Value));
        File.WriteAllText(Path.Combine(next, GameAssets.StampFile), files.Stamp.ToJsonString());
        if (Directory.Exists(media)) Directory.Move(media, old);
        Directory.Move(next, media);
        if (Directory.Exists(old)) Directory.Delete(old, true);
        GameDataReader.Write(content.Data, content.CountIcon, dir);
        log(UiText.T("gameImport.done"));
    }
}
