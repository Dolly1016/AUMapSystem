using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using SkiaSharp;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>景色の画像。Shown は表示する物（ゲームの画像も入る）、Files は書き出す物、Game はゲームの画像を使う物の説明（目録の gameImages）</summary>
public sealed class SceneryImageSet
{
    public Dictionary<string, Rgba8Image> Shown { get; } = new();
    public Dictionary<string, Rgba8Image> Files { get; } = new();
    public Dictionary<string, JsonObject> Game { get; } = new();
}

/// <summary>
/// 景色（雲・星・雪）の出力。粒の画像は、景色ごとに 1 枚（Scenery_&lt;UID&gt;.png）に並べる（ゲームで 1 つのメッシュとして描くため）。
///   目録の scenery: {"items": [SceneryOutput…（奥から手前の z）], "indoors": 建物の中の範囲（輪の並び。中に入っている輪は穴）}
/// </summary>
public static class SceneryBuilder
{
    /// <summary>いちばん奥と、プレイヤーの手前の z</summary>
    public const double BackZ = 50, FrontZ = -8;
    const double Step = 0.01;
    const int MaxCell = 1024, RowWidth = 2048, Gap = 2, PixelsPerUnit = 100;

    /// <param name="middleZ">「背景の手前」の z（この値から、手前へ重ねる）</param>
    public static JsonObject? Build(MapProject project, double middleZ, double middleStep, G buildings, SceneryImageSet images)
    {
        var list = project.Map.Scenery ?? [];
        var items = new JsonArray();
        bool hides = false;
        for (int k = 0; k < list.Count; k++)
        {
            if (SceneryInfo.Of(list[k]) is not { } info || Pictures(project, info) is not { Count: > 0 } pictures) continue;
            double z = info.Place switch { SceneryPlaces.Back => BackZ + k * Step, SceneryPlaces.Middle => middleZ + k * middleStep / list.Count, _ => FrontZ + k * Step };
            var file = $"Scenery_{info.Spec.Id}.png";
            var (sheet, own, game, cells) = Sheet(pictures, info.Field(1).SizeMax);
            images.Shown[file] = sheet;
            if (own != null) images.Files[file] = own;
            if (game != null) images.Game[file] = game;
            items.Add(SceneryOutput.Write(info, z, file, cells));
            hides |= info.HideIndoors;
        }
        if (items.Count == 0) return null;
        var o = new JsonObject { ["items"] = items };
        if (hides) o["indoors"] = new JsonArray(AUMapSystem.Geometry.Shapes.Polys(buildings).SelectMany(p => p.InteriorRings.Prepend(p.ExteriorRing))
            .Select(r => (JsonNode)new JsonArray(r.Coordinates.SkipLast(1).SelectMany(c => new[] { c.X, c.Y }).Select(v => (JsonNode)Math.Round(v, 3)).ToArray())).ToArray());
        return o;
    }

    static List<(SKImage Image, GameImage? Game)> Pictures(MapProject project, SceneryInfo info)
    {
        if (info.Spec.Images is not { Count: > 0 } own) return SceneryShapes.Draw(info.Kind.Id, info.Shape, (int)Math.Clamp(info.Field(1).SizeMax * PixelsPerUnit, 32, MaxCell)).Select(p => (p, (GameImage?)null)).ToList();
        return own.Select(r => project.AssetType("objects", r)).Select(a => a is var (pack, def) && (string?)def["image"] is { } inner ? (Bytes: pack.Read(inner), Game: pack.Game(inner)) : default)
            .Where(x => x.Bytes != null).Select(x => (Image(Png.Decode(x.Bytes!)), x.Game)).ToList();
    }

    internal static SKImage Image(Rgba8Image i)
    {
        var pin = GCHandle.Alloc(i.Data, GCHandleType.Pinned);
        try
        {
            // 縮めるときに、透明な画素の色が縁に混ざらないように、不透明度を掛けた色にしておく
            using var plain = SKImage.FromPixelCopy(new SKImageInfo(i.Width, i.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul), pin.AddrOfPinnedObject());
            using var bitmap = new SKBitmap(new SKImageInfo(i.Width, i.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
            plain.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0);
            return SKImage.FromBitmap(bitmap);
        }
        finally { pin.Free(); }
    }

    /// <summary>画像を 1 枚に並べる。Own は、ゲームの画像を除いた物（ゲームの画像だけなら null）、Game は、ゲームの画像を描く所（GameImages）。ゲームで見える大きさより細かい画像は、縮める</summary>
    static (Rgba8Image Sheet, Rgba8Image? Own, JsonObject? Game, List<SceneryCell> Cells) Sheet(List<(SKImage Image, GameImage? Game)> pictures, double size)
    {
        double widest = pictures.Max(p => p.Image.Width), scale = Math.Min(1, Math.Clamp(size * PixelsPerUnit, 32, MaxCell) / widest);
        var places = new List<SKRectI>();
        int x = Gap, y = Gap, row = 0, w = 0;
        foreach (var (p, _) in pictures)
        {
            int pw = Math.Max(1, (int)Math.Round(p.Width * scale)), ph = Math.Max(1, (int)Math.Round(p.Height * scale));
            if (x > Gap && x + pw + Gap > RowWidth) (x, y, row) = (Gap, y + row + Gap, 0);
            places.Add(SKRectI.Create(x, y, pw, ph));
            (x, row) = (x + pw + Gap, Math.Max(row, ph));
            w = Math.Max(w, x);
        }
        int h = y + row + Gap;
        Rgba8Image Draw(bool all)
        {
            using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            for (int i = 0; i < places.Count; i++)
                if (all || pictures[i].Game == null) canvas.DrawImage(pictures[i].Image, places[i], new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return Read(bitmap);
        }
        var sheet = Draw(true);
        var own = pictures.All(p => p.Game == null) ? sheet : pictures.All(p => p.Game != null) ? null : Draw(false);
        JsonObject? game = null;
        if (pictures.Any(p => p.Game != null))
        {
            game = new JsonObject
            {
                ["size"] = new JsonArray(w, h),
                ["pieces"] = new JsonArray(pictures.Zip(places).Where(p => p.First.Game != null).Select(p => (JsonNode)GameImages.Piece(p.First.Game!, p.Second.Left, p.Second.Top, p.Second.Width, p.Second.Height)).ToArray()),
            };
            if (own != null) game["base"] = true;
        }
        foreach (var p in pictures) p.Image.Dispose();
        return (sheet, own, game, places.Select(r => new SceneryCell((double)r.Left / w, (double)r.Top / h, (double)r.Right / w, (double)r.Bottom / h, r.Width / (widest * scale), r.Height / (widest * scale))).ToList());
    }

    internal static Rgba8Image Read(SKBitmap bitmap)
    {
        var bytes = new byte[bitmap.Width * bitmap.Height * 4];
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try { bitmap.PeekPixels().ReadPixels(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul), pin.AddrOfPinnedObject(), bitmap.Width * 4); }
        finally { pin.Free(); }
        return new Rgba8Image(bitmap.Width, bitmap.Height, bytes);
    }

    /// <summary>色を掛けた画像</summary>
    public static Rgba8Image Tint(Rgba8Image image, string color)
    {
        var c = MapColor.Parse(color, "#FFFFFF");
        var data = (byte[])image.Data.Clone();
        for (int i = 0; i < data.Length; i++) data[i] = (byte)Math.Round(data[i] * Math.Clamp(c[i % 4], 0f, 1f));
        return new Rgba8Image(image.Width, image.Height, data);
    }
}
