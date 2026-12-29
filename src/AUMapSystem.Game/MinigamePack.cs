using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Game;

/// <summary>ミニゲームのプレハブ 1 つ: 使っているタスク（Special は、サボタージュの復旧のタスク）と、プレハブが使うスプライト</summary>
public sealed record MinigameData(string Prefab, string Class, string Map, int MapId, string Task, bool Special, List<SpriteImage> Sprites);

/// <summary>
/// アセットパック amongUsMinigames（ゲームのミニゲーム）を作る。
///   pack.json の minigames   プレハブの名前: {"class", "prefab", "source": {"map", "mapId", "task", "special"}, "sprites": {スプライトの名前: {"image", "size", "ppu", "pivot"}}}
///   private/minigames/       スプライトの画像（同じ画像は 1 枚。一覧に出さない）
/// </summary>
public static class MinigamePack
{
    public static (JsonObject Items, SortedDictionary<string, byte[]> Files) Build(List<MinigameData> minigames)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var paths = new Dictionary<SpriteImage, string>(ReferenceEqualityComparer.Instance);
        string PathOf(SpriteImage s)
        {
            if (paths.TryGetValue(s, out var p)) return p;
            var name = new string(s.Sprite.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray());
            p = $"{AssetPack.PrivateFolder}minigames/{name}.png";
            for (int i = 2; files.ContainsKey(p); i++) p = $"{AssetPack.PrivateFolder}minigames/{name}_{i}.png";
            files[p] = Png.Encode(s.Image);
            return paths[s] = p;
        }
        var items = new JsonObject();
        foreach (var m in minigames)
        {
            var name = items.ContainsKey(m.Prefab) ? $"{m.Prefab} ({m.Map})" : m.Prefab;
            if (items.ContainsKey(name)) continue;
            items[name] = new JsonObject
            {
                ["class"] = m.Class, ["prefab"] = m.Prefab,
                ["source"] = new JsonObject { ["map"] = m.Map, ["mapId"] = m.MapId, ["task"] = m.Task, ["special"] = m.Special },
                ["sprites"] = new JsonObject(m.Sprites.Select(s => KeyValuePair.Create(s.Sprite, (JsonNode?)new JsonObject
                {
                    ["image"] = PathOf(s), ["size"] = new JsonArray(s.Image.Width, s.Image.Height), ["ppu"] = s.PixelsPerUnit, ["pivot"] = new JsonArray(Math.Round(s.PivotX, 4), Math.Round(s.PivotY, 4)),
                }))),
            };
        }
        return (items, files);
    }
}
