using System.Buffers.Binary;
using System.IO.Compression;

namespace AUMapSystem.Core;

/// <summary>
/// Among Us のデータが無くて表示できない画像の、代わりに出す模様: 灰色と赤紫の斜めの縞に、枠と × 印。
/// ゲームの画像に似せた物は出さない。どの画面でも同じ物を使う（もとの画像と同じ大きさ）
/// </summary>
public static class Unavailable
{
    static readonly Dictionary<(int, int), byte[]> made = new();
    const int Stripe = 8;

    /// <summary>幅 w・高さ h の PNG</summary>
    public static byte[] Png(int w, int h)
    {
        (w, h) = (Math.Clamp(w, 1, 4096), Math.Clamp(h, 1, 4096));
        lock (made)
            return made.TryGetValue((w, h), out var png) ? png : made[(w, h)] = Make(w, h);
    }

    /// <summary>ファイルで渡す所のための、同じ模様のファイル</summary>
    public static string File(int w, int h)
    {
        var path = Path.Combine(Path.GetTempPath(), "AUMapEditor", "unavailable", $"{w}x{h}.png");
        if (System.IO.File.Exists(path)) return path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var own = $"{path}.{Guid.NewGuid():N}";   // 同時に作っても壊れないように
        System.IO.File.WriteAllBytes(own, Png(w, h));
        System.IO.File.Move(own, path, true);
        return path;
    }

    static byte[] Make(int w, int h)
    {
        var raw = new byte[h * (1 + w * 3)];
        double cross = Math.Max(1, Math.Min(w, h) / 24.0);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool line = x == 0 || y == 0 || x == w - 1 || y == h - 1 || Math.Abs(x * (double)h / w - y) <= cross || Math.Abs((w - 1 - x) * (double)h / w - y) <= cross;
                var (r, g, b) = line ? (0xFF, 0x4F, 0xD8) : (x + y) / Stripe % 2 == 0 ? (0x3A, 0x3A, 0x42) : (0x6B, 0x2A, 0x5E);
                int i = y * (1 + w * 3) + 1 + x * 3;
                (raw[i], raw[i + 1], raw[i + 2]) = ((byte)r, (byte)g, (byte)b);
            }
        using var data = new MemoryStream();
        using (var z = new ZLibStream(data, CompressionLevel.Fastest, true)) z.Write(raw);
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, w);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), h);
        (head[8], head[9]) = (8, 2);   // 8 ビットの RGB
        Chunk("IHDR"u8, head);
        Chunk("IDAT"u8, data.ToArray());
        Chunk("IEND"u8, []);
        return png.ToArray();

        void Chunk(ReadOnlySpan<byte> type, byte[] body)
        {
            Span<byte> four = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(four, body.Length);
            png.Write(four);
            byte[] all = [.. type, .. body];
            png.Write(all);
            BinaryPrimitives.WriteUInt32BigEndian(four, Crc(all));
            png.Write(four);
        }
    }

    static uint Crc(byte[] bytes)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in bytes)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return ~c;
    }
}
