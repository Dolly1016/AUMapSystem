namespace AUMapSystem.Core;

/// <summary>ゲームのスプライト 1 つの寸法。Pivot は左下からの割合、Scale は船の中での拡大</summary>
public sealed record TransportSprite(string Name, int Width, int Height, double PivotX, double PivotY, double Scale)
{
    const double PixelsPerUnit = 100;
    /// <summary>1 画素の長さ（単位）</summary>
    public double Pixel => Scale / PixelsPerUnit;

    public static readonly TransportSprite
        LadderAirship = new("ladder_gap", 71, 294, 0.507, 0.502, 0.7), LadderGold = new("ladder_meeting", 70, 676, 0.5, 0.501, 0.7), LadderFungle = new("ladder1", 56, 537, 0.5, 0.5, 1),
        Platform = new("platform_bottom", 172, 148, 0.5, 0.5, 0.7), Fan = new("platform_fan0001", 100, 32, 0.5, 0.5, 0.7),
        PostTop = new("map5_zipline_upper", 107, 313, 0.65, 0.514, 1), PostBottom = new("map5_zipline_lower", 119, 170, 0.504, 0.538, 1),
        Flag = new("map5_zipline_upper_flag0001", 92, 83, 0.533, 0.542, 1), Cable = new("ZiplineCable", 21, 4, 0.5, 0.5, 1);

    public static readonly TransportSprite[] All = [LadderAirship, LadderGold, LadderFungle, Platform, Fan, PostTop, PostBottom, Flag, Cable];
}

/// <summary>移動装置を描く部品 1 つ。At は基準点のワールド座標、ScaleX・ScaleY は画像の拡大（負なら反転）。Rows があれば、画像の行（上から）をこの順につないだ物を描く</summary>
public sealed record TransportPiece(TransportSprite Sprite, WorldPoint At, double Z, double ScaleX = 1, double ScaleY = 1, IReadOnlyList<LadderRows>? Rows = null)
{
    /// <summary>ワイヤのように、端から端へ張る部品の、もう片方の端</summary>
    public WorldPoint? To { get; init; }

    int Height => Rows?.Sum(r => r.Count) ?? Sprite.Height;
    /// <summary>画像が占める範囲（ワイヤは null）</summary>
    public (double X0, double Y0, double X1, double Y1)? Bounds
    {
        get
        {
            if (To != null) return null;
            double w = Sprite.Width * Sprite.Pixel * ScaleX, h = Height * Sprite.Pixel * ScaleY, py = Rows == null ? Sprite.PivotY : 0;
            double xa = At.X - Sprite.PivotX * w, xb = xa + w, y = At.Y - py * h;
            return (Math.Min(xa, xb), y, Math.Max(xa, xb), y + h);
        }
    }
}

/// <summary>はしごの画像の、続けて使う行（上から From 行目から Count 行）</summary>
public readonly record struct LadderRows(int From, int Count);

/// <summary>
/// はしごの画像を、長さに合わせて組み立てる決まり。ゲームのはしごは長さの決まった 1 枚の画像なので、伸ばして段の間隔を変えずに、
/// 段と段の間で切って、同じ所をくり返すか、抜く。残りの差だけを、縦の拡大で合わせる
/// </summary>
public static class LadderPicture
{
    /// <summary>下の端の位置から画像の下まで（Lift）と、上の端の位置から画像の上まで（Overhang）。ゲームのはしごで測った値</summary>
    public static (double Lift, double Overhang) Margins(TransportSprite s) => s == TransportSprite.LadderGold ? (0.3, 0.23) : s == TransportSprite.LadderFungle ? (-0.02, 0.54) : (0.06, 0.36);

    /// <summary>まっすぐなはしご: 上の部分（Top 行）、くり返す部分（段 2 つ分の Period 行）、下の部分（Bottom 行目から）</summary>
    sealed record Regular(int Top, int Period, int Bottom);
    static readonly Dictionary<string, Regular> regular = new() { [TransportSprite.LadderAirship.Name] = new(101, 33, 267), [TransportSprite.LadderGold.Name] = new(102, 33, 651) };

    /// <summary>手描きのはしご（ladder1）の、支柱の形が合うつなぎ目: Cut 行の手前までで切って、Next 行目から続ける。差が大きいほど長くなる</summary>
    static readonly (int Cut, int Next)[] seams =
    [
        (45, 482), (57, 482), (63, 463), (76, 464), (46, 399), (110, 450), (106, 435), (217, 526), (59, 329), (217, 479), (64, 298), (51, 262), (233, 423), (127, 301), (325, 480), (257, 399), (276, 394), (218, 325), (203, 286), (148, 200), (476, 523), (64, 76),
        (76, 64), (523, 476), (200, 148), (286, 203), (325, 218), (394, 276), (399, 257), (480, 325), (301, 127), (423, 233), (262, 51), (298, 64), (479, 217), (329, 59), (526, 217), (435, 106), (450, 110), (399, 46), (464, 76), (463, 63), (482, 57), (482, 45),
    ];

    public static TransportSprite Sprite(string style) => style switch { "airshipGold" => TransportSprite.LadderGold, "fungle" => TransportSprite.LadderFungle, _ => TransportSprite.LadderAirship };

    /// <summary>高さが rows 行に一番近い組み立て方</summary>
    public static IReadOnlyList<LadderRows> Rows(TransportSprite s, double rows)
    {
        if (regular.GetValueOrDefault(s.Name) is { } r)
        {
            int n = Math.Max(0, (int)Math.Round((rows - r.Top - (s.Height - r.Bottom)) / r.Period));
            return [new(0, r.Top), .. Enumerable.Repeat(new LadderRows(r.Top, r.Period), n), new(r.Bottom, s.Height - r.Bottom)];
        }
        // 一番長くなるつなぎ目を何度か通してから、残りの差に一番近いつなぎ目を通る
        var (far, back) = seams[^1];
        double left = rows - s.Height;
        var parts = new List<LadderRows>();
        int from = 0;
        while (left > far - back) { parts.Add(new(from, far - from)); from = back; left -= far - back; }
        var usable = seams.Where(x => x.Cut > from).ToList();
        var best = usable.MinBy(x => Math.Abs(x.Cut - x.Next - left));
        if (Math.Abs(left) <= Math.Abs(best.Cut - best.Next - left)) return [.. parts, new(from, s.Height - from)];
        return [.. parts, new(from, best.Cut - from), new(best.Next, s.Height - best.Next)];
    }
}

/// <summary>
/// ジップラインの形: 端（着く位置）からの、柱・ワイヤ・取っ手などの位置。ゲームの Fungle の物と同じ間隔。
/// 上の端が左にあるときは、左右を反転する（Side = -1）
/// </summary>
public sealed record ZiplineShape(PlacedTransport Transport)
{
    /// <summary>ゲームのジップラインの、乗っている区間の長さと秒数</summary>
    const double GameRide = 15.26, GameUp = 4, GameDown = 1.75;

    public int Side { get; } = Transport.Top.X >= Transport.Bottom.X ? 1 : -1;
    WorldPoint Low(double x, double y) => new(Transport.Bottom.X + x * Side, Transport.Bottom.Y + y);
    WorldPoint High(double x, double y) => new(Transport.Top.X + x * Side, Transport.Top.Y + y);

    public WorldPoint PostBottom => Low(1.153, 0.707);
    public WorldPoint PostTop => High(0.264, 1.795);
    public WorldPoint HandleBottom => Low(2.259, 0.403);
    public WorldPoint HandleTop => High(-0.86, 0.366);
    public WorldPoint DropBottom => Low(2.259, 1.03);
    public WorldPoint DropTop => High(-0.86, 0.67);
    public WorldPoint HandBottom => Low(2.30, 1.30);
    public WorldPoint HandTop => High(-1.13, 0.78);
    public WorldPoint CableBottom => Low(1.52, 1.13);
    public WorldPoint CableTop => High(-0.02, 1.51);
    public WorldPoint ConsoleBottom => Low(1.153, 0.361);
    public WorldPoint ConsoleTop => High(0.05, 0.64);

    double Ride => Math.Sqrt(Math.Pow(DropTop.X - HandleBottom.X, 2) + Math.Pow(DropTop.Y - HandleBottom.Y, 2));
    /// <summary>長さで決まる秒数。短くても、乗ったことが分かる長さにする</summary>
    public double DefaultUp => Math.Max(1, Math.Round(GameUp * Ride / GameRide, 2));
    public double DefaultDown => Math.Max(0.6, Math.Round(GameDown * Ride / GameRide, 2));
    public double Up => Transport.Spec.UpSeconds ?? DefaultUp;
    public double Down => Transport.Spec.DownSeconds ?? DefaultDown;
}

/// <summary>移動装置の形: 描く部品</summary>
public static class TransportShapes
{
    /// <summary>はしご・移動足場・ワイヤの z: すべての建物（ZBase から奥）より手前、プレイヤーと、床の上の物より奥</summary>
    public const double Z = MapLayout.ZBase - 0.01;

    /// <summary>移動足場が、端 end の側で止まる位置</summary>
    public static WorldPoint StopAt(PlacedTransport t, WorldPoint end, WorldPoint other)
    {
        double f = t.Stop / t.Length;
        return new(end.X + (other.X - end.X) * f, end.Y + (other.Y - end.Y) * f);
    }

    public static IReadOnlyList<TransportPiece> Pieces(PlacedTransport t)
    {
        switch (t.Kind.Id)
        {
            case TransportKinds.Ladder:
                var s = LadderPicture.Sprite(t.Kind.StyleOf(t.Spec));
                var (lift, overhang) = LadderPicture.Margins(s);
                double height = (t.Top.Y - t.Bottom.Y - lift + overhang) / s.Pixel;
                var rows = LadderPicture.Rows(s, height);
                return [new(s, new WorldPoint(t.Bottom.X, t.Bottom.Y + lift), Z, 1, height / rows.Sum(r => r.Count), rows)];
            case TransportKinds.Platform:
                var at = StopAt(t, t.From, t.To);
                return [new(TransportSprite.Fan, new WorldPoint(at.X, at.Y - 0.54), Z + 1e-5), new(TransportSprite.Platform, at, Z)];
            default:
                var z = new ZiplineShape(t);
                double Depth(WorldPoint post, TransportSprite sprite) => (post.Y - sprite.PivotY * sprite.Height * sprite.Pixel) / 1000;
                double top = Depth(z.PostTop, TransportSprite.PostTop);
                return
                [
                    new(TransportSprite.Cable, z.CableBottom, Z) { To = z.CableTop },
                    new(TransportSprite.PostTop, z.PostTop, top, z.Side), new(TransportSprite.Flag, new WorldPoint(z.PostTop.X + 0.232 * z.Side, z.PostTop.Y + 0.894), top - 1e-5, z.Side),
                    new(TransportSprite.PostBottom, z.PostBottom, Depth(z.PostBottom, TransportSprite.PostBottom), z.Side),
                ];
        }
    }

    /// <summary>描く部品がすべて入る範囲と、2 つの端</summary>
    public static (double X0, double Y0, double X1, double Y1) Bounds(PlacedTransport t)
    {
        var (x0, y0, x1, y1) = (Math.Min(t.From.X, t.To.X), Math.Min(t.From.Y, t.To.Y), Math.Max(t.From.X, t.To.X), Math.Max(t.From.Y, t.To.Y));
        foreach (var b in Pieces(t).Select(p => p.Bounds).OfType<(double X0, double Y0, double X1, double Y1)>())
            (x0, y0, x1, y1) = (Math.Min(x0, b.X0), Math.Min(y0, b.Y0), Math.Max(x1, b.X1), Math.Max(y1, b.Y1));
        return (x0, y0, x1, y1);
    }
}
