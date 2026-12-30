using System.Numerics;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>3D モデルのファイル（glTF・GLB・OBJ）。Blender などで作った物や、配布されている素材を描く。面は、折れ目と材料の境目で分かれる。色は、モデルの色や画像を、少ない色に塗り分けて使う。面の名前は、材料の名前（分かれれば、広い順に 2・3… が付く）</summary>
public sealed record MeshSolid : Solid
{
    /// <summary>モデルのファイルのパス。指定の JSON があるディレクトリから</summary>
    public required string File { get; init; }
    /// <summary>モデルの高さを、この画素にそろえる</summary>
    public required double Height { get; init; }
    /// <summary>描く部品の名前。1 つのファイルに複数の物が入っているときに選ぶ。省略すると、すべて</summary>
    public List<string>? Only { get; init; }
    /// <summary>モデルの色を使うか。false なら、colors に無い所はすべて color で塗る</summary>
    public bool ModelColors { get; init; } = true;
    /// <summary>塗り分ける色の数（1〜16）。モデルの色を、いちばん近い数色にまとめる</summary>
    public int Tones { get; init; } = 6;
    /// <summary>塗るのに使う色の一覧。書くと、モデルの色を、この中のいちばん近い色に置き換える</summary>
    public List<string>? Paints { get; init; }
    /// <summary>色の鮮やかさ（1: モデルのまま）。写真から作った暗い色は、1.3〜1.6 にするとゲームの色に近い</summary>
    public double Vivid { get; init; } = 1;
    /// <summary>これより小さい色のむらを消す（画素。0〜8）。写真から作った岩や木は、4〜6 にするとすっきりする</summary>
    public double Speck { get; init; } = 2;
    /// <summary>材料の名前ごとの色。モデルの色より優先する</summary>
    public Dictionary<string, string>? Colors { get; init; }
    /// <summary>折れ目とみなす角度（度）。小さいほど、線が増える</summary>
    public double Crease { get; init; } = 35;
    /// <summary>これより細い面（画素）は、となりの面に含める。角の面取りや細かい部品で、線だらけにならない</summary>
    public double Slim { get; init; } = 3;
    /// <summary>モデルの上の向きが Z か（Blender から、向きを変えずに書き出した物）</summary>
    public bool ZUp { get; init; }

    /// <summary>もう読んであるモデル（無ければ、File を読む）</summary>
    internal ModelFile? Loaded { get; init; }

    internal override Solid Within(string directory) => this with { File = Path.Combine(directory, File) };

    /// <summary>画素の色から、塗る色を決める決まり</summary>
    internal override PaintRule? PaintRule => new(Tones, (float)Vivid, (float)Speck, [.. (Paints ?? []).Select(Palette.Get)]);

    internal override IEnumerable<Patch> Patches()
    {
        if (Tones is < 1 or > 16 || Vivid is < 0 or > 3 || Speck is < 0 or > 8 || Height <= 0) throw new DrawException("tones は 1〜16、vivid は 0〜3、speck は 0〜8、height は 0 より大きい数です");
        var model = Loaded ?? ModelFile.Load(File);
        MustHave("only の部品", Only ?? [], model.Triangles.Select(t => t.Part));
        MustHave("colors の材料", Colors?.Keys ?? Enumerable.Empty<string>(), model.Triangles.Select(t => t.Material.Name));
        var triangles = Only == null ? model.Triangles : [.. model.Triangles.Where(t => Only.Contains(t.Part))];
        Vector3[] points = [.. model.Points.Select(p => ZUp ? new Vector3(p.X, p.Z, -p.Y) : p)];
        var used = triangles.SelectMany(t => new[] { t.A, t.B, t.C }).Select(c => points[c.Point]).ToList();
        var (min, max) = (used.Aggregate(Vector3.Min), used.Aggregate(Vector3.Max));
        float scale = (float)Height / Math.Max(max.Y - min.Y, 1e-6f);
        Vector3 origin = new((min.X + max.X) / 2, min.Y, (min.Z + max.Z) / 2);
        for (int i = 0; i < points.Length; i++) points[i] = (points[i] - origin) * scale;

        var named = new Dictionary<string, int>();
        foreach (var part in ModelParts.Split(points, triangles, (float)Crease * MathF.PI / 180, (float)Slim))
        {
            ModelTriangle[] own = [.. part.Select(i => triangles[i])];
            string name = own[0].Material.Name;
            int count = named[name] = named.GetValueOrDefault(name) + 1;
            var index = new Dictionary<int, int>();
            int Local(int i) => index.TryGetValue(i, out int at) ? at : index[i] = index.Count;
            int[] order = [.. own.SelectMany(t => new[] { Local(t.A.Point), Local(t.B.Point), Local(t.C.Point) })];
            Vector3[] vertices = [.. index.Keys.Select(i => points[i])];
            yield return new(count == 1 ? name : $"{name}{count}", vertices, Patch.Smooth(vertices, order), order)
            {
                Curved = true, Scanned = true, Thin = own[0].Material.TwoSided, Paint = (triangle, a, b, c) => ColorAt(own[triangle], a, b, c),
            };
        }
    }

    static void MustHave(string what, IEnumerable<string> asked, IEnumerable<string> have)
    {
        var unknown = asked.Except(have).ToList();
        if (unknown.Count > 0) throw new DrawException($"{what}がモデルにありません: {string.Join("・", unknown)}（あるのは {string.Join("・", have.Distinct())}）");
    }

    SKColor? ColorAt(ModelTriangle t, float a, float b, float c) =>
        Colors != null && Colors.TryGetValue(t.Material.Name, out var color) ? Palette.Get(color) : ModelColors ? t.Material.At(t.A.Uv * a + t.B.Uv * b + t.C.Uv * c) : null;
}
