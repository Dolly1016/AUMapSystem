using SkiaSharp;
using AUMapSystem.Core;

namespace AUMapSystem.Imaging;

/// <summary>
/// 地図の上でベントを示すアイコン。Skeld のベントの画像から作る（マップのベントのタイプによらず、同じアイコン）。
/// 画像のまわりの空きを切り落とし、小さくしても羽根が見分けられるように明暗の差を広げ、縁取りを付ける
/// </summary>
public static class VentIcon
{
    /// <summary>元の画像の何倍で作るか（縮めて描いたときに、縁がなめらかになる）</summary>
    public const int Scale = 3;
    const float Contrast = 1.7f;

    /// <summary>border は縁取りの色（RGB）、width はその太さ（元の画像の画素）</summary>
    public static Rgba8Image Make(Rgba8Image source, (byte R, byte G, byte B) border, int width = 2)
    {
        var (x0, y0, x1, y1) = Solid(source);
        int w = x1 - x0, h = y1 - y0;
        var info = new SKImageInfo((w + 2 * width) * Scale, (h + 2 * width) * Scale, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var picture = SKImage.FromPixelCopy(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul), source.Data);
        using var surface = SKSurface.Create(info);
        var from = new SKRect(x0, y0, x1, y1);
        var to = SKRect.Create(width * Scale, width * Scale, w * Scale, h * Scale);
        var smooth = new SKSamplingOptions(SKCubicResampler.Mitchell);
        // 縁取り: 画像の形を、縁の色で塗って広げる
        using (var edge = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(border.R, border.G, border.B), SKBlendMode.SrcIn), ImageFilter = SKImageFilter.CreateDilate(width * Scale - 1, width * Scale - 1) })
            surface.Canvas.DrawImage(picture, from, to, smooth, edge);
        float shift = 0.5f * (1 - Contrast) + 0.03f;
        using (var face = new SKPaint { ColorFilter = SKColorFilter.CreateColorMatrix([Contrast, 0, 0, 0, shift, 0, Contrast, 0, 0, shift, 0, 0, Contrast, 0, shift, 0, 0, 0, 1, 0]) })
            surface.Canvas.DrawImage(picture, from, to, smooth, face);
        var result = new Rgba8Image(info.Width, info.Height);
        using var image = surface.Snapshot();
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(result.Data, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { image.ReadPixels(info.WithAlphaType(SKAlphaType.Unpremul), pin.AddrOfPinnedObject(), info.Width * 4, 0, 0); }
        finally { pin.Free(); }
        return result;
    }

    /// <summary>透明でない所の範囲（影のような薄い所は除く）</summary>
    static (int X0, int Y0, int X1, int Y1) Solid(Rgba8Image im)
    {
        int x0 = im.Width, y0 = im.Height, x1 = 0, y1 = 0;
        for (int y = 0; y < im.Height; y++)
            for (int x = 0; x < im.Width; x++)
                if (im.Data[(y * im.Width + x) * 4 + 3] > 160) (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x + 1), Math.Max(y1, y + 1));
        return x1 > x0 ? (x0, y0, x1, y1) : (0, 0, im.Width, im.Height);
    }
}
