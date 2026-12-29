using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>色。ゲームのコンソールに多い、彩度を抑えた中間の明るさの色に名前を付けた物</summary>
static class Palette
{
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        // 本体
        ["teal"] = "#528694", ["gray"] = "#84868C", ["steel"] = "#7B8A94", ["sage"] = "#7E9694", ["beige"] = "#9C947B", ["white"] = "#CFD0CC", ["pink"] = "#B8686F",
        ["blue"] = "#4A6C9E", ["brown"] = "#7A5A48", ["dark"] = "#3A3F47", ["sand"] = "#C9B48A", ["mint"] = "#98B6B6",
        // 印・明かり
        ["orange"] = "#E8823A", ["yellow"] = "#DDB41C", ["red"] = "#FF0808", ["green"] = "#10E878", ["amber"] = "#FF9A00", ["cyan"] = "#5AC8E8", ["lavender"] = "#84869C",
        // 画面・ガラス・線
        ["screen"] = "#212029", ["glass"] = "#1F2C5C", ["black"] = "#000000",
    };

    public static SKColor Get(string name) =>
        Names.TryGetValue(name, out var hex) || name.StartsWith('#') && (hex = name) != null ? SKColor.TryParse(hex, out var c) ? c : throw new DrawException($"色ではありません: {name}")
        : throw new DrawException($"知らない色です: {name}（{string.Join("・", Names.Keys)} か #RRGGBB）");

    /// <summary>暗くする（1 より小さい。手本と同じく、暗いほど色みを少し濃くする）・明るくする（1 より大きい。白へ近づける）</summary>
    public static SKColor Tone(this SKColor c, double k)
    {
        double max = Math.Max(Math.Max(c.Red, c.Green), Math.Max(c.Blue, (byte)1));
        byte F(byte v) => (byte)Math.Round(k <= 1 ? v * k * Math.Pow(v / max, 0.6 * (1 - k)) : v + (255 - v) * Math.Min(1, k - 1));
        return new(F(c.Red), F(c.Green), F(c.Blue), c.Alpha);
    }
}
