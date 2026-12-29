namespace AUMapSystem.Imaging;

/// <summary>
/// レイヤーの画素（8 ビットの RGBA。アルファは乗算しない）を、小さな正方形に分けて持つ。中身は変えない。
/// 塗った後の画素は、変わった所の正方形だけを新しく作り、ほかは前の物と共有する（元に戻すための姿を、いくつも持てる）
/// </summary>
public sealed class PixelTiles
{
    public const int Size = 64;

    public int Width { get; }
    public int Height { get; }
    public int Columns { get; }
    public int Rows { get; }
    /// <summary>正方形ごとの画素（Size × Size × 4）。透明だけの所は null</summary>
    readonly byte[]?[] tiles;

    PixelTiles(int width, int height, byte[]?[]? tiles)
    {
        (Width, Height, Columns, Rows) = (width, height, (width + Size - 1) / Size, (height + Size - 1) / Size);
        this.tiles = tiles ?? new byte[]?[Columns * Rows];
    }

    public static PixelTiles Empty(int width, int height) => new(width, height, null);

    /// <summary>画像全体の RGBA（行ごと、上の行から）から作る</summary>
    public static PixelTiles FromRgba(int width, int height, byte[] rgba)
    {
        var t = Empty(width, height);
        for (int r = 0; r < t.Rows; r++)
            for (int c = 0; c < t.Columns; c++)
            {
                var tile = new byte[Size * Size * 4];
                int w = Math.Min(Size, width - c * Size), h = Math.Min(Size, height - r * Size);
                for (int y = 0; y < h; y++) Buffer.BlockCopy(rgba, ((r * Size + y) * width + c * Size) * 4, tile, y * Size * 4, w * 4);
                if (tile.AsSpan().ContainsAnyExcept((byte)0)) t.tiles[r * t.Columns + c] = tile;
            }
        return t;
    }

    public byte[] ToRgba()
    {
        var rgba = new byte[Width * Height * 4];
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
                if (tiles[r * Columns + c] is { } tile)
                    for (int y = 0; y < Math.Min(Size, Height - r * Size); y++)
                        Buffer.BlockCopy(tile, y * Size * 4, rgba, ((r * Size + y) * Width + c * Size) * 4, Math.Min(Size, Width - c * Size) * 4);
        return rgba;
    }

    /// <summary>列 c・行 r の正方形の画素（透明だけなら null）。書き換えないこと</summary>
    public byte[]? Tile(int c, int r) => tiles[r * Columns + c];

    /// <summary>正方形を差し替えた物（番号 = 行 × Columns + 列）</summary>
    internal PixelTiles With(IReadOnlyDictionary<int, byte[]> changed)
    {
        var copy = (byte[]?[])tiles.Clone();
        foreach (var (i, tile) in changed) copy[i] = tile;
        return new PixelTiles(Width, Height, copy);
    }
}
