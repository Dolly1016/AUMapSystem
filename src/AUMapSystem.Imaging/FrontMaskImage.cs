using AUMapSystem.Core;

namespace AUMapSystem.Imaging;

/// <summary>
/// 前面マスクの画像: 塗った濃さが、前面に描く割合。
///   PSD  参考用の画像（MapImage）と、# で始まる下書きを除いて、見えるレイヤーをすべて合わせた濃さ
///   PNG  不透明度
/// </summary>
public sealed class FrontMaskImage
{
    /// <summary>新しく作るマスク画像の、塗るレイヤーの名前</summary>
    public const string LayerName = "Front";

    readonly byte[] alpha;
    public int Width { get; }
    public int Height { get; }
    /// <summary>塗った範囲（画素。右・下は含まない）。何も塗っていなければ null</summary>
    public (int X0, int Y0, int X1, int Y1)? Painted { get; }

    FrontMaskImage(int width, int height, byte[] alpha)
    {
        (Width, Height, this.alpha) = (width, height, alpha);
        int x0 = width, y0 = height, x1 = 0, y1 = 0;
        for (int i = 0; i < alpha.Length; i++)
            if (alpha[i] > 0) (x0, y0, x1, y1) = (Math.Min(x0, i % width), Math.Min(y0, i / width), Math.Max(x1, i % width + 1), Math.Max(y1, i / width + 1));
        Painted = x1 > x0 ? (x0, y0, x1, y1) : null;
    }

    /// <summary>マスクとして読むレイヤーか</summary>
    public static bool Marks(MaskImage.Layer l) => !Names.Same(l.Name, MaskImage.ReferenceLayer) && !l.Name.TrimStart().StartsWith('#');

    public static FrontMaskImage Of(MaskImage image)
    {
        var clear = Enumerable.Repeat(1.0, image.Width * image.Height).ToArray();
        foreach (var l in image.Layers.Where(l => l.Visible && Marks(l)))
        {
            var pixels = l.Pixels.ToRgba();
            for (int i = 0; i < clear.Length; i++) clear[i] *= 1 - pixels[i * 4 + 3] / 255.0 * l.Opacity;
        }
        return new(image.Width, image.Height, clear.Select(c => (byte)Math.Round((1 - c) * 255)).ToArray());
    }

    public static FrontMaskImage Of(Rgba8Image image) => new(image.Width, image.Height, Enumerable.Range(0, image.Width * image.Height).Select(i => image.Data[i * 4 + 3]).ToArray());

    public static FrontMaskImage Open(byte[] bytes, string name) => MaskImage.CanEdit(name) ? Of(MaskImage.Open(bytes, name)) : Of(Png.Decode(bytes));

    /// <summary>画素の座標（右・下が正。画素の中心は .5）の所の濃さ（0〜1）。画像の外は 0</summary>
    public double At(double x, double y)
    {
        double u = x - 0.5, v = y - 0.5, fx = Math.Floor(u), fy = Math.Floor(v), a = u - fx, b = v - fy;
        double Pixel(double px, double py) => px >= 0 && py >= 0 && px < Width && py < Height ? alpha[(int)py * Width + (int)px] / 255.0 : 0;
        return (Pixel(fx, fy) * (1 - a) + Pixel(fx + 1, fy) * a) * (1 - b) + (Pixel(fx, fy + 1) * (1 - a) + Pixel(fx + 1, fy + 1) * a) * b;
    }

    /// <summary>画像を、残りと前面の 2 枚に分ける（FrontSplit）</summary>
    /// <param name="mask">画素 (x, y) の濃さ</param>
    /// <param name="whole">残りの、塗った所の内側も除かない（近づいたときに縁取りを出す物）</param>
    public static Rgba8Image Part(Rgba8Image image, Func<int, int, double> mask, bool front, bool whole = false) =>
        new(image.Width, image.Height, FrontSplit.Part(image.Data, image.Width, image.Height, mask, front, whole));
}
