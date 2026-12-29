namespace AUMapSystem.Drawing;

/// <summary>
/// ゲームで使う画像の、透明な画素の色。
/// ゲームはテクスチャを周りの画素と混ぜて引く（双線形）ので、不透明・半透明な画素の隣の透明な画素が (0, 0, 0, 0) だと、縁が黒ずむ。
/// 透明な画素（A = 0）の RGB を、いちばん近い透明でない画素（A &gt; 0。画素の中心どうしの距離 Radius 以内）の RGB にする。A は 0 のまま。
/// 近くに透明でない画素が無い透明な画素は、そのまま。見た目（A を掛けた色）は変わらない
/// </summary>
public static class EdgeBleed
{
    /// <summary>色を写す、透明でない画素までの距離の上限（画素）</summary>
    public const int Radius = 5;

    /// <summary>距離の近い順の、半径 Radius の中のずれ（距離が同じなら、上・左から）</summary>
    static readonly (int Dx, int Dy)[] Offsets = Enumerable.Range(-Radius, 2 * Radius + 1)
        .SelectMany(dy => Enumerable.Range(-Radius, 2 * Radius + 1).Select(dx => (Dx: dx, Dy: dy)))
        .Where(o => (o.Dx != 0 || o.Dy != 0) && o.Dx * o.Dx + o.Dy * o.Dy <= Radius * Radius)
        .OrderBy(o => o.Dx * o.Dx + o.Dy * o.Dy).ThenBy(o => o.Dy).ThenBy(o => o.Dx)
        .ToArray();

    /// <summary>透明な画素に、近くの透明でない画素の色を入れた新しい画像</summary>
    public static Rgba8Image Apply(Rgba8Image src)
    {
        int w = src.Width, h = src.Height;
        var s = src.Data;
        var d = (byte[])s.Clone();
        // 透明でない画素の数の累積（(x, y) までの矩形）。まわり Radius の正方形に 1 つも無い画素は、探さずに飛ばす
        var sum = new int[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
            for (int x = 0, row = 0; x < w; x++)
            {
                row += s[(y * w + x) * 4 + 3] != 0 ? 1 : 0;
                sum[(y + 1) * (w + 1) + x + 1] = sum[y * (w + 1) + x + 1] + row;
            }
        int Count(int x0, int y0, int x1, int y1)   // [x0, x1] × [y0, y1]（画像の中に切り詰める）
        {
            x0 = Math.Max(x0, 0); y0 = Math.Max(y0, 0); x1 = Math.Min(x1, w - 1); y1 = Math.Min(y1, h - 1);
            return sum[(y1 + 1) * (w + 1) + x1 + 1] - sum[y0 * (w + 1) + x1 + 1] - sum[(y1 + 1) * (w + 1) + x0] + sum[y0 * (w + 1) + x0];
        }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (s[i + 3] != 0) continue;
                d[i] = d[i + 1] = d[i + 2] = 0;
                if (Count(x - Radius, y - Radius, x + Radius, y + Radius) == 0) continue;
                foreach (var (dx, dy) in Offsets)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || nx >= w || ny < 0 || ny >= h) continue;
                    int j = (ny * w + nx) * 4;
                    if (s[j + 3] == 0) continue;
                    d[i] = s[j]; d[i + 1] = s[j + 1]; d[i + 2] = s[j + 2];
                    break;
                }
            }
        return new Rgba8Image(w, h, d);
    }

    /// <summary>ゲームに出す PNG（透明な画素に色を入れてから書く）</summary>
    public static byte[] Png(Rgba8Image image) => AUMapSystem.Imaging.Png.Encode(Apply(image));
}
