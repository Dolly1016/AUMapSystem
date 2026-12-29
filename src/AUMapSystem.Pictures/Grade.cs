using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>
/// 描き終えた画像の色合いの調整。黒い外形線と透明な所は変わらない。
/// 手本の画像は、平らに見える面でも、場所によって色みと明るさが少しずつ違う（色むら）
/// </summary>
readonly record struct Grade(float Contrast, float Saturation, float Brightness, float Warmth, float Mottle)
{
    /// <summary>省略したときの値（手本の画像と、明るさの幅・鮮やかさが近くなる）</summary>
    public const double UsualContrast = 1.12, UsualSaturation = 1, UsualBrightness = 0.98, UsualMottle = 0.4;
    /// <summary>コントラストを変えても動かない明るさ</summary>
    const float Pivot = 112;

    public static Grade Of(PictureSpec s)
    {
        static float In(double? v, double usual, double from, double to, string name) =>
            v is null ? (float)usual : v >= from && v <= to ? (float)v : throw new DrawException($"{name} は {from}〜{to} です");
        return new(In(s.Contrast, UsualContrast, 0, 3, "contrast"), In(s.Saturation, UsualSaturation, 0, 3, "saturation"), In(s.Brightness, UsualBrightness, 0, 2, "brightness"),
            In(s.Warmth, 0, -1, 1, "warmth"), In(s.Mottle, UsualMottle, 0, 1, "mottle"));
    }

    /// <summary>noise は、場所で決まる -1〜1 の値（色み用と明るさ用）</summary>
    public SKColor Apply(SKColor c, float hue, float light)
    {
        float r = c.Red, g = c.Green, b = c.Blue, l = 0.3f * r + 0.59f * g + 0.11f * b;
        if (l < 1) return c;
        // 画面のような暗い面は、つぶれないように、コントラストを弱く効かせる
        float gain = 1 + (Contrast - 1) * Math.Clamp((l - 25) / 60, 0, 1);
        float to = (Pivot + (l - Pivot) * gain) * Brightness * (1 + light * 0.06f * Mottle);
        float k = Math.Max(to, 0) / l, tint = (Warmth * 0.12f + hue * 0.028f * Mottle) * l;
        float vivid = Saturation;
        byte F(float v, float by) => (byte)Math.Clamp(MathF.Round((l + (v - l) * vivid + by) * k), 0, 255);
        return new(F(r, tint), F(g, tint * 0.15f), F(b, -tint), c.Alpha);
    }
}
