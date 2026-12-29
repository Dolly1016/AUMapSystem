namespace AUMapSystem.Imaging;

/// <summary>ブラシ。Size はマスク画像の画素（直径）、Hardness・Opacity は 0〜1。Erase なら消す（不透明度を下げる）</summary>
public sealed record Brush(double Size, double Hardness, double Opacity, bool Erase);

/// <summary>
/// マスク画像のレイヤーを塗る、1 回分の線。線で塗った量を別に持ち、塗る前の画素に合成する（同じ線の中で重なっても濃くならない）。
///   塗る  白を、量 × 不透明度だけ重ねる（白はバリエーションの値を最も強く使う。強さは不透明度で決まる）
///   消す  不透明度を、量 × 不透明度だけ下げる
/// 同じ座標を同じ順に渡せば、いつも同じ画素になる
/// </summary>
public sealed class MaskStroke(PixelTiles before, Brush brush)
{
    const int Size = PixelTiles.Size;
    readonly Dictionary<int, byte[]> changed = new();
    readonly Dictionary<int, float[]> covered = new();
    (double X, double Y)? last;

    /// <summary>ここまで塗った画素</summary>
    public PixelTiles Pixels => before.With(changed.ToDictionary(kv => kv.Key, kv => (byte[])kv.Value.Clone()));

    /// <summary>正方形の今の画素（塗っていなければ、塗る前の物）</summary>
    public byte[]? Tile(int c, int r) => changed.GetValueOrDefault(r * before.Columns + c) ?? before.Tile(c, r);

    /// <summary>線を (x, y)（マスク画像の画素の座標。右・下が正）まで延ばす。変えた範囲（両端を含む）を返す</summary>
    public (int X0, int Y0, int X1, int Y1)? LineTo(double x, double y)
    {
        (int X0, int Y0, int X1, int Y1)? rect = null;
        var (fx, fy) = last ?? (x, y);
        double length = Math.Sqrt((x - fx) * (x - fx) + (y - fy) * (y - fy));
        int n = Math.Max(1, (int)Math.Ceiling(length / Math.Max(1, brush.Size * 0.15)));
        for (int k = 1; k <= n; k++)
            if (Stamp(fx + (x - fx) * k / n, fy + (y - fy) * k / n) is { } s)
                rect = rect is { } r ? (Math.Min(r.X0, s.X0), Math.Min(r.Y0, s.Y0), Math.Max(r.X1, s.X1), Math.Max(r.Y1, s.Y1)) : s;
        last = (x, y);
        return rect;
    }

    (int X0, int Y0, int X1, int Y1)? Stamp(double cx, double cy)
    {
        double radius = Math.Max(0.5, brush.Size / 2), hard = Math.Clamp(brush.Hardness, 0, 0.999);
        // 画像の外は、int にする前に除く（座標が大きすぎると、あふれる）
        if (!(cx + radius >= 0 && cy + radius >= 0 && cx - radius < before.Width && cy - radius < before.Height)) return null;
        int x0 = (int)Math.Max(0, Math.Floor(cx - radius)), x1 = (int)Math.Min(before.Width - 1, Math.Ceiling(cx + radius));
        int y0 = (int)Math.Max(0, Math.Floor(cy - radius)), y1 = (int)Math.Min(before.Height - 1, Math.Ceiling(cy + radius));
        if (x1 < x0 || y1 < y0) return null;
        float opacity = (float)Math.Clamp(brush.Opacity, 0, 1);
        for (int r = y0 / Size; r <= y1 / Size; r++)
            for (int c = x0 / Size; c <= x1 / Size; c++)
            {
                int index = r * before.Columns + c;
                var old = before.Tile(c, r);
                if (old == null && brush.Erase) continue;   // 透明な所は、消しても変わらない
                changed.TryGetValue(index, out var tile);
                covered.TryGetValue(index, out var cover);
                for (int y = Math.Max(y0, r * Size); y <= Math.Min(y1, r * Size + Size - 1); y++)
                    for (int x = Math.Max(x0, c * Size); x <= Math.Min(x1, c * Size + Size - 1); x++)
                    {
                        double d = Math.Sqrt((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy)) / radius;
                        if (d >= 1) continue;
                        double f = d <= hard ? 1 : 1 - (d - hard) / (1 - hard);
                        f = f * f * (3 - 2 * f);   // 縁を滑らかに
                        if (tile == null)
                        {
                            changed[index] = tile = (byte[]?)old?.Clone() ?? new byte[Size * Size * 4];
                            covered[index] = cover = new float[Size * Size];
                        }
                        int i = (y - r * Size) * Size + x - c * Size, o = i * 4;
                        if (f <= cover![i]) continue;
                        cover[i] = (float)f;
                        float a = cover[i] * opacity, was = (old?[o + 3] ?? 0) / 255f;
                        if (brush.Erase) { tile[o + 3] = (byte)Math.Round(was * (1 - a) * 255); continue; }
                        float now = a + was * (1 - a);
                        for (int k = 0; k < 3; k++) tile[o + k] = (byte)Math.Round(now > 0 ? (255 * a + (old?[o + k] ?? 0) * was * (1 - a)) / now : 255);
                        tile[o + 3] = (byte)Math.Round(now * 255);
                    }
            }
        return (x0, y0, x1, y1);
    }
}
