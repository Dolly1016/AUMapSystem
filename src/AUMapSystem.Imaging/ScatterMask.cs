using AUMapSystem.Core;

namespace AUMapSystem.Imaging;

/// <summary>散布の範囲の画像（PNG。範囲は白、外は透明）。読んだ物は変えない（塗るときは写しを変える）</summary>
public sealed class ScatterMask(PaintMask pixels) : IFileDraft
{
    public PaintMask Pixels => pixels;

    public byte[] ToBytes() => Png.Encode(new Rgba8Image(pixels.Width, pixels.Height, pixels.ToRgba()));

    public static ScatterMask Open(byte[] png)
    {
        var image = Png.Decode(png);
        return new ScatterMask(PaintMask.FromRgba(image.Width, image.Height, image.Data));
    }

    /// <summary>範囲の画像の画素（無い・読めなければ null）</summary>
    public static PaintMask? Read(ProjectFiles files, string image)
    {
        if (files.Draft<ScatterMask>(image) is { } open) return open.Pixels;
        try { return files.Read(image) is { } bytes ? Open(bytes).Pixels : null; }
        catch (Exception e) when (Faults.IsLibrary(e)) { return null; }
    }
}

/// <summary>
/// 散布の範囲を塗るブラシ。形は丸で、塗った所を範囲に入れる（erase なら外す）。画素は 2 値。
/// 画像の外を塗ると、入るだけ画像を広げる（塗ってある所のワールド座標は変わらない）。外は範囲ではないので、消すときは広げない
/// </summary>
public sealed class ScatterStroke(PaintMaskSpec spec, PaintMask mask, double size, bool erase)
{
    /// <summary>画像を作る・広げるときのゆとり（ワールドの長さ）</summary>
    const double Margin = 2;

    WorldPoint? last;

    public PaintMaskSpec Spec { get; private set; } = spec;
    public PaintMask Mask { get; private set; } = mask.Clone();
    double Ppu => Spec.Ppu ?? PaintMask.DefaultPpu;

    /// <summary>範囲 (x0, y0)〜(x1, y1) が入る、新しい範囲の画像（filled なら、すべてを範囲にする）</summary>
    public static (PaintMaskSpec Spec, PaintMask Mask) New(string image, double x0, double y0, double x1, double y1, bool filled)
    {
        const double ppu = PaintMask.DefaultPpu;
        double ox = Math.Floor((x0 - Margin) * ppu) / ppu, oy = Math.Floor((y0 - Margin) * ppu) / ppu;
        var mask = new PaintMask(Math.Max(1, (int)Math.Ceiling((x1 + Margin - ox) * ppu)), Math.Max(1, (int)Math.Ceiling((y1 + Margin - oy) * ppu)));
        if (filled) Array.Fill(mask.Data, (byte)255);
        return (new PaintMaskSpec { Image = image, Origin = new(ox, oy) }, mask);
    }

    /// <summary>線を to まで延ばす（最初の点なら、そこだけを塗る）</summary>
    public void LineTo(WorldPoint to)
    {
        var from = last ?? to;
        double dx = to.X - from.X, dy = to.Y - from.Y;
        int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / Math.Max(size * 0.25, 0.5 / Ppu)));
        if (!erase) Grow(Math.Min(from.X, to.X) - size / 2, Math.Min(from.Y, to.Y) - size / 2, Math.Max(from.X, to.X) + size / 2, Math.Max(from.Y, to.Y) + size / 2);
        for (int i = 1; i <= n; i++) Dab(from.X + dx * i / n, from.Y + dy * i / n);
        last = to;
    }

    void Grow(double x0, double y0, double x1, double y1)
    {
        double left = Spec.Origin.X, bottom = Spec.Origin.Y, right = left + Mask.Width / Ppu, top = bottom + Mask.Height / Ppu;
        int Pixels(double beyond) => beyond > 0 ? (int)Math.Ceiling((beyond + Margin) * Ppu) : 0;
        var (l, b, r, t) = (Pixels(left - x0), Pixels(bottom - y0), Pixels(x1 - right), Pixels(y1 - top));
        if (l + b + r + t == 0) return;
        var grown = new PaintMask(Mask.Width + l + r, Mask.Height + b + t);
        for (int y = 0; y < Mask.Height; y++) Buffer.BlockCopy(Mask.Data, y * Mask.Width, grown.Data, (t + y) * grown.Width + l, Mask.Width);
        Spec = Spec with { Origin = new(left - l / Ppu, bottom - b / Ppu) };
        Mask = grown;
    }

    void Dab(double x, double y)
    {
        double px = (x - Spec.Origin.X) * Ppu, py = Mask.Height - (y - Spec.Origin.Y) * Ppu, r = Math.Max(0.5, size / 2 * Ppu);
        int x0 = (int)Math.Max(0, Math.Floor(px - r)), x1 = (int)Math.Min(Mask.Width - 1, Math.Ceiling(px + r));
        int y0 = (int)Math.Max(0, Math.Floor(py - r)), y1 = (int)Math.Min(Mask.Height - 1, Math.Ceiling(py + r));
        for (int j = y0; j <= y1; j++)
            for (int i = x0; i <= x1; i++)
                if ((i + 0.5 - px) * (i + 0.5 - px) + (j + 0.5 - py) * (j + 0.5 - py) <= r * r) Mask.Data[j * Mask.Width + i] = erase ? (byte)0 : (byte)255;
    }
}
