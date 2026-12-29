using AUMapSystem.Imaging;

namespace AUMapSystem.Draw;

/// <summary>見本の指定（埋め込み）の 1 組。描き方は、組ごとに違う</summary>
sealed record SampleSet(string Prefix, Func<string, Rgba8Image> Draw)
{
    /// <summary>コンソールなど（picture で描く物）</summary>
    public static readonly SampleSet Pictures = new("Samples/", text => Painter.Draw(PictureSpec.Read(text)));
    /// <summary>小物（object で描く物）</summary>
    public static readonly SampleSet Objects = new("Objects/", text => ObjectPainter.Draw(ObjectSpec.Read(text)));

    public IReadOnlyList<string> Names { get; } =
        typeof(SampleSet).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix)).Select(n => n[Prefix.Length..]).Order(StringComparer.Ordinal).ToList();

    public string Text(string name)
    {
        using var reader = new StreamReader(typeof(SampleSet).Assembly.GetManifestResourceStream(Prefix + name) ?? throw new DrawException($"見本がありません: {name}"));
        return reader.ReadToEnd();
    }
}

/// <summary>見た目を確かめるための、拡大した画像</summary>
static class Preview
{
    const int Zoom = 8, Around = 2;
    static readonly byte[] Back = [0x6E, 0x86, 0x95];

    public static Rgba8Image Of(Rgba8Image image)
    {
        var to = new Rgba8Image((image.Width + 2 * Around) * Zoom, (image.Height + 2 * Around) * Zoom);
        for (int y = 0; y < to.Height; y++)
            for (int x = 0; x < to.Width; x++)
            {
                int sx = x / Zoom - Around, sy = y / Zoom - Around, at = (y * to.Width + x) * 4, from = (sy * image.Width + sx) * 4;
                bool on = sx >= 0 && sy >= 0 && sx < image.Width && sy < image.Height;
                int alpha = on ? image.Data[from + 3] : 0;
                for (int c = 0; c < 3; c++) to.Data[at + c] = (byte)((Back[c] * (255 - alpha) + (on ? image.Data[from + c] : 0) * alpha) / 255);
                to.Data[at + 3] = 255;
            }
        return to;
    }
}
