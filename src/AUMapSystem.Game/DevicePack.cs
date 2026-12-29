using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Game;

/// <summary>
/// 船に置いてある調べる装置（緊急ボタン・アドミン・カメラのモニター・カメラ・バイタル）の画像から、アセットパック amongUs の装置を作る。
///   pack.json の objects   "&lt;マップ&gt;/&lt;スプライト名&gt;": {"image", "ppu", "pivot", "device": {"kind", 設定…, "activeImage"（使っている間のカメラの画像）}, "source"}
/// </summary>
public static class DevicePack
{
    public static void Add(List<DeviceData> devices, SortedDictionary<string, JsonObject> objects, GameMedia images)
    {
        foreach (var d in devices)
        {
            var key = d.Map.ToLowerInvariant();
            var name = $"{key}/{ConsolePack.Sanitize(d.Image.Sprite)}";
            if (objects.ContainsKey(name)) continue;
            var item = ConsolePack.Picture(d.Image, d.Map, name, images);
            var device = new JsonObject { ["kind"] = d.Kind };
            if (d.UsableDistance is { } reach) device["usableDistance"] = Math.Round(reach, 4);
            if (d.OnlyFromBelow) device["onlyFromBelow"] = true;
            if (d.Screen != null) device["screen"] = d.Screen;
            // 点滅の画像は、消えている画像と同じ縮尺・基準点で描く
            if (d.Active is { } active) device["activeImage"] = (string)ConsolePack.Picture(active, d.Map, $"{key}/{ConsolePack.Sanitize(active.Sprite)}", images)["image"]!;
            item["device"] = device;
            item["source"] = new JsonObject { ["map"] = d.Map, ["device"] = d.Path, ["sprite"] = d.Image.Sprite };
            objects[name] = item;
        }
    }
}
