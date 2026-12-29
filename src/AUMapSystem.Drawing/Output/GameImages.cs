using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>
/// ゲームの画像を使う、出力の画像（目録の gameImages）。画像のファイルは書かず、プラグインが、実行時にゲームのスプライトから作る。
///   {"size": [幅, 高さ], "pieces": [{"map", "sprite", "native": [もとの幅, 高さ], "rect": [x, y, 幅, 高さ]}], "base": true, "mask", "front", "whole", "flipX"}
///   base   同じ名前の画像のファイルの上に描く（景色の画像に、自分の画像とゲームの画像が混ざっているとき）
///   mask   前面マスク（濃さを不透明度にした画像）。front なら前面の側、無ければ残り
/// </summary>
public static class GameImages
{
    public static JsonObject Piece(GameImage g, int x, int y, int w, int h) => new()
    {
        ["map"] = g.Map, ["sprite"] = g.Sprite, ["native"] = new JsonArray(g.Width, g.Height), ["rect"] = new JsonArray(x, y, w, h),
    };

    /// <summary>オブジェクトの画像。ゲームの画像でなければ null</summary>
    public static JsonObject? Of(ObjectImage image)
    {
        if (image.Pack.Game(image.Inner) is not { } g || image.Pack.ImageSize(image.Inner) is not var (w, h)) return null;
        var o = new JsonObject { ["size"] = new JsonArray(w, h), ["pieces"] = new JsonArray(Piece(g, 0, 0, w, h)) };
        if (image.Part is { } part)
        {
            o["mask"] = image.MaskFile;
            if (part.Front) o["front"] = true;
            if (part.Whole) o["whole"] = true;
        }
        if (image.FlipX) o["flipX"] = true;
        return o;
    }

    /// <summary>マスクを、画像の大きさの PNG にした物</summary>
    public static byte[] Mask(ObjectImage image)
    {
        var (w, h) = image.Pack.ImageSize(image.Inner)!.Value;
        var m = new Rgba8Image(w, h);
        for (int i = 0; i < w * h; i++) m.Data[i * 4 + 3] = (byte)Math.Round(image.Part!.Mask.At((i % w + 0.5) * image.Part.Mask.Width / w, (i / w + 0.5) * image.Part.Mask.Height / h) * 255);
        return Png.Encode(m);
    }
}
