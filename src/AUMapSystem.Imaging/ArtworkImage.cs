using AUMapSystem.Core;

namespace AUMapSystem.Imaging;

/// <summary>カスタムレイヤーの PSD に、生成した画像を書き出す</summary>
public static class ArtworkImage
{
    /// <summary>
    /// 生成した画像 image（左下が at。建物の座標）を、GeneratedImage に置いた PSD を作る。current（今の PSD と、その左下）があれば、ほかのレイヤーを残して
    /// GeneratedImage だけを置き換える。画像が今の範囲からはみ出すなら、描き込みの位置を変えずに範囲を広げる。無ければ、空の MapMask・Decoration と一緒に作る
    /// </summary>
    public static (byte[] Bytes, RoomPoint At) Export(Rgba8Image image, RoomPoint at, double ppu, (byte[] Bytes, RoomPoint At)? current, string name)
    {
        // 位置は、建物の原点からの画素の数（整数。y は下向き）で考える
        static int Round(double v) => (int)Math.Round(v);
        int left = Round(at.X * ppu), top = -Round(at.Y * ppu) - image.Height, x0 = left, y0 = top;
        PhotoshopFile.PsdFile psd;
        if (current is { } c)
        {
            psd = PsdLayers.Open(c.Bytes, name);
            int cx = Round(c.At.X * ppu), cy = -Round(c.At.Y * ppu) - psd.RowCount;
            (x0, y0) = (Math.Min(cx, left), Math.Min(cy, top));
            int w = Math.Max(cx + psd.ColumnCount, left + image.Width) - x0, h = Math.Max(cy + psd.RowCount, top + image.Height) - y0;
            if (w != psd.ColumnCount || h != psd.RowCount) PsdLayers.Resize(psd, w, h, cx - x0, cy - y0);
        }
        else psd = PsdLayers.Create(image.Width, image.Height, [(Artwork.GeneratedLayer, null, true), (Artwork.MaskLayer, null, true), (Artwork.DecorationLayer, null, true)]);

        var full = new byte[psd.ColumnCount * psd.RowCount * 4];
        for (int y = 0; y < image.Height; y++)
            Buffer.BlockCopy(image.Data, y * image.Width * 4, full, ((y + top - y0) * psd.ColumnCount + left - x0) * 4, image.Width * 4);
        var layer = PsdLayers.PixelLayers(psd).Select(x => x.Layer).FirstOrDefault(l => Names.Same(l.Name, Artwork.GeneratedLayer));
        if (layer == null) psd.Layers.Insert(0, layer = PsdLayers.NewLayer(psd, Artwork.GeneratedLayer, null, psd.ColumnCount, psd.RowCount));
        PsdLayers.SetFullRgba(layer, full, psd.ColumnCount, psd.RowCount);
        PsdLayers.RebuildComposite(psd);
        return (PsdLayers.ToBytes(psd), new RoomPoint(Math.Round(x0 / ppu, 4), Math.Round(-(y0 + psd.RowCount) / ppu, 4)));
    }
}
