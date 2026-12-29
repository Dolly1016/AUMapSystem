using AUMapSystem.Core;

namespace AUMapSystem.Imaging;

/// <summary>画像の反転と、90 度単位の回転（画素をそのまま移す）</summary>
public static class ImageTurns
{
    public static Rgba8Image Turn(Rgba8Image image, RoomTurn turn)
    {
        int w = image.Width, h = image.Height;
        var outp = new Rgba8Image(turn.Swaps ? h : w, turn.Swaps ? w : h);
        // 画素の番号は下向き、建物の座標は上向き。画素の中心の番号を 2 倍して、整数のまま移す
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int u = 2 * x + 1 - w, v = h - 2 * y - 1;
                int tu = turn.XX * u + turn.XY * v, tv = turn.YX * u + turn.YY * v;
                int tx = (tu + outp.Width - 1) / 2, ty = (outp.Height - 1 - tv) / 2;
                Buffer.BlockCopy(image.Data, (y * w + x) * 4, outp.Data, (ty * outp.Width + tx) * 4, 4);
            }
        return outp;
    }

    public static FloatImage FlipX(FloatImage image)
    {
        var outp = new FloatImage(image.Width, image.Height);
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                Array.Copy(image.Data, (y * image.Width + x) * 4, outp.Data, (y * image.Width + image.Width - 1 - x) * 4, 4);
        return outp;
    }

    /// <summary>
    /// マップの画像のファイルを、中のレイヤーごとに向きを変えた中身にする。edit は、向きを変える前の画素を直す（レイヤーの名前、画素）。
    /// PNG は PNG、レイヤーのある画像は PSD になる（グループは分け、不透明度は掛けた物にする）
    /// </summary>
    public static (byte[] Bytes, int Width, int Height) File(ProjectFiles files, string path, RoomTurn turn, Action<string, Rgba8Image>? edit = null)
    {
        Rgba8Image Turned(string name, Rgba8Image image)
        {
            edit?.Invoke(name, image);
            return Turn(image, turn);
        }
        if (!LayeredImage.IsLayered(path))
        {
            var image = Png.Decode(files.Read(path) ?? throw new FileNotFoundException(path));
            return (Png.Encode(Turned("", image)), image.Width, image.Height);
        }
        var (w, h, layers) = LayeredImage.Read(files, path);
        var psd = PsdLayers.Create(turn.Swaps ? h : w, turn.Swaps ? w : h, layers.Select(l => (l.Name, (byte[]?)Turned(l.Name, l.Rgba.ToBytes()).Data, l.Visible)));
        for (int i = 0; i < layers.Count; i++) psd.Layers[i].Opacity = (byte)Math.Round(layers[i].Opacity * 255);
        PsdLayers.RebuildComposite(psd);
        return (PsdLayers.ToBytes(psd), w, h);
    }
}
