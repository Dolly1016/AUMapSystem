using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Game;

/// <summary>抽出した画像と音。Index は、一覧（pack.json の media）に書く、大きさとゲームの中の名前</summary>
public sealed class GameMedia
{
    public SortedDictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, JsonObject> Index { get; } = new(StringComparer.Ordinal);

    /// <summary>画像。実行時にゲームから探せる物は、もとのスプライト（sprite）とマップも書く</summary>
    public void Image(string inner, Rgba8Image image, SpriteImage? sprite = null, string? map = null)
    {
        Files[inner] = Png.Encode(image);
        var o = Index[inner] = new JsonObject { ["size"] = new JsonArray(image.Width, image.Height) };
        if (sprite != null) (o["sprite"], o["native"], o["map"]) = (sprite.Sprite, new JsonArray(sprite.Image.Width, sprite.Image.Height), map);
    }

    public void Sound(string inner, byte[] data) { Files[inner] = data; Index[inner] = new JsonObject(); }

    /// <summary>PNG になっている画像</summary>
    public void Pngs(IEnumerable<KeyValuePair<string, byte[]>> files) { foreach (var (inner, bytes) in files) Image(inner, Png.Decode(bytes)); }
}
