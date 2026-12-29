using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;
using AUMapSystem.Drawing;

namespace AUMapSystem.Game;

/// <summary>作るパックの中身（目録の objects / tasks と、画像のファイル）</summary>
public sealed record PackContent(SortedDictionary<string, JsonObject> Objects, SortedDictionary<string, JsonObject> Tasks);

/// <summary>
/// 船の中身から、アセットパック amongUs のコンソールとタスクを作る。
///   objects/&lt;マップ&gt;/&lt;スプライト名&gt;.png   コンソールの画像（マップごとに、同じスプライトは 1 枚）。Airship の画像は 0.7 倍に縮める
///                                       （Airship の船は 0.7 倍で置かれていて、画像は 1 ワールド単位あたり約 143 画素。縮めると、ほかのマップと同じ約 100 画素）
///   pack.json の objects   "&lt;マップ&gt;/&lt;スプライト名&gt;": {"image", "ppu"（船の中の拡大を含めた 1 ワールド単位あたりの画素）, "pivot"（左下からの割合）,
///                                       "console"（そのスプライトを使う最初のコンソールの設定。置くときの既定値）, "source"}
///   pack.json の tasks     "&lt;マップ&gt;/&lt;タスク名&gt;": {"map", "mapId", "task", "taskType", "length"（common / long / short）, "maxStep", "minigame", "class"}
/// </summary>
public static class ConsolePack
{
    const double AirshipScale = 0.7;

    public static PackContent Build(List<ShipData> ships, GameMedia images, Action<string> log)
    {
        var objects = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
        var tasks = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var s in ships)
        {
            var key = s.Map.ToLowerInvariant();
            foreach (var (list, length) in new[] { (s.Common, "common"), (s.Long, "long"), (s.Short, "short") })
                foreach (var t in list)
                    tasks[$"{key}/{t.Name}"] = new JsonObject
                    {
                        ["map"] = s.Map, ["mapId"] = s.MapId, ["task"] = t.Name, ["taskType"] = t.TaskType, ["length"] = length,
                        ["maxStep"] = t.MaxStep, ["minigame"] = t.Minigame, ["class"] = t.Class,
                    };
            foreach (var c in s.Consoles)
            {
                if (c.Image is not { } img) continue;
                var spriteKey = Sanitize(img.Sprite);
                var name = $"{key}/{spriteKey}";
                if (objects.ContainsKey(name)) continue;
                var item = objects[name] = Picture(img, s.Map, name, images);
                item["console"] = new JsonObject
                {
                    ["taskTypes"] = new JsonArray(c.TaskTypes.Select(x => (JsonNode)x).ToArray()),
                    ["validTasks"] = new JsonArray(c.ValidTasks.Select(v => (JsonNode)new JsonObject { ["taskType"] = v.TaskType, ["steps"] = new JsonArray(v.Min, v.Max) }).ToArray()),
                    ["consoleId"] = c.ConsoleId,
                    ["usableDistance"] = Math.Round(c.UsableDistance, 4),
                    ["checkWalls"] = c.CheckWalls, ["onlyFromBelow"] = c.OnlyFromBelow, ["onlySameRoom"] = c.OnlySameRoom,
                };
                item["source"] = new JsonObject { ["map"] = s.Map, ["console"] = c.Path, ["class"] = c.Class, ["room"] = c.Room, ["sprite"] = img.Sprite };
            }
            log(UiText.T("gameImport.consoleImages", new { map = s.Map, n = objects.Keys.Count(k => k.StartsWith(key + "/", StringComparison.Ordinal)) }));
        }
        return new PackContent(objects, tasks);
    }

    /// <summary>オブジェクトのアセットの、画像の項目（image・ppu・pivot）。画像は images に足す</summary>
    internal static JsonObject Picture(SpriteImage img, string map, string name, GameMedia images)
    {
        var im = img.Image;
        double ppu = img.PixelsPerUnit / Math.Abs(img.Scale);
        if (map == "Airship")
        {
            im = Raster.ResizeLanczos(im, Math.Max(1, (int)Math.Round(im.Width * AirshipScale)), Math.Max(1, (int)Math.Round(im.Height * AirshipScale)));
            ppu *= AirshipScale;
        }
        var inner = $"objects/{name}.png";
        images.Image(inner, im, img, map);
        return new JsonObject { ["image"] = inner, ["ppu"] = Math.Round(ppu, 3), ["pivot"] = new JsonArray(Math.Round(img.PivotX, 4), Math.Round(img.PivotY, 4)) };
    }

    internal static string Sanitize(string s) => new(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray());
}
