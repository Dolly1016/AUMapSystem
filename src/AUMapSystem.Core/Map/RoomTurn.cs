namespace AUMapSystem.Core;

/// <summary>建物の座標の、反転と 90 度単位の回転（x' = XX·x + XY·y、y' = YX·x + YY·y）</summary>
public readonly record struct RoomTurn(int XX, int XY, int YX, int YY)
{
    public const string Horizontal = "horizontal", Vertical = "vertical";
    public static readonly RoomTurn None = new(1, 0, 0, 1);

    /// <summary>反転: horizontal は左右、vertical は上下。どちらでもなければ null</summary>
    public static RoomTurn? Flip(string axis) => axis switch { Horizontal => new(-1, 0, 0, 1), Vertical => new(1, 0, 0, -1), _ => null };

    /// <summary>右回り（時計回り）の回転。90・180・270 でなければ null</summary>
    public static RoomTurn? Clockwise(int degrees) => degrees switch { 90 => new(0, 1, -1, 0), 180 => new(-1, 0, 0, -1), 270 => new(0, -1, 1, 0), _ => null };

    /// <summary>この後に next をした物</summary>
    public RoomTurn Then(RoomTurn next) => new(next.XX * XX + next.XY * YX, next.XX * XY + next.XY * YY, next.YX * XX + next.YY * YX, next.YX * XY + next.YY * YY);

    /// <summary>縦と横が入れ替わる（90 度・270 度）</summary>
    public bool Swaps => XX == 0;
    /// <summary>左右が入れ替わる（物の画像も左右に反転する）</summary>
    public bool FlipsX => XX < 0;
    /// <summary>裏返しになる（反転。線の左右が入れ替わる）</summary>
    public bool Mirrors => XX * YY - XY * YX < 0;
    /// <summary>奥の壁が、奥の壁のまま残る（何もしないか、左右の反転）</summary>
    public bool KeepsNorth => YY > 0;

    public RoomPoint Apply(RoomPoint p) => new(XX * p.X + XY * p.Y, YX * p.X + YY * p.Y);
}
