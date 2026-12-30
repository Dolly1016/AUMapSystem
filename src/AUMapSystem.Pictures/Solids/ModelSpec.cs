namespace AUMapSystem.Draw;

/// <summary>
/// 立体（箱・回転体・管など）を組んで描く物 1 つ。前後の重なり・見える面・面の明るさは、立体から決まる。
/// 位置は [横, 高さ, 手前] の画素で、[0, 0, 0] が床の上の中心。画像の大きさは、自動で決まる
/// </summary>
public sealed record ModelSpec : Subject
{
    /// <summary>見る向き</summary>
    public View View { get; init; } = new();
    /// <summary>左右の崩れ（0: 書いたとおり、1: 大きく崩れる）。袋・草・古い物のように、対称でない物に書く。全体が一緒に崩れるので、つなぎ目は離れない</summary>
    public double Asymmetry { get; init; }
    /// <summary>床に落ちる影の色（#35489080 のように、最後の 2 桁で濃さを書ける）。省略すると、影なし</summary>
    public string? FloorShadow { get; init; }
    /// <summary>立体。書く順番は、前後の重なりに関係しない</summary>
    public required List<Solid> Parts { get; init; }

    /// <param name="directory">指定の JSON があるディレクトリ。3D モデルのファイルを探す</param>
    public static ModelSpec Read(string json, string directory = "")
    {
        var spec = Read<ModelSpec>(json, "立体", "solids");
        return spec with { Parts = [.. spec.Parts.Select(p => p.Within(directory))] };
    }
}

/// <summary>見る向き。縦の線は、いつも縦のまま、長さも変わらない（マップの壁と同じ）</summary>
public sealed record View
{
    /// <summary>物を回す角度（度）。0 なら正面、正の数なら、物の右の面が見えてくる</summary>
    public double Turn { get; init; }
    /// <summary>見下ろす量（0: 真横、1: 床の奥行きが横と同じ長さに見える）</summary>
    public double Down { get; init; } = 0.5;
    /// <summary>倍率</summary>
    public double Scale { get; init; } = 1;
}
