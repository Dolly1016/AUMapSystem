using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>形や立体の、見た目の特徴。色と材質で、描き込みが決まる</summary>
public abstract record Skin
{
    /// <summary>面の色（いちばん明るく見える面の色）</summary>
    public required string Color { get; init; }
    /// <summary>材質: metal・wood・leather・cloth・leaf・rock・glass・snow・plain。描き込みと、影の境目の形が決まる。省略すると、形の種類に合う物</summary>
    public string? Material { get; init; }
    /// <summary>描き込みの量（0: 少ない、1: 多い）</summary>
    public double Detail { get; init; } = 0.5;
    /// <summary>この形の線の色。省略すると、面の色を暗くした色</summary>
    public string? Ink { get; init; }
    /// <summary>内側の線の太さ。省略すると、画像全体と同じ。0 なら、外側の線も引かない（床に落ちる影）</summary>
    public double? Line { get; init; }
    /// <summary>面の上の模様。書いた順に重ねる</summary>
    public List<Mark>? Marks { get; init; }

    private protected SKColor Base => Palette.Get(Color);
    private protected static SKColor ColorOr(string? name, SKColor usual) => name == null ? usual : Palette.Get(name);
    /// <summary>material を省略したときの材質</summary>
    internal virtual string UsualMaterial => "leather";
    /// <summary>面どうしが前後に重なる形か。重なる形は、面ごとに線まで描き、後ろの面の線が前の面に出ないようにする</summary>
    internal virtual bool Layered => false;
}
