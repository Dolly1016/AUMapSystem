using System.Text.Json.Nodes;
using System.Text.Json;
using AUMapSystem.Core;
using AUMapSystem.Imaging;
using AssetsTools.NET.Extra;
using AssetsTools.NET;

namespace AUMapSystem.Game;

/// <summary>
/// エディタ用のゲームのデータ（GameData）を取り出す:
///   言語             referencedatagroup の bundle の言語の MonoBehaviour（Name = その言語での名前、languageID = SupportedLangs、Data = 訳の TextAsset）。
///                    言語は SupportedLangs の名前で書く（プラグインが今の言語を languageID.ToString() で引くのと同じ）
///   部屋の種類の訳   言語ごとの TextAsset（行は「キー\t訳」）から、SystemTypes の名前と同じキーの行（ゲームも SystemTypes を同じ名前の StringNames で訳す）
///   人数の印         initialmaps の bundle の CounterArea（アドミンの部屋ごとの人数）の pool の PooledIcon の画像（playerVoteResults）を、
///                    ゲームのプレイヤーの色付けと同じ決まり（R = 体の色、B = 影の色、G = バイザーの色）で黄色にした物
///   ドアの画像           Polus のドアの部品ごとの、開き切った画像・閉じ切った画像と縮尺（ShipReader.PolusDoors）
/// </summary>
public static class GameDataReader
{
    /// <summary>黄色（Palette.PlayerColors[5]・ShadowColors[5]）とバイザー（Palette.VisorColor）</summary>
    static readonly byte[] Body = { 246, 246, 87 }, Shadow = { 195, 136, 34 }, Visor = { 149, 202, 220 };

    public static (JsonObject Json, Rgba8Image? Icon) Read(GameFiles files, GameEnums enums, Action<string> log)
    {
        var (languages, types) = Translations(files, enums, log);
        var json = new JsonObject { ["format"] = "aumap.gamedata/2", ["game"] = files.Root, ["languages"] = languages, ["systemTypes"] = types };
        Rgba8Image? icon = null;
        try { icon = CountIcon(files, log); }
        catch (Exception e) { log(UiText.T("gameImport.iconFailed", new { error = e.Message })); }
        return (json, icon);
    }

    static (JsonArray Languages, JsonObject Types) Translations(GameFiles files, GameEnums enums, Action<string> log)
    {
        var dir = Path.GetDirectoryName(files.MapsBundle)!;
        var bundle = Directory.GetFiles(dir, "referencedatagroup*.bundle").OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault();
        var outp = new JsonObject();
        var languages = new JsonArray();
        if (bundle == null) { log(UiText.T("gameImport.noTranslationBundle")); return (languages, outp); }
        var keys = enums.SystemTypes.Values.ToHashSet();
        var langs = new SortedDictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var am = new AssetsManager();
        try
        {
            var bun = am.LoadBundleFile(bundle, true);
            var inst = am.LoadAssetsFileFromBundle(bun, 0, false);
            // 言語: 訳の TextAsset の pathId → (SupportedLangs の名前, 番号, その言語での名前)
            var langOf = new Dictionary<long, (string Id, long Value, string Native)>();
            foreach (var info in inst.file.GetAssetsOfType(AssetClassID.MonoBehaviour))
            {
                AssetTypeValueField mb;
                try { mb = am.GetBaseField(inst, info); } catch (Exception) { continue; }
                if (mb["languageID"].IsDummy || mb["Data"].IsDummy || mb["Name"].IsDummy) continue;   // 言語だけ
                long v = mb["languageID"].AsLong;
                var id = enums.Languages != null && enums.Languages.TryGetValue(v, out var n) ? n : mb["m_Name"].AsString;
                langOf[mb["Data"]["m_PathID"].AsLong] = (id, v, mb["Name"].AsString);
            }
            foreach (var (id, v, native) in langOf.Values.OrderBy(x => x.Value))
                languages.Add(new JsonObject { ["id"] = id, ["value"] = v, ["name"] = native });
            foreach (var info in inst.file.GetAssetsOfType(AssetClassID.TextAsset))
            {
                if (!langOf.TryGetValue(info.PathId, out var lang)) continue;   // 言語の訳だけ（Censor・クレジットは除く）
                var f = am.GetBaseField(inst, info);
                var name = lang.Id;
                var text = System.Text.Encoding.UTF8.GetString(f["m_Script"].AsByteArray);
                var map = new Dictionary<string, string>();
                foreach (var line in text.Split('\n'))
                {
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    var key = line[..tab];
                    if (keys.Contains(key)) map[key] = line[(tab + 1)..].TrimEnd('\r');
                }
                if (map.Count > 0) langs[name] = map;
            }
        }
        finally { am.UnloadAll(true); }
        foreach (var key in keys.OrderBy(x => x, StringComparer.Ordinal))
        {
            var o = new JsonObject();
            foreach (var (lang, map) in langs)
                if (map.TryGetValue(key, out var t)) o[lang] = t;
            if (o.Count > 0) outp[key] = o;
        }
        log(UiText.T("gameImport.languages", new { n = languages.Count, list = string.Join("・", languages.Select(l => l!["id"]!.GetValue<string>())) }));
        log(UiText.T("gameImport.systemTypes", new { n = outp.Count, langs = langs.Count }));
        return (languages, outp);
    }

    static Rgba8Image? CountIcon(GameFiles files, Action<string> log)
    {
        var raw = ShipReader.CountIcon(files.MapsBundle, log);
        if (raw == null) return null;
        var im = new Rgba8Image(raw.Width, raw.Height);
        for (int i = 0; i < raw.Data.Length; i += 4)
        {
            double r = raw.Data[i] / 255.0, g = raw.Data[i + 1] / 255.0, b = raw.Data[i + 2] / 255.0;
            for (int c = 0; c < 3; c++)
                im.Data[i + c] = (byte)Math.Clamp(Math.Round(Body[c] * r + Shadow[c] * b + Visor[c] * g), 0, 255);
            im.Data[i + 3] = raw.Data[i + 3];
        }
        log(UiText.T("gameImport.countIcon", new { w = im.Width, h = im.Height }));
        return im;
    }

    /// <summary>Polus のドアの部品（読めなければ空）</summary>
    public static List<DoorPart> Doors(GameFiles files, Action<string> log)
    {
        try
        {
            var doors = ShipReader.PolusDoors(files.MapsBundle, log);
            log(UiText.T("gameImport.doors", new { n = doors.Count, sprites = doors.SelectMany(d => new[] { d.Open.Sprite, d.Closed.Sprite }).Distinct().Count() }));
            return doors;
        }
        catch (Exception e) { log(UiText.T("gameImport.doorsFailed", new { error = e.Message })); return new(); }
    }

    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>言語・訳と、人数の印を dir に書く。前の形（ドア・ベント・移動装置の画像を、この中に分けて置いていた）のファイルは消す</summary>
    public static void Write(JsonObject json, Rgba8Image? icon, string dir)
    {
        File.WriteAllText(Path.Combine(dir, GameData.FileName), json.ToJsonString(Indented) + "\n");
        if (icon != null) File.WriteAllBytes(Path.Combine(dir, GameData.CountIconFile), Png.Encode(icon));
        foreach (var old in new[] { GameData.DoorsDir, GameData.VentsDir, GameData.TransportsDir })
        {
            File.Delete(Path.Combine(dir, old + ".json"));
            if (Directory.Exists(Path.Combine(dir, old))) Directory.Delete(Path.Combine(dir, old), true);
        }
    }

    /// <summary>ベントの画像（読めなければ空）</summary>
    public static Dictionary<string, SpriteImage> Vents(GameFiles files, Action<string> log)
    {
        try
        {
            var vents = ShipReader.Vents(files.MapsBundle, log);
            log(UiText.T("gameImport.vents", new { n = vents.Count }));
            return vents;
        }
        catch (Exception e) { log(UiText.T("gameImport.ventsFailed", new { error = e.Message })); return new(); }
    }

    /// <summary>はしご・ジップライン・移動足場の画像（読めなければ空）</summary>
    public static Dictionary<string, SpriteImage> Transports(GameFiles files, Action<string> log)
    {
        try
        {
            var sprites = ShipReader.Sprites(files.MapsBundle, TransportSprite.All.Select(s => s.Name).ToHashSet(), log);
            log(UiText.T("gameImport.transports", new { n = sprites.Count }));
            return sprites;
        }
        catch (Exception e) { log(UiText.T("gameImport.transportsFailed", new { error = e.Message })); return new(); }
    }

    /// <summary>画像の一覧（形は GameData.ReadSprites）。1 単位の画素は、船の中での縮尺を含む</summary>
    public static JsonObject SpriteParts(Dictionary<string, SpriteImage> images, string folder, GameMedia media)
    {
        var sprites = new JsonObject();
        foreach (var (name, s) in images.OrderBy(x => x.Key, StringComparer.Ordinal)) sprites[name] = Part(s, $"{folder}/{name}.png", Math.Round(s.PixelsPerUnit / Math.Abs(s.Scale), 4), media);
        return new JsonObject { ["sprites"] = sprites };
    }

    static JsonObject Part(SpriteImage s, string file, double ppu, GameMedia media)
    {
        media.Image(file, s.Image);
        return new JsonObject
        {
            ["image"] = file, ["size"] = new JsonArray(s.Image.Width, s.Image.Height), ["pivot"] = new JsonArray(Math.Round(s.PivotX, 6), Math.Round(s.PivotY, 6)), ["ppu"] = ppu,
        };
    }

    /// <summary>ドアの部品（形は GameData.ReadDoors）。部品は道のりの順、画像は名前の順（同じゲームなら同じ中身）</summary>
    public static JsonObject DoorParts(List<DoorPart> doors, GameMedia media)
    {
        var templates = new JsonObject();
        var sprites = new SortedDictionary<string, SpriteImage>(StringComparer.Ordinal);
        foreach (var d in doors.OrderBy(d => d.Path, StringComparer.Ordinal))
        {
            templates[d.Path] = new JsonObject
            {
                ["scaleX"] = Math.Round(d.ScaleX, 6), ["flipX"] = d.FlipX, ["flipY"] = d.FlipY, ["open"] = d.Open.Sprite, ["closed"] = d.Closed.Sprite,
            };
            sprites[d.Open.Sprite] = d.Open;
            sprites[d.Closed.Sprite] = d.Closed;
        }
        return new JsonObject
        {
            ["templates"] = templates, ["sprites"] = new JsonObject(sprites.Select(x => KeyValuePair.Create(x.Key, (JsonNode?)Part(x.Value, $"{GameData.DoorsDir}/{x.Key}.png", x.Value.PixelsPerUnit, media)))),
        };
    }
}
