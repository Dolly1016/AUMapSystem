using AUMapSystem.Core;
using SkiaSharp;

namespace AUMapSystem.Drawing;

/// <summary>景色の、決まった形の粒の画像（白。色は景色の設定で掛ける）。雲は、形の違う 3 枚ずつ</summary>
static class SceneryShapes
{
    /// <summary>雲の丸（中心の x・底からの高さ・半径。幅を 1 とする）。底は平ら</summary>
    static readonly (float X, float Y, float R)[][] Puffs =
    [
        [(0.14f, 0.11f, 0.11f), (0.33f, 0.19f, 0.17f), (0.56f, 0.23f, 0.2f), (0.76f, 0.15f, 0.14f), (0.89f, 0.1f, 0.1f)],
        [(0.12f, 0.1f, 0.1f), (0.3f, 0.21f, 0.18f), (0.5f, 0.15f, 0.15f), (0.7f, 0.19f, 0.17f), (0.88f, 0.11f, 0.11f)],
        [(0.2f, 0.14f, 0.14f), (0.45f, 0.24f, 0.21f), (0.66f, 0.17f, 0.15f), (0.86f, 0.12f, 0.12f)],
    ];

    /// <summary>細長い雲の帯（左端・右端・中心の高さ・太さの半分）</summary>
    static readonly (float X0, float X1, float Y, float R)[][] Bars =
    [
        [(0.02f, 0.72f, 0.04f, 0.035f), (0.2f, 0.98f, 0.105f, 0.035f), (0.34f, 0.7f, 0.17f, 0.03f)],
        [(0.14f, 0.98f, 0.04f, 0.035f), (0.02f, 0.6f, 0.105f, 0.035f)],
        [(0.05f, 0.9f, 0.04f, 0.035f), (0.24f, 0.98f, 0.1f, 0.03f), (0.12f, 0.5f, 0.155f, 0.03f)],
    ];

    /// <param name="width">画像の幅の画素</param>
    public static List<SKImage> Draw(string kind, string shape, int width) => (kind, shape) switch
    {
        (SceneryKinds.Clouds, "puffy") => Puffs.Select(p => Picture(width, 0.45f, (c, w, h) => c.DrawPath(Puff(p, w, h), Fill()))).ToList(),
        (SceneryKinds.Clouds, "long") => Bars.Select(b => Picture(width, 0.21f, (c, w, h) => c.DrawPath(Bar(b, w, h), Fill()))).ToList(),
        (SceneryKinds.Clouds, _) => Bars.Select(b => Picture(width, 0.4f, (c, w, h) =>
        {
            c.Translate(w * 0.1f, -h * 0.25f);
            c.Scale(0.8f, 1, 0, h);
            c.DrawPath(Bar(b, w, h), Fill(blur: w * 0.03f));
        })).ToList(),
        (SceneryKinds.Stars, "spark") => [Picture(Math.Max(width, 64), 1, (c, w, h) => c.DrawPath(Spark(w), Fill()))],
        (SceneryKinds.Snow, "flake") => [Picture(Math.Max(width, 64), 1, (c, w, _) => Flake(c, w))],
        _ => [Picture(width, 1, (c, w, h) => c.DrawCircle(w / 2, h / 2, w / 2 - 1, Fill()))],
    };

    static SKPaint Fill(float blur = 0) => new() { Color = SKColors.White, IsAntialias = true, MaskFilter = blur > 0 ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur) : null };

    static SKImage Picture(int width, float ratio, Action<SKCanvas, float, float> draw)
    {
        int height = Math.Max(1, (int)Math.Ceiling(width * ratio));
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        draw(surface.Canvas, width, height);
        return surface.Snapshot();
    }

    static SKPath Puff((float X, float Y, float R)[] puffs, float w, float h)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var (x, y, r) in puffs) path.AddCircle(x * w, h - y * w, r * w);
        path.AddRoundRect(new SKRect((puffs[0].X) * w, h - puffs[0].Y * w, puffs[^1].X * w, h), 0, 0);
        return path;
    }

    static SKPath Bar((float X0, float X1, float Y, float R)[] bars, float w, float h)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var (x0, x1, y, r) in bars) path.AddRoundRect(new SKRect(x0 * w, h - (y + r) * w, x1 * w, h - (y - r) * w), r * w, r * w);
        return path;
    }

    static SKPath Spark(float w)
    {
        var path = new SKPath();
        float c = w / 2;
        path.MoveTo(c, 0);
        foreach (var (x, y) in new[] { (w, c), (c, w), (0f, c), (c, 0f) }) path.QuadTo(c + (x == c ? path.LastPoint.X - c : x - c) * 0.12f, c + (y == c ? path.LastPoint.Y - c : y - c) * 0.12f, x, y);
        path.Close();
        return path;
    }

    static void Flake(SKCanvas canvas, float w)
    {
        using var line = new SKPaint { Color = SKColors.White, IsAntialias = true, IsStroke = true, StrokeWidth = w * 0.09f, StrokeCap = SKStrokeCap.Round };
        float r = w / 2 - line.StrokeWidth / 2;
        canvas.Translate(w / 2, w / 2);
        for (int i = 0; i < 6; i++)
        {
            canvas.DrawLine(0, 0, 0, -r, line);
            canvas.DrawLine(0, -r * 0.55f, r * 0.27f, -r * 0.85f, line);
            canvas.DrawLine(0, -r * 0.55f, -r * 0.27f, -r * 0.85f, line);
            canvas.RotateDegrees(60);
        }
    }
}
