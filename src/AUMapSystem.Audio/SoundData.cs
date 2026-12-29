using System.Buffers.Binary;
using NLayer;
using NVorbis;

namespace AUMapSystem.Audio;

/// <summary>音のデータ（1 秒あたりの数 Rate。Samples は、チャンネルを交互に並べた -1〜1 の値）</summary>
public sealed record SoundData(float[] Samples, int Channels, int Rate)
{
    /// <summary>読めるファイルの拡張子</summary>
    public static readonly string[] Extensions = [".wav", ".ogg", ".mp3"];

    public static bool Known(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>長さ（秒）</summary>
    public double Length => (double)Samples.Length / Channels / Rate;

    /// <summary>WAV・Ogg Vorbis・MP3 を読む。読めなければ InvalidDataException</summary>
    public static SoundData Read(byte[] bytes)
    {
        try
        {
            var sound = bytes.AsSpan() switch
            {
                [(byte)'R', (byte)'I', (byte)'F', (byte)'F', ..] => Wav(bytes),
                [(byte)'O', (byte)'g', (byte)'g', (byte)'S', ..] => Vorbis(bytes),
                [(byte)'I', (byte)'D', (byte)'3', ..] or [0xFF, >= 0xE0, ..] => Mp3(bytes),
                _ => throw new InvalidDataException("format"),
            };
            return sound.Samples.Length > 0 && sound is { Channels: > 0, Rate: > 0 } ? sound : throw new InvalidDataException("empty");
        }
        // 読むライブラリーは、壊れたファイルにいろいろな例外を出す
        catch (Exception e) when (e is not InvalidDataException) { throw new InvalidDataException(e.Message, e); }
    }

    static SoundData Vorbis(byte[] bytes)
    {
        using var reader = new VorbisReader(new MemoryStream(bytes), true);
        // 書いてある長さまでだけ読む。その先を求めると、終わらないファイルがある（NVorbis 0.10.5）
        long left = reader.TotalSamples * reader.Channels;
        int Next(float[] buffer, int at, int count)
        {
            int n = left <= 0 ? 0 : reader.ReadSamples(buffer, at, (int)Math.Min(count, left));
            left -= n;
            return n;
        }
        return new SoundData(All(Next), reader.Channels, reader.SampleRate);
    }

    static SoundData Mp3(byte[] bytes)
    {
        using var reader = new MpegFile(new MemoryStream(bytes));
        return new SoundData(All(reader.ReadSamples), reader.Channels, reader.SampleRate);
    }

    static float[] All(Func<float[], int, int, int> read)
    {
        var all = new List<float>();
        var buffer = new float[1 << 16];
        for (int n; (n = read(buffer, 0, buffer.Length)) > 0;) all.AddRange(buffer.AsSpan(0, n));
        return all.ToArray();
    }

    /// <summary>圧縮していない WAV（8・16・24・32 ビットの整数と、32 ビットの小数）</summary>
    static SoundData Wav(byte[] b)
    {
        int format = 0, channels = 0, rate = 0, bits = 0;
        for (int at = 12; at + 8 <= b.Length;)
        {
            var id = System.Text.Encoding.ASCII.GetString(b, at, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4)), body = at + 8;
            if (size < 0 || body + size > b.Length) size = b.Length - body;   // 長さを書かずに終わったファイル
            if (id == "fmt ")
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(body));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(body + 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(body + 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(body + 14));
                if (format == 0xFFFE && size >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(body + 24));
            }
            else if (id == "data")
            {
                int step = bits / 8;
                if (channels == 0 || step == 0 || format is not (1 or 3) || format == 3 && bits != 32) break;
                var s = new float[size / step / channels * channels];
                for (int i = 0; i < s.Length; i++)
                {
                    var p = b.AsSpan(body + i * step);
                    s[i] = (format, bits) switch
                    {
                        (3, _) => BinaryPrimitives.ReadSingleLittleEndian(p),
                        (_, 8) => (p[0] - 128) / 128f,
                        (_, 16) => BinaryPrimitives.ReadInt16LittleEndian(p) / 32768f,
                        (_, 24) => (p[0] << 8 | p[1] << 16 | p[2] << 24) / 2147483648f,
                        (_, 32) => BinaryPrimitives.ReadInt32LittleEndian(p) / 2147483648f,
                        _ => throw new InvalidDataException("bits"),
                    };
                }
                return new SoundData(s, channels, rate);
            }
            at = body + size + (size & 1);
        }
        throw new InvalidDataException("wav");
    }

    /// <summary>16 ビットの WAV にする。volume を掛け、はみ出す値は切る</summary>
    public byte[] ToWav(double volume = 1)
    {
        var b = new byte[44 + Samples.Length * 2];
        void Text(int at, string s) => System.Text.Encoding.ASCII.GetBytes(s, 0, 4, b, at);
        void Int(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at), v);
        void Short(int at, int v) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(at), (short)v);
        Text(0, "RIFF"); Int(4, b.Length - 8); Text(8, "WAVE"); Text(12, "fmt "); Int(16, 16);
        Short(20, 1); Short(22, Channels); Int(24, Rate); Int(28, Rate * Channels * 2); Short(32, Channels * 2); Short(34, 16);
        Text(36, "data"); Int(40, Samples.Length * 2);
        for (int i = 0; i < Samples.Length; i++) Short(44 + i * 2, (int)Math.Round(Math.Clamp(Samples[i] * volume, -1, 32767 / 32768.0) * 32768));
        return b;
    }

    /// <summary>音を gap 秒おきに重ねた、1 チャンネルの音</summary>
    public static SoundData Sequence(IReadOnlyList<SoundData> sounds, double gap)
    {
        int rate = sounds[0].Rate, step = (int)(gap * rate);
        var all = new float[sounds.Select((s, i) => i * step + (int)Math.Ceiling(s.Length * rate)).Max()];
        for (int i = 0; i < sounds.Count; i++)
        {
            var s = sounds[i];
            for (int t = 0; i * step + t < all.Length; t++)
            {
                int from = (int)((long)t * s.Rate / rate) * s.Channels;
                if (from + s.Channels > s.Samples.Length) break;
                float sum = 0;
                for (int c = 0; c < s.Channels; c++) sum += s.Samples[from + c];
                all[i * step + t] += sum / s.Channels;
            }
        }
        return new SoundData(all, 1, rate);
    }

    /// <summary>波形: 長さを count 個に分けた、それぞれの一番大きい音（0〜1）</summary>
    public float[] Peaks(int count)
    {
        var peaks = new float[count];
        for (int i = 0; i < Samples.Length; i++)
        {
            int k = (int)((long)i * count / Samples.Length);
            peaks[k] = Math.Max(peaks[k], Math.Min(1, Math.Abs(Samples[i])));
        }
        return peaks;
    }
}
