using AUMapSystem.Core;
using SkiaSharp;

namespace AUMapSystem.Drawing;

/// <summary>ミニマップのサボタージュのボタンの記号を画像に描く（記号は SabotageKind.Icon。ゲームでは、ゲームのボタンを使う）</summary>
public static class SabotageIcons
{
    public static void Draw(SKCanvas canvas, string kind, SKPoint at, float size)
    {
        using var fill = new SKPaint { Color = new SKColor(170, 30, 30), IsAntialias = true };
        using var line = new SKPaint { Color = SKColors.Black, IsStroke = true, StrokeWidth = 1, IsAntialias = true };
        canvas.DrawCircle(at, size / 2, fill);
        canvas.DrawCircle(at, size / 2, line);
        using var path = SKPath.ParseSvgPathData(SabotageKind.Icon(kind));
        float s = size / 24 * 0.72f;
        path.Transform(SKMatrix.CreateScaleTranslation(s, s, at.X - 12 * s, at.Y - 12 * s));
        line.Color = SKColors.White;
        line.StrokeWidth = size / 13;
        line.StrokeCap = SKStrokeCap.Round;
        line.StrokeJoin = SKStrokeJoin.Round;
        canvas.DrawPath(path, line);
    }
}
