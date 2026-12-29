using SkiaSharp;

namespace AUMapSystem.Drawing;

/// <summary>スクリプトの部品の前後を、画素ごとに決める。地面の y が小さい（手前の）部品が前になる。差が太さの半分までなら同じ場所とみなし、後に描いた物を前にする。order の違う部品は、大きい方が前</summary>
sealed class ScriptDepth(int width, int height) : IDisposable
{
    /// <summary>線に沿う部品の場所を調べる刻み。前後の比べ方は、この誤差の分だけ「同じ場所」を広く取る</summary>
    public const float Step = 0.02f;

    readonly SKBitmap piece = new(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul)), all = Clear(new(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul)));
    readonly float[] ground = new float[width * height], thick = new float[width * height], orders = new float[width * height];
    SKCanvas? canvas;

    public bool Drawing => canvas != null;
    /// <summary>まだ重ねていない部品がある</summary>
    public bool Any { get; private set; }

    static SKBitmap Clear(SKBitmap b) { b.Erase(SKColors.Transparent); return b; }

    public SKCanvas Begin(SKMatrix matrix)
    {
        Clear(piece);
        canvas = new SKCanvas(piece);
        canvas.SetMatrix(matrix);
        return canvas;
    }

    public void End(double thickness, double order, Func<int, int, double> at)
    {
        order = (float)order;
        canvas!.Flush(); canvas.Dispose(); canvas = null;
        var src = PixelsOf(piece); var dst = PixelsOf(all);
        for (int i = 0; i < ground.Length; i++)
        {
            int k = i * 4, a = src[k + 3], b = dst[k + 3];
            if (a == 0) continue;
            float y = (float)at(i % width, i / width);
            bool front = b == 0 || (order != orders[i] ? order > orders[i] : y <= ground[i] + Math.Max((float)thickness, thick[i]) / 2 + Step * 1.5f);
            for (int c = 0; c < 4; c++) dst[k + c] = (byte)Math.Min(255, front ? src[k + c] + (dst[k + c] * (255 - a) + 127) / 255 : dst[k + c] + (src[k + c] * (255 - b) + 127) / 255);
            // 前にある物の場所を残す。縁の半透明の画素では、濃い方
            if (front ? a >= 128 || a >= b : b < 128 && a > b) (ground[i], thick[i], orders[i]) = (y, (float)thickness, (float)order);
        }
        Any = true;
    }

    public void DrawTo(SKCanvas target)
    {
        all.NotifyPixelsChanged();
        using var image = SKImage.FromBitmap(all);
        target.DrawImage(image, 0, 0);
        Clear(all);
        Any = false;
    }

    static unsafe Span<byte> PixelsOf(SKBitmap b) => new((void*)b.GetPixels(), b.ByteCount);

    public void Dispose() { canvas?.Dispose(); piece.Dispose(); all.Dispose(); }
}
