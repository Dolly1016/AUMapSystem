using System.Drawing;
using System.Text;
using PhotoshopFile;
using AUMapSystem.Core;

namespace AUMapSystem.Imaging;

/// <summary>
/// PSD のレイヤーの画素の出し入れ（PsdFile の上）。描画（LayeredImage）と、マスク画像・カスタムレイヤーの操作（MaskImage・ArtworkImage）が使う
/// </summary>
public static class PsdLayers
{
    /// <summary>PSD を開く（8 ビット RGB だけ）。path は、読めないときの文章に出す名前</summary>
    public static PsdFile Open(byte[] bytes, string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var psd = new PsdFile(new MemoryStream(bytes), new LoadContext());
        if (psd.BitDepth != 8) throw new InvalidDataException(UiText.T("PsdLayers.Open.1", new { path = path, bitDepth = psd.BitDepth }));
        if (psd.ColorMode != PsdColorMode.RGB) throw new InvalidDataException(UiText.T("PsdLayers.Open.2", new { path = path, colorMode = psd.ColorMode }));
        return psd;
    }

    /// <summary>
    /// 画素を持つレイヤー（グループの見出し・区切りを除く）を下から順に、グループの不透明度を掛けた不透明度と並べる。
    /// PsdFile の並びは下から。グループは「区切り（下）… 中のレイヤー … 見出し（上。グループの名前と不透明度）」なので、上からたどる
    /// </summary>
    public static List<(Layer Layer, double Opacity)> PixelLayers(PsdFile psd)
    {
        var outp = new List<(Layer, double)>();
        var stack = new Stack<double>();
        double op = 1;
        for (int i = psd.Layers.Count - 1; i >= 0; i--)
        {
            var l = psd.Layers[i];
            var sec = l.AdditionalInfo.OfType<LayerSectionInfo>().FirstOrDefault();
            if (sec != null && sec.SectionType is LayerSectionType.OpenFolder or LayerSectionType.ClosedFolder)
            {
                stack.Push(op);
                op *= l.Opacity / 255.0;
                continue;
            }
            if (sec != null && sec.SectionType == LayerSectionType.SectionDivider)
            {
                op = stack.Count > 0 ? stack.Pop() : 1;
                continue;
            }
            outp.Add((l, op * l.Opacity / 255.0));
        }
        outp.Reverse();
        return outp;
    }

    /// <summary>レイヤーの画素を、画像全体の大きさの RGBA（8 ビット、アルファは乗算しない）にする。アルファの無いレイヤーは不透明</summary>
    public static byte[] ToFullRgba(Layer l, int w, int h)
    {
        var full = new byte[w * h * 4];
        var r = l.Rect;
        var ch = new byte[4][];
        for (int c = 0; c < 3; c++) ch[c] = l.Channels.FirstOrDefault(x => x.ID == c)?.ImageData ?? Array.Empty<byte>();
        ch[3] = l.Channels.FirstOrDefault(x => x.ID == -1)?.ImageData ?? Array.Empty<byte>();
        if (r.Width <= 0 || r.Height <= 0) return full;
        for (int y = Math.Max(r.Y, 0); y < Math.Min(r.Y + r.Height, h); y++)
            for (int x = Math.Max(r.X, 0); x < Math.Min(r.X + r.Width, w); x++)
            {
                int s = (y - r.Y) * r.Width + (x - r.X), d = (y * w + x) * 4;
                for (int c = 0; c < 4; c++)
                    full[d + c] = c == 3 && ch[3].Length == 0 ? (byte)255 : ch[c].Length > s ? ch[c][s] : (byte)0;
            }
        return full;
    }

    /// <summary>
    /// レイヤーの画素を、画像全体の大きさの RGBA で置き換える（レイヤーの範囲を画像全体に広げる）。
    /// 色の 3 つとアルファのチャンネルだけを書き換え、レイヤーのマスク（-2 / -3）などはそのまま
    /// </summary>
    public static void SetFullRgba(Layer l, byte[] rgba, int w, int h)
    {
        l.Rect = new Rectangle(0, 0, w, h);
        int n = w * h;
        foreach (short id in new short[] { 0, 1, 2, -1 })
        {
            var data = new byte[n];
            int c = id == -1 ? 3 : id;
            for (int i = 0; i < n; i++) data[i] = rgba[i * 4 + c];
            var ch = l.Channels.FirstOrDefault(x => x.ID == id);
            if (ch == null) { ch = new Channel(id, l); l.Channels.Add(ch); }
            ch.ImageData = data;
            ch.ImageDataRaw = null;   // 圧縮済みの古いデータがあると、保存のときに新しい画素を圧縮し直さない（CompressImageData）
            ch.ImageCompression = ImageCompression.Rle;
        }
    }

    /// <summary>重ねた画像（合成画像）を、見えているレイヤーを不透明度で重ねて作り直す（ふつうの重ね方だけ。描くソフトの見た目と少し違うことがある）</summary>
    public static void RebuildComposite(PsdFile psd)
    {
        int w = psd.ColumnCount, h = psd.RowCount, n = w * h;
        var acc = new float[n * 4];
        foreach (var (l, op) in PixelLayers(psd))
        {
            if (!l.Visible) continue;
            var px = ToFullRgba(l, w, h);
            for (int i = 0; i < n; i++)
            {
                float a = px[i * 4 + 3] / 255f * (float)op;
                if (a <= 0) continue;
                float da = acc[i * 4 + 3], oa = a + da * (1 - a);
                for (int c = 0; c < 3; c++)
                    acc[i * 4 + c] = oa > 0 ? (px[i * 4 + c] / 255f * a + acc[i * 4 + c] * da * (1 - a)) / oa : 0;
                acc[i * 4 + 3] = oa;
            }
        }
        // 合成画像のチャンネルは、読んだ PSD の物をそのまま書き換える（数を変えると、ヘッダーのチャンネルの数と合わなくなる）。
        // アルファは、読み込むと ID が -1 になる（PsdFile の LoadImage）
        var bl = psd.BaseLayer;
        foreach (var ch in bl.Channels)
        {
            int c = ch.ID == -1 ? 3 : ch.ID;
            if (c is < 0 or > 3) continue;
            var data = new byte[n];
            for (int i = 0; i < n; i++) data[i] = (byte)Math.Round(Math.Clamp(acc[i * 4 + c], 0, 1) * 255);
            ch.ImageData = data;
            ch.ImageDataRaw = null;   // 圧縮済みの古いデータがあると、保存のときに新しい画素を圧縮し直さない（CompressImageData）
            ch.ImageCompression = ImageCompression.Rle;
        }
        psd.ImageCompression = ImageCompression.Rle;
    }

    /// <summary>
    /// 新しいレイヤー（画素を持つふつうのレイヤー。不透明度 100%・見える）を作る。PSD のレイヤーの並びには入れない（呼ぶ側が入れる）。
    /// rgba は画像全体の大きさの RGBA（null なら透明）
    /// </summary>
    public static Layer NewLayer(PsdFile psd, string name, byte[]? rgba, int w, int h)
    {
        var l = new Layer(psd) { Name = name, Opacity = 255, Visible = true };
        l.Masks = new MaskInfo();
        l.BlendingRangesData = new BlendingRanges(l);
        SetFullRgba(l, rgba ?? new byte[w * h * 4], w, h);
        return l;
    }

    /// <summary>
    /// 新しい PSD（8 ビット RGB ＋アルファ、w×h）を、下から順のレイヤー（名前・画素・見えるか）で作る。合成画像も作る
    /// </summary>
    public static PsdFile Create(int w, int h, IEnumerable<(string Name, byte[]? Rgba, bool Visible)> layers)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var psd = new PsdFile
        {
            ColumnCount = w, RowCount = h, ChannelCount = 4, BitDepth = 8, ColorMode = PsdColorMode.RGB, ImageCompression = ImageCompression.Rle,
        };
        foreach (short id in new short[] { 0, 1, 2, -1 })
            psd.BaseLayer.Channels.Add(new Channel(id, psd.BaseLayer) { ImageData = new byte[w * h], ImageCompression = ImageCompression.Rle });
        foreach (var (name, rgba, visible) in layers)
        {
            var l = NewLayer(psd, name, rgba, w, h);
            l.Visible = visible;
            psd.Layers.Add(l);
        }
        RebuildComposite(psd);
        return psd;
    }

    /// <summary>
    /// 画像の大きさを変える（キャンバスを広げる）。今の画素は (dx, dy) だけずらして置く。レイヤーの範囲・合成画像も直す
    /// </summary>
    public static void Resize(PsdFile psd, int w, int h, int dx, int dy)
    {
        int ow = psd.ColumnCount, oh = psd.RowCount;
        foreach (var (l, _) in PixelLayers(psd))
        {
            var old = ToFullRgba(l, ow, oh);
            var full = new byte[w * h * 4];
            for (int y = 0; y < oh; y++)
            {
                int ny = y + dy;
                if (ny < 0 || ny >= h) continue;
                for (int x = 0; x < ow; x++)
                {
                    int nx = x + dx;
                    if (nx < 0 || nx >= w) continue;
                    Buffer.BlockCopy(old, (y * ow + x) * 4, full, (ny * w + nx) * 4, 4);
                }
            }
            SetFullRgba(l, full, w, h);
        }
        psd.ColumnCount = w; psd.RowCount = h;
        foreach (var ch in psd.BaseLayer.Channels) { ch.ImageData = new byte[w * h]; ch.ImageDataRaw = null; }
        RebuildComposite(psd);
    }

    /// <summary>PSD のファイルの中身</summary>
    public static byte[] ToBytes(PsdFile psd)
    {
        using var stream = new MemoryStream();
        psd.Save(stream, Encoding.GetEncoding(1252));
        return stream.ToArray();
    }
}
