using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Drawing;

/// <summary>移動装置の画像。ゲームの画像</summary>
static class TransportPictures
{
    public static Rgba8Image Of(TransportPiece piece, GameData game)
    {
        var image = Png.Load(game.Transports[piece.Sprite.Name].Image);
        if (piece.Rows is not { } rows) return image;
        int stride = image.Width * 4;
        var data = new byte[rows.Sum(r => r.Count) * stride];
        int y = 0;
        foreach (var r in rows)
        {
            Buffer.BlockCopy(image.Data, r.From * stride, data, y * stride, r.Count * stride);
            y += r.Count;
        }
        return new Rgba8Image(image.Width, y, data);
    }
}
