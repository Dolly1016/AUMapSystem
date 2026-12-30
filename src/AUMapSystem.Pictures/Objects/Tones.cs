using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>
/// 面の色から、影・線・光の色を決める。
/// 係数は、Polus と Airship の小物の色の組から求めた。暗い側は、色相が青の側へ少し寄る（赤の影は赤紫、緑の影は青緑になる）
/// </summary>
static class Tones
{
    /// <summary>暗くする決まり: 寄る先の色相（0〜1）・寄る割合・寄る量の上限、彩度と明るさの倍率</summary>
    readonly record struct Darker(float Hue, float Pull, float Most, float Saturation, float Tint, float Value);
    static readonly Darker ShadeRule = new(0.632f, 0.466f, 0.039f, 1.017f, 0.052f, 0.754f), InkRule = new(0.907f, 0.222f, 0.087f, 1.44f, -0.09f, 0.275f),
        TurnedRule = new(0.632f, 0.466f, 0.022f, 1.03f, 0.03f, 0.82f);

    public static SKColor Shade(SKColor c) => Darken(c, ShadeRule);
    /// <summary>箱の、光から 1 つ離れた面の色。影よりも変わり方が小さい</summary>
    public static SKColor Turned(SKColor c) => Darken(c, TurnedRule);
    public static SKColor Ink(SKColor c) => Darken(c, InkRule);
    /// <summary>つやの色</summary>
    public static SKColor Gleam(SKColor c) => Lerp(c, SKColors.White, 0.55f);
    /// <summary>弱いつや。灰色へ寄らないように、色みを残して明るくする。もう明るい色は、白へ寄せる</summary>
    public static SKColor Sheen(SKColor c)
    {
        c.ToHsv(out float h, out float s, out float v);
        const float Bright = 1.26f;
        float over = Math.Max(0, v * Bright - 100) / 100;
        return Lerp(SKColor.FromHsv(h, s * 0.88f, Math.Min(100, v * Bright), c.Alpha), SKColors.White, Math.Min(0.6f, over * 1.6f));
    }
    /// <summary>岩の傷の色</summary>
    public static SKColor Nick(SKColor c) => Lerp(c, Ink(c), 0.42f);
    /// <summary>面の上の細い線（板の継ぎ目・くぼみ）の色</summary>
    public static SKColor Seam(SKColor c) => Lerp(Shade(c), Ink(c), 0.35f);

    static SKColor Darken(SKColor c, Darker rule)
    {
        c.ToHsv(out float h, out float s, out float v);
        (h, s, v) = (h / 360, s / 100, v / 100);
        // 灰色は、色みを足さない
        if (s > 0.02f)
        {
            float away = rule.Hue - h;
            away -= MathF.Round(away);
            h += Math.Clamp(away * rule.Pull, -rule.Most, rule.Most);
            h -= MathF.Floor(h);
            s = Math.Clamp(s * rule.Saturation + rule.Tint, 0, 1);
        }
        return SKColor.FromHsv(h * 360, s * 100, v * rule.Value * 100, c.Alpha);
    }

    public static SKColor Lerp(SKColor a, SKColor b, float t)
    {
        byte Of(byte x, byte y) => (byte)MathF.Round(x + (y - x) * t);
        return new(Of(a.Red, b.Red), Of(a.Green, b.Green), Of(a.Blue, b.Blue), a.Alpha);
    }
}
