using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>部屋の色（部屋の一覧の順）</summary>
public static class RoomColors
{
    static readonly Color[] Palette =
    [
        Color.FromRgb(232, 104, 92), Color.FromRgb(86, 170, 232), Color.FromRgb(120, 200, 110), Color.FromRgb(240, 190, 70),
        Color.FromRgb(180, 120, 220), Color.FromRgb(80, 200, 190), Color.FromRgb(240, 140, 190), Color.FromRgb(170, 170, 90),
        Color.FromRgb(120, 140, 240), Color.FromRgb(230, 150, 90),
    ];

    public static Color Of(int index) => Palette[index % Palette.Length];
    public static IBrush Brush(int index, byte alpha = 255) { var c = Of(index); return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); }
}
