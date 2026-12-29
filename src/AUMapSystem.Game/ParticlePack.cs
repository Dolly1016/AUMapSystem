using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Game;

/// <summary>ゲームの煙などのパーティクル 1 つ（ParticleSystem の設定と、粒の画像）</summary>
public sealed record ParticleData(string Map, string Path, SpriteImage Texture, JsonObject Settings);

/// <summary>パーティクルを、オブジェクトのアセットにする。粒の画像を image に、動きの設定を particles に書く（ParticleSpec）</summary>
public static class ParticlePack
{
    /// <summary>使う物: マップ・船からの道のり・表示名</summary>
    public static readonly (string Ship, string Path, string Name)[] Sources =
    [
        ("PolusShip", "LowerDecon/ParticlesLeft", "煙/除染室の煙（Polus）"),
        ("MiraShip", "Decontam/ParticleCollection/ParticlesLeft", "煙/除染室の煙（MIRA HQ）"),
        ("Airship", "HallwayMain/ShowerParticles", "煙/シャワーの湯気（Airship）"),
    ];

    public static void Add(List<ParticleData> particles, SortedDictionary<string, JsonObject> objects, GameMedia media)
    {
        foreach (var p in particles)
        {
            var inner = $"{AssetPack.PrivateFolder}particles/{ConsolePack.Sanitize(p.Texture.Sprite)}.png";
            media.Image(inner, p.Texture.Image, p.Texture, p.Map);   // ゲームでは、スプライトではなくテクスチャとして探す
            var source = Sources.First(s => s.Path == p.Path);
            objects[AssetPack.DerivedUid("objects", $"particles/{p.Map}/{p.Path}")] = new JsonObject
            {
                ["name"] = source.Name, ["image"] = inner, ["ppu"] = p.Texture.Image.Width, ["pivot"] = new JsonArray(0.5, 0.5), ["layer"] = ObjectLayers.Front,
                [ParticleSpec.Key] = p.Settings, ["source"] = new JsonObject { ["map"] = p.Map, ["path"] = p.Path },
            };
        }
    }
}
