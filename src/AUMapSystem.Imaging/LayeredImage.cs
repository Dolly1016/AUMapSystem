using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using AUMapSystem.Core;
using PhotoshopFile;

namespace AUMapSystem.Imaging;

/// <summary>複数レイヤーの画像の 1 枚（画像全体の大きさに置き直した RGBA）</summary>
public sealed record ImageLayer(string Name, FloatImage Rgba, double Opacity, bool Visible);

/// <summary>
/// 複数レイヤーの画像（マスク）を読む。拡張子で形式を決める。
///   .psd  Photoshop 形式（PsdFile）
///   .ora  OpenRaster
/// レイヤーは下（奥）から順。グループの中のレイヤーも並べる（位置はそのまま、不透明度はグループの不透明度を掛ける）
/// </summary>
public static class LayeredImage
{
    public static readonly string[] Formats = { ".psd", ".ora" };

    public static bool IsLayered(string path) => Formats.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>マップの入力の画像を読む（まだ書いていない変更も重ねる）</summary>
    public static (int W, int H, List<ImageLayer> Layers) Read(ProjectFiles files, string path)
    {
        if (files.Draft<MaskImage>(path) is { } m)
            return (m.Width, m.Height, m.Layers.Select(l => new ImageLayer(l.Name, FloatImage.FromBytes(new Rgba8Image(m.Width, m.Height, l.Pixels.ToRgba())), l.Opacity, l.Visible)).ToList());
        var bytes = files.Read(path) ?? throw new FileNotFoundException(path);
        return Path.GetExtension(path).ToLowerInvariant() == ".ora" ? ReadOra(bytes) : ReadPsd(bytes, path);
    }

    static (int, int, List<ImageLayer>) ReadPsd(byte[] bytes, string path)
    {
        var psd = PsdLayers.Open(bytes, path);
        int w = psd.ColumnCount, h = psd.RowCount;
        var outp = PsdLayers.PixelLayers(psd)
            .Select(x => new ImageLayer(x.Layer.Name, FloatImage.FromBytes(new Rgba8Image(w, h, PsdLayers.ToFullRgba(x.Layer, w, h))), x.Opacity, x.Layer.Visible))
            .ToList();
        return (w, h, outp);
    }

    static (int, int, List<ImageLayer>) ReadOra(byte[] file)
    {
        using var z = new ZipArchive(new MemoryStream(file));
        XElement root;
        using (var s = z.GetEntry("stack.xml")!.Open()) root = XElement.Load(s);
        int w = (int)root.Attribute("w")!, h = (int)root.Attribute("h")!;
        var outp = new List<ImageLayer>();
        double Attr(XElement e, string n, double def) => e.Attribute(n) is { } a ? double.Parse(a.Value, System.Globalization.CultureInfo.InvariantCulture) : def;
        void Walk(XElement stack, int ox, int oy, double op)
        {
            // 上から並んでいるので、逆にたどって下から順にする
            foreach (var el in stack.Elements().Reverse())
            {
                int x = ox + (int)Attr(el, "x", 0), y = oy + (int)Attr(el, "y", 0);
                double o = op * Attr(el, "opacity", 1.0);
                if (el.Name == "stack") { Walk(el, x, y, o); continue; }
                if (el.Name != "layer") continue;
                byte[] bytes;
                using (var s = z.GetEntry(el.Attribute("src")!.Value)!.Open()) { using var ms = new MemoryStream(); s.CopyTo(ms); bytes = ms.ToArray(); }
                var im = Png.Decode(bytes);
                var full = new FloatImage(w, h);
                for (int yy = Math.Max(y, 0); yy < Math.Min(y + im.Height, h); yy++)
                    for (int xx = Math.Max(x, 0); xx < Math.Min(x + im.Width, w); xx++)
                        for (int c = 0; c < 4; c++)
                            full.Data[(yy * w + xx) * 4 + c] = im.Data[((yy - y) * im.Width + xx - x) * 4 + c] / 255f;
                outp.Add(new ImageLayer(el.Attribute("name")?.Value ?? "", full, o, el.Attribute("visibility")?.Value != "hidden"));
            }
        }
        Walk(root.Element("stack")!, 0, 0, 1.0);
        return (w, h, outp);
    }
}
