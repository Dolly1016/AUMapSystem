using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>
/// 線と面を描くペン。ゲームの画像の描き方に合わせる:
///   外形線はどの大きさの画像でも約 3 画素の黒で、面は平らな色。細部の線は端が細くなる。
/// 揺らぎは場所で決まるずれ（なめらかな雑音）なので、面と外形線は同じだけずれて、離れない。
/// </summary>
sealed class Pen : IDisposable
{
    /// <summary>1 画素を何分の 1 で描いてから縮めるか</summary>
    public const int Detail = 8;
    /// <summary>はみ出す部品のために、まわりに空ける画素</summary>
    public const int Margin = 48;
    /// <summary>点の間隔（画素）</summary>
    const float Step = 0.25f;
    /// <summary>色むらの大きさ（画素）</summary>
    const float Patch = 4.3f;
    /// <summary>揺らぎ 1 のときのずれ（画素）と、太さの変わる割合、うねりの長さ（画素）</summary>
    const float Shift = 1.3f, Swell = 0.4f, Wave = 11f;

    readonly SKBitmap bitmap;
    readonly int seed;
    readonly Func<SKPoint, SKPoint> place;

    public SKCanvas Canvas { get; }
    /// <summary>今の揺らぎ（0〜1）</summary>
    public float Hand { get; set; }
    /// <summary>今の、線 1 本ごとのずれ（0〜1）</summary>
    public float Slip { get; set; }
    public Random Random { get; }
    /// <summary>今の、細部の量（0〜1。Details）</summary>
    public float Fine { get; set; }
    /// <summary>細部の位置を決める乱数</summary>
    public Random Wear { get; }

    /// <param name="place">部品の座標（画素）を、画像の座標へ移す（横の壁なら傾ける）</param>
    public Pen(int width, int height, int seed, Func<SKPoint, SKPoint> place)
    {
        (this.seed, this.place, Random, Wear) = (seed, place, new Random(seed), new Random(seed + 7919));
        bitmap = new SKBitmap(new SKImageInfo((width + 2 * Margin) * Detail, (height + 2 * Margin) * Detail, SKColorType.Rgba8888, SKAlphaType.Premul));
        Canvas = new SKCanvas(bitmap);
        Canvas.Clear(SKColors.Transparent);
        Canvas.Scale(Detail);
        Canvas.Translate(Margin, Margin);
    }

    public void Dispose() { Canvas.Dispose(); bitmap.Dispose(); }

    /// <summary>画素の大きさに縮めて（1 画素の面積の平均）、色合いを調整する</summary>
    /// <param name="zoom">1 画素を、縦横それぞれ何画素にするか（Detail を割り切れる数）</param>
    public SKBitmap Finish(Grade grade, int zoom = 1)
    {
        Canvas.Flush();
        int cell = Detail / zoom;
        var small = new SKBitmap(new SKImageInfo(bitmap.Width / cell, bitmap.Height / cell, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var from = bitmap.GetPixelSpan();
        for (int y = 0; y < small.Height; y++)
            for (int x = 0; x < small.Width; x++)
            {
                int r = 0, g = 0, b = 0, a = 0;
                for (int j = 0; j < cell; j++)
                {
                    int offset = ((y * cell + j) * bitmap.Width + x * cell) * 4;
                    for (int i = 0; i < cell; i++, offset += 4) (r, g, b, a) = (r + from[offset], g + from[offset + 1], b + from[offset + 2], a + from[offset + 3]);
                }
                if (a == 0) continue;
                // 色むらは、手本と同じく 4 画素ほどの細かさ
                var at = new SKPoint((float)x / zoom, (float)y / zoom);
                small.SetPixel(x, y, grade.Apply(new SKColor((byte)(r * 255L / a), (byte)(g * 255L / a), (byte)(b * 255L / a), (byte)(a / (cell * cell))), Noise(at, 3, Patch), Noise(at, 4, Patch)));
            }
        return small;
    }

    // ---------------------------------------------------------------- 揺らぎ

    float Lattice(int x, int y, int channel)
    {
        uint h = (uint)(x * 374761393 + y * 668265263 + channel * 1274126177 + seed * 69069);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xFFFF) / 32767.5f - 1;
    }

    /// <summary>場所で決まる、-1〜1 のなめらかな値</summary>
    float Noise(SKPoint p, int channel, float wave = Wave)
    {
        float x = p.X / wave, y = p.Y / wave;
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
        float u = x - i, v = y - j;
        (u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
        float Row(int k) => Lattice(i, k, channel) * (1 - u) + Lattice(i + 1, k, channel) * u;
        return Row(j) * (1 - v) + Row(j + 1) * v;
    }

    SKPoint Shake(SKPoint p) => Hand == 0 ? p : new(p.X + Noise(p, 0) * Shift * Hand, p.Y + Noise(p, 1) * Shift * Hand);

    /// <summary>形を細かい点の並びにして、画像の場所へ移し、揺らす</summary>
    List<(SKPoint[] Points, bool Closed)> Lines(SKPath path)
    {
        var lines = new List<(SKPoint[], bool)>();
        using var measure = new SKPathMeasure(path, false);
        do
        {
            float length = measure.Length;
            if (length <= 0) continue;
            int n = Math.Max(2, (int)MathF.Ceiling(length / Step));
            lines.Add((Enumerable.Range(0, n + 1).Select(i => Shake(place(measure.GetPosition(length * i / n)))).ToArray(), measure.IsClosed));
        } while (measure.NextContour());
        return lines;
    }

    // ---------------------------------------------------------------- 描く

    SKPath Outline(SKPath path)
    {
        var all = new SKPath { FillType = path.FillType };
        foreach (var (points, _) in Lines(path)) all.AddPoly(points, true);
        return all;
    }

    static SKPaint Paint(SKColor color) => new() { Color = color, IsAntialias = true };

    /// <summary>面を塗る</summary>
    public void Fill(SKPath path, SKColor color)
    {
        using var shape = Outline(path);
        using var paint = Paint(color);
        Canvas.DrawPath(shape, paint);
    }

    /// <summary>形の中だけに描く</summary>
    public void Inside(SKPath path, Action draw)
    {
        using var shape = Outline(path);
        Canvas.Save();
        Canvas.ClipPath(shape, SKClipOperation.Intersect, true);
        draw();
        Canvas.Restore();
    }

    /// <summary>線 1 本ごとのずれの大きさ（画素）。太い線ほどずれるが、1.2 画素まで</summary>
    float Unit(float width) => Math.Clamp(width * 0.35f, 0.3f, 1.2f) * Slip;
    /// <summary>-1〜1</summary>
    float Any() => Random.NextSingle() * 2 - 1;

    /// <summary>記号の面を、ほんの少しずらす（版がずれたように見せる）</summary>
    public void Loosen(SKPath path)
    {
        if (Slip > 0) path.Transform(SKMatrix.CreateTranslation(Any() * 0.45f * Slip, Any() * 0.45f * Slip));
    }

    /// <summary>
    /// 線を引く。太さは揺らぎに合わせてゆっくり変わる。taper は、両端を細くする長さの割合（閉じた線には使わない）。
    /// ずれ（Slip）があれば、線ごとに位置と傾きを変え、途中から少しずらして描き継ぐ。端は、丸めずに切り落とす
    /// </summary>
    public void Stroke(SKPath path, SKColor color, float width, float taper = 0)
    {
        using var paint = Paint(color);
        foreach (var (line, closed) in Lines(path))
        {
            var points = line;
            if (closed || Slip == 0) { Ink(points, closed, paint, width, taper, false); continue; }
            float unit = Unit(width), length = Length(points);
            // 位置と傾き。端が動きすぎない角度にする
            var middle = points[points.Length / 2];
            float dx = Any() * unit * 0.8f, dy = Any() * unit * 0.8f, turn = Any() * Math.Min(0.09f * Slip, unit / Math.Max(length / 2, 1));
            points = [.. points.Select(p => new SKPoint(middle.X + (p.X - middle.X) - (p.Y - middle.Y) * turn + dx, middle.Y + (p.Y - middle.Y) + (p.X - middle.X) * turn + dy))];
            int trim = (int)(Random.NextSingle() * unit / Step);
            if (points.Length > trim + 8) points = Random.Next(2) == 0 ? points[trim..] : points[..^trim];
            if (length < width * 2.5f || taper > 0) { Ink(points, false, paint, width, taper, true); continue; }
            // 描き継ぎ: 途中で分け、後ろの半分を、線に直角にずらす
            int cut = (int)(points.Length * (0.35f + 0.3f * Random.NextSingle())), over = Math.Max(2, (int)(width * 0.5f / Step));
            var along = points[^1] - points[cut];
            float l = Math.Max(MathF.Sqrt(along.X * along.X + along.Y * along.Y), 0.01f), by = (Random.Next(2) == 0 ? 1 : -1) * unit * (0.5f + 0.4f * Random.NextSingle());
            var aside = new SKPoint(-along.Y / l * by, along.X / l * by);
            Ink(points[..Math.Min(cut + over, points.Length)], false, paint, width * (1 + Any() * 0.12f * Slip), 0, true);
            Ink([.. points[Math.Max(cut - over, 0)..].Select(p => p + aside)], false, paint, width * (1 + Any() * 0.2f * Slip), 0, true);
        }
    }

    /// <summary>外形線を、何本かに分けてなぞり直す（手描きの箱の線が、少しずつずれて重なる）</summary>
    public void Retrace(SKPath path, SKColor color, float width)
    {
        using var paint = Paint(color);
        foreach (var (points, _) in Lines(path))
        {
            int n = points.Length, pieces = 4, start = Random.Next(n);
            for (int k = 0; k < pieces; k++)
            {
                int from = start + k * n / pieces, count = Math.Min(n, n / pieces + (int)(width * 2 / Step));
                var move = new SKPoint(Any() * Hand * 1.1f, Any() * Hand * 1.1f);
                Ink([.. Enumerable.Range(from, count).Select(i => points[i % n] + move)], false, paint, width * (1 + Any() * 0.25f * Hand), 0.12f, false);
            }
        }
    }

    static float Length(SKPoint[] points) { float sum = 0; for (int i = 1; i < points.Length; i++) sum += SKPoint.Distance(points[i - 1], points[i]); return sum; }

    /// <summary>点の並びに沿って、インクを置く。cut なら、端を線に直角に切り落とす</summary>
    void Ink(SKPoint[] points, bool closed, SKPaint paint, float width, float taper, bool cut)
    {
        if (points.Length < 2) return;
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        float R(int i)
        {
            float t = i / (float)(points.Length - 1), near = Math.Min(t, 1 - t);
            float thin = closed || taper <= 0 ? 1 : Math.Clamp(0.25f + 0.75f * near / taper, 0, 1);
            return width / 2 * thin * (1 + Noise(points[i], 2) * Swell * Hand);
        }
        // 切り落とす端の近くには、角をつなぐ円を置かない（端からはみ出すため）
        int bare = cut && taper <= 0 ? Math.Min((int)MathF.Ceiling(width / 2 / Step), (points.Length - 1) / 2) : 0;
        for (int i = 0; i < points.Length; i++)
        {
            if (i >= bare && i < points.Length - bare) ink.AddCircle(points[i].X, points[i].Y, R(i));
            if (i == 0) continue;
            var (a, b) = (points[i - 1], points[i]);
            float dx = b.X - a.X, dy = b.Y - a.Y, l = MathF.Sqrt(dx * dx + dy * dy);
            if (l < 1e-5f) continue;
            (dx, dy) = (-dy / l, dx / l);
            float ra = R(i - 1), rb = R(i);
            // 円と同じ向きに回す（向きが違うと、重なりが抜ける）
            ink.AddPoly([new(a.X - dx * ra, a.Y - dy * ra), new(b.X - dx * rb, b.Y - dy * rb), new(b.X + dx * rb, b.Y + dy * rb), new(a.X + dx * ra, a.Y + dy * ra)], true);
        }
        Canvas.DrawPath(ink, paint);
    }
}
