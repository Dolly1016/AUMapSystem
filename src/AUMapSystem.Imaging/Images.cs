using SkiaSharp;
using AUMapSystem.Core;

namespace AUMapSystem.Imaging;

/// <summary>
/// 画素の配列（RGBA、行ごと、上の行から）。値は 0〜1 の float。
/// 8 ビットの画像から作るときは、k / 255 を float で持つ
/// </summary>
public sealed class FloatImage
{
    public int Width { get; }
    public int Height { get; }
    public float[] Data { get; }

    public FloatImage(int width, int height, float[]? data = null)
    {
        Width = width; Height = height;
        Data = data ?? new float[width * height * 4];
    }

    public static FloatImage FromBytes(Rgba8Image im)
    {
        var d = new float[im.Data.Length];
        for (int i = 0; i < d.Length; i++) d[i] = im.Data[i] / 255f;
        return new FloatImage(im.Width, im.Height, d);
    }

    /// <summary>8 ビットへ</summary>
    public Rgba8Image ToBytes()
    {
        var b = new byte[Data.Length];
        // 大きな画像（建物の 2 倍のキャンバス）は、行のまとまりごとに並列に、SIMD で（Quantize と同じ演算の順なので、値は同じ）
        const int chunk = 1 << 16;
        int chunks = (Data.Length + chunk - 1) / chunk;
        if (chunks == 1) QuantizeTo(Data, b, 0, Data.Length);
        else Parallel.For(0, chunks, c => QuantizeTo(Data, b, c * chunk, Math.Min(chunk, Data.Length - c * chunk)));
        return new Rgba8Image(Width, Height, b);
    }

    /// <summary>src[start..start+count) を Quantize して dst へ（SIMD。端はスカラー）</summary>
    static void QuantizeTo(float[] src, byte[] dst, int start, int count)
    {
        int i = start, end = start + count, n = System.Numerics.Vector<float>.Count;
        if (System.Numerics.Vector.IsHardwareAccelerated)
        {
            var zero = System.Numerics.Vector<float>.Zero; var one = System.Numerics.Vector<float>.One; var k = new System.Numerics.Vector<float>(255f);
            Span<int> q = stackalloc int[n];
            for (; i + n <= end; i += n)
            {
                var v = new System.Numerics.Vector<float>(src, i);
                // Math.Clamp(v, 0, 1) * 255f を切り捨て（0〜255 の中なので (byte) と同じ）
                System.Numerics.Vector.ConvertToInt32(System.Numerics.Vector.Min(System.Numerics.Vector.Max(v, zero), one) * k).CopyTo(q);
                for (int j = 0; j < n; j++) dst[i + j] = (byte)q[j];
            }
        }
        for (; i < end; i++) dst[i] = Quantize(src[i]);
    }

    public static byte Quantize(float v) => (byte)(Math.Clamp(v, 0f, 1f) * 255f);
}

/// <summary>8 ビットの RGBA の画像（アルファは乗算していない）</summary>
public sealed class Rgba8Image
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public Rgba8Image(int width, int height, byte[]? data = null)
    {
        Width = width; Height = height;
        Data = data ?? new byte[width * height * 4];
    }
}

/// <summary>PNG の読み書き（SkiaSharp）。読むときは、色の形式によらず 8 ビットの RGBA（アルファを乗算しない）にする（PIL の convert('RGBA')）</summary>
public static class Png
{
    public static Rgba8Image Decode(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException(UiText.T("Images.Decode.1"));
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var im = new Rgba8Image(info.Width, info.Height);
        unsafe
        {
            fixed (byte* p = im.Data)
            {
                var r = codec.GetPixels(info, (IntPtr)p);
                if (r != SKCodecResult.Success && r != SKCodecResult.IncompleteInput)
                    throw new InvalidDataException(UiText.T("Images.Decode.2", new { r = r }));
            }
        }
        return im;
    }

    public static Rgba8Image Load(string path) => Decode(File.ReadAllBytes(path));

    public static byte[] Encode(Rgba8Image im)
    {
        var info = new SKImageInfo(im.Width, im.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        unsafe
        {
            fixed (byte* p = im.Data)
            {
                using var pm = new SKPixmap(info, (IntPtr)p, info.RowBytes);
                using var d = pm.Encode(SKEncodedImageFormat.Png, 100) ?? throw new InvalidOperationException(UiText.T("Images.Encode.1"));
                return d.ToArray();
            }
        }
    }

    public static void Save(Rgba8Image im, string path) => File.WriteAllBytes(path, Encode(im));
}
