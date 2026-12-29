using System.Globalization;

namespace AUMapSystem.Core;

/// <summary>色の書き方（"#RRGGBB" か "#RRGGBBAA"）</summary>
public static class MapColor
{
    /// <summary>0〜1 の RGBA に読む</summary>
    public static bool TryParse(string? s, out float[] rgba)
    {
        rgba = new float[] { 0, 0, 0, 1 };
        if (s == null || !s.StartsWith('#') || s.Length is not (7 or 9)) return false;
        for (int i = 0; i < (s.Length - 1) / 2; i++)
        {
            if (!int.TryParse(s.AsSpan(1 + i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
            rgba[i] = v / 255f;
        }
        return true;
    }

    /// <summary>読めなければ fallback（それも読めなければ黒）</summary>
    public static float[] Parse(string? s, string fallback) =>
        TryParse(s, out var c) ? c : TryParse(fallback, out var f) ? f : new float[] { 0, 0, 0, 1 };

    /// <summary>"#RRGGBBAA" に書く</summary>
    /// <summary>色を書かない描き込み・縁取りに使う、元の色より暗い色</summary>
    public static float[] Darker(float[] c) => [c[0] * 0.75f, c[1] * 0.75f, c[2] * 0.75f, c.Length > 3 ? c[3] : 1f];

    public static string Hex(float[] c) => "#" + string.Concat(c.Concat(Enumerable.Repeat(1f, Math.Max(0, 4 - c.Length))).Take(4)
        .Select(v => ((int)Math.Round(Math.Clamp(v, 0, 1) * 255)).ToString("X2", CultureInfo.InvariantCulture)));
}
