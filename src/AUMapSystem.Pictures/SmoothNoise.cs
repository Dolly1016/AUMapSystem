using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>場所で決まる、-1〜1 のなめらかな値。seed を変えると、別の並びになる</summary>
readonly record struct SmoothNoise(int Seed)
{
    float Lattice(int x, int y, int channel)
    {
        uint h = (uint)(x * 374761393 + y * 668265263 + channel * 1274126177 + Seed * 69069);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xFFFF) / 32767.5f - 1;
    }

    /// <param name="channel">別々に揺らす物の番号（横・縦など）</param>
    /// <param name="wave">うねりの長さ（画素）</param>
    public float At(SKPoint p, int channel, float wave)
    {
        float x = p.X / wave, y = p.Y / wave;
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
        float u = x - i, v = y - j;
        (u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
        var noise = this;
        float Row(int k) => noise.Lattice(i, k, channel) * (1 - u) + noise.Lattice(i + 1, k, channel) * u;
        return Row(j) * (1 - v) + Row(j + 1) * v;
    }
}
