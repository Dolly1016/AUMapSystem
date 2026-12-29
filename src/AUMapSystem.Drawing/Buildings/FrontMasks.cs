using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Drawing;

/// <summary>前面マスクで分けた画像の片側（Front なら前面、そうでなければ残り）。マスクは、画像の全体に重ねる</summary>
/// <param name="Whole">残りの、塗った所の内側も除かない（近づいたときに縁取りを出す物）</param>
public sealed record FrontPart(FrontMaskImage Mask, bool Front, bool Whole)
{
    public Rgba8Image Of(Rgba8Image image)
    {
        double sx = (double)Mask.Width / image.Width, sy = (double)Mask.Height / image.Height;
        return FrontMaskImage.Part(image, (x, y) => Mask.At((x + 0.5) * sx, (y + 0.5) * sy), Front, Whole);
    }
}

/// <summary>前面マスクを読んで、柵のレイヤーを分ける</summary>
public static class FrontMasks
{
    /// <summary>塗った所の z</summary>
    /// <param name="just">ジャストの z</param>
    /// <param name="origin">マスクの y の原点（ワールドの y）</param>
    internal static double Z(FrontMask? mask, double just, double origin) => FrontMaskDepths.Of(mask) switch
    {
        FrontMaskDepths.Just => just,
        FrontMaskDepths.At => mask!.Y is { } y ? (origin + y) / 1000 : just,
        _ => ObjectsBuilder.FrontZ + just,
    };

    /// <summary>マスク画像を読む（pack が null なら、プロジェクトの中）。何も塗っていなければ null。読めなければ、診断を出して null</summary>
    public static FrontMaskImage? Read(MapProject project, AssetPack? pack, string file, DiagnosticLog diags, string source, string pointer)
    {
        try
        {
            FrontMaskImage mask;
            if (pack == null && project.Files.Draft<MaskImage>(file) is { } draft) mask = FrontMaskImage.Of(draft);
            else if ((pack == null ? project.Files.Read(file) : pack.Read(file)) is { } bytes) mask = FrontMaskImage.Open(bytes, file);
            else
            {
                // カスタムのマスク画像が無いことは、参照の検査で知らせている
                if (pack != null) diags.Add(DiagnosticCode.FrontMaskImageInvalid, source, pointer + "/frontMask", new { image = file, error = UiText.T("ObjectsBuilder.Build.3") });
                return null;
            }
            return mask.Painted == null ? null : mask;
        }
        catch (Exception e) when (Faults.IsLibrary(e))
        {
            diags.Add(DiagnosticCode.FrontMaskImageInvalid, source, pointer + "/frontMask", new { image = file, error = e.Message });
            return null;
        }
    }

    /// <summary>柵のレイヤーを、残りと前面に分ける。前面の画像は、塗った範囲だけにする。塗った範囲がレイヤーの外なら、そのまま</summary>
    /// <param name="x0">マスク画像の左下（ワールド）</param>
    /// <param name="z">塗った所の z</param>
    internal static IEnumerable<BuiltObject> Split(BuiltObject layer, FrontMaskImage mask, double x0, double y0, double maskPpu, double z)
    {
        double At(string key, int i) => layer.Output[key]![i]!.GetValue<double>();
        double ppu = layer.Output["ppu"]!.GetValue<double>(), left = At("min", 0), top = At("min", 1) + At("size", 1), maskTop = y0 + mask.Height / maskPpu;
        int width = (int)Math.Round(At("size", 0) * ppu), height = (int)Math.Round(At("size", 1) * ppu);
        var p = mask.Painted!.Value;
        int px0 = Math.Max(0, (int)Math.Floor((x0 + p.X0 / maskPpu - left) * ppu) - 1), px1 = Math.Min(width, (int)Math.Ceiling((x0 + p.X1 / maskPpu - left) * ppu) + 1);
        int py0 = Math.Max(0, (int)Math.Floor((top - maskTop + p.Y0 / maskPpu) * ppu) - 1), py1 = Math.Min(height, (int)Math.Ceiling((top - maskTop + p.Y1 / maskPpu) * ppu) + 1);
        if (px1 <= px0 || py1 <= py0) return [layer];

        double Sample(int x, int y) => mask.At((left + (x + 0.5) / ppu - x0) * maskPpu, (maskTop - top + (y + 0.5) / ppu) * maskPpu);
        var name = layer.Id + "_front";
        var output = layer.Output.DeepClone().AsObject();
        (output["name"], output["image"]) = (name, name + ".png");
        output["min"] = new JsonArray(Math.Round(left + px0 / ppu, 4), Math.Round(top - py1 / ppu, 4));
        output["size"] = new JsonArray((px1 - px0) / ppu, (py1 - py0) / ppu);
        output["z"] = Math.Round(z, 6);
        return
        [
            layer with { Image = layer.Image == null ? null : FrontMaskImage.Part(layer.Image, Sample, false) },
            new BuiltObject(name, BuiltObject.Overlay, output, layer.Image == null ? null : Crop(FrontMaskImage.Part(layer.Image, Sample, true), px0, py0, px1, py1), 0),
        ];
    }

    static Rgba8Image Crop(Rgba8Image image, int x0, int y0, int x1, int y1)
    {
        var o = new Rgba8Image(x1 - x0, y1 - y0);
        for (int y = y0; y < y1; y++) Array.Copy(image.Data, (y * image.Width + x0) * 4, o.Data, (y - y0) * o.Width * 4, o.Width * 4);
        return o;
    }
}
