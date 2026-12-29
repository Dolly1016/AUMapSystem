namespace AUMapSystem.Core;

/// <summary>領域の中にいる人の、見える範囲（Airship の暗室と同じ。ゲームの LightAffector）</summary>
public sealed record RegionLight
{
    /// <summary>見える範囲の倍率（0 より大きく 5 以下。書かなければ 0.3）</summary>
    public double? View { get; init; }
    /// <summary>インポスターの見える範囲は変えない</summary>
    public bool? IgnoreImpostors { get; init; }

    /// <summary>Airship の暗室の倍率と、使える上限</summary>
    public const double DefaultView = 0.3, MaxView = 5;
    public static bool ValidView(double? v) => v is null or > 0 and <= MaxView;
}

/// <summary>
/// 領域の境界の見通し（ゲームの OneWayShadows）: 壁の無い所・通行口・開いたドアを通して、向こう側が見えるか。
/// 境界に書かなければ、床の段だけが見通しを決める（下の床からは、上の床が見えない）
/// </summary>
public sealed record PartitionSight
{
    /// <summary>どちらの側にいる人から向こうが見えるか。both = 両方、left = 線の始めから終わりへ向かって左、right = 右、none = どちらからも見えない</summary>
    [Choices("both", "left", "right", "none")]
    public string From { get; init; } = SightSides.Both;
    /// <summary>インポスターには、いつも見える</summary>
    public bool? IgnoreImpostors { get; init; }

    /// <summary>左右を入れ替えた物</summary>
    public PartitionSight Mirrored() => From switch { SightSides.Left => this with { From = SightSides.Right }, SightSides.Right => this with { From = SightSides.Left }, _ => this };
}

public static class SightSides
{
    public const string Both = "both", Left = "left", Right = "right", None = "none";
    public static readonly string[] All = [Both, Left, Right, None];

    /// <summary>線の side の側が、上下左右のどれか（up・down・left・right）。線の両端で決める</summary>
    public static string Compass(IReadOnlyList<RoomPoint> line, string side)
    {
        double dx = line[^1].X - line[0].X, dy = line[^1].Y - line[0].Y;
        var (x, y) = side == Left ? (-dy, dx) : (dy, -dx);
        return Math.Abs(x) > Math.Abs(y) ? x > 0 ? "right" : "left" : y > 0 ? "up" : "down";
    }
}
