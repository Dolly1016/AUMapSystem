using AUMapSystem.Core;
using SkiaSharp;

namespace AUMapSystem.Drawing;

/// <summary>煙などのパーティクルを描く（ゲームと同じく、粒の画像を正方形に伸ばす）。ゲームの画像が無ければ、表示できないことを示す模様を 1 枚だけ描く</summary>
static class ParticlePainter
{
    public static void Draw(SKCanvas canvas, ParticleSpec spec, byte[] texture, double time, SKPoint at, double ppu)
    {
        using var image = SceneryBuilder.Image(Png.Decode(texture));
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        SKRect Square(double size) => SKRect.Create((float)(-size * ppu / 2), (float)(-size * ppu / 2), (float)(size * ppu), (float)(size * ppu));
        foreach (var p in GameAssets.Extracted ? spec.At(time) : [new ParticleItem(0, 0, spec.Size, 0)])
        {
            canvas.Save();
            canvas.Translate((float)(at.X + p.X * ppu), (float)(at.Y - p.Y * ppu));
            canvas.RotateDegrees((float)-p.Angle);
            canvas.DrawImage(image, Square(p.Size), sampling);
            canvas.Restore();
        }
    }
}
