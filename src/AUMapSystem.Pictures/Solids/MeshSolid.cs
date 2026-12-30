using System.Globalization;
using System.Numerics;

namespace AUMapSystem.Draw;

/// <summary>3D モデルのファイル（OBJ）。Blender などで作った物を、そのまま描く。面は、マテリアルの境目と、折れ目で分かれる。面の名前は、マテリアルの名前（分かれれば、広い順に 2・3… が付く）</summary>
public sealed record MeshSolid : Solid
{
    /// <summary>OBJ ファイルのパス。指定の JSON があるディレクトリから</summary>
    public required string File { get; init; }
    /// <summary>モデルの高さを、この画素にそろえる</summary>
    public required double Height { get; init; }
    /// <summary>マテリアルの名前ごとの色。書かなければ color</summary>
    public Dictionary<string, string>? Colors { get; init; }
    /// <summary>折れ目とみなす角度（度）。小さいほど、線が増える</summary>
    public double Crease { get; init; } = 35;
    /// <summary>モデルの上の向きが Z か（Blender から、向きを変えずに書き出した物）</summary>
    public bool ZUp { get; init; }

    internal override Solid Within(string directory) => this with { File = Path.Combine(directory, File) };

    internal override IEnumerable<Patch> Patches()
    {
        var (points, triangles) = Load();
        var (min, max) = (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));
        float scale = (float)Height / Math.Max(max.Y - min.Y, 1e-6f);
        Vector3 origin = new((min.X + max.X) / 2, min.Y, (min.Z + max.Z) / 2);
        for (int i = 0; i < points.Length; i++) points[i] = (points[i] - origin) * scale;
        Vector3 Normal((int A, int B, int C, string) t) => Vector3.Cross(points[t.B] - points[t.A], points[t.C] - points[t.A]);
        var normals = triangles.Select(t => Patch.Unit(Normal(t))).ToArray();
        // 折れ目でも、マテリアルの境目でもない辺でつながる三角形を、1 つの面にまとめる
        var group = Enumerable.Range(0, triangles.Length).ToArray();
        int Root(int i) { while (group[i] != i) i = group[i] = group[group[i]]; return i; }
        float smooth = MathF.Cos((float)Crease * MathF.PI / 180);
        foreach (var edge in triangles.SelectMany((t, i) => new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) }.Select(e => (Key: (Math.Min(e.Item1, e.Item2), Math.Max(e.Item1, e.Item2)), Index: i))).GroupBy(e => e.Key))
        {
            var sides = edge.Select(e => e.Index).ToArray();
            for (int k = 1; k < sides.Length; k++)
                if (triangles[sides[0]].Material == triangles[sides[k]].Material && Vector3.Dot(normals[sides[0]], normals[sides[k]]) > smooth) group[Root(sides[0])] = Root(sides[k]);
        }
        var named = new Dictionary<string, int>();
        foreach (var part in Enumerable.Range(0, triangles.Length).GroupBy(Root).OrderByDescending(g => g.Sum(i => Normal(triangles[i]).Length())))
        {
            string material = triangles[part.Key].Material;
            int count = named[material] = named.GetValueOrDefault(material) + 1;
            var index = new Dictionary<int, int>();
            int Local(int i) => index.TryGetValue(i, out int at) ? at : index[i] = index.Count;
            int[] own = [.. part.SelectMany(i => new[] { Local(triangles[i].A), Local(triangles[i].B), Local(triangles[i].C) })];
            Vector3[] vertices = [.. index.Keys.Select(i => points[i])];
            var first = normals[part.First()];
            yield return new(count == 1 ? material : $"{material}{count}", vertices, Patch.Smooth(vertices, own), own)
            {
                Curved = part.Any(i => Vector3.Dot(normals[i], first) < 0.995f), Color = Colors?.TryGetValue(material, out var color) == true ? Palette.Get(color) : null,
            };
        }
    }

    (Vector3[] Points, (int A, int B, int C, string Material)[] Triangles) Load()
    {
        string[] lines;
        try { lines = System.IO.File.ReadAllLines(File); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new DrawException($"3D モデルを読めません: {e.Message}"); }
        var points = new List<Vector3>();
        var index = new Dictionary<Vector3, int>();
        var number = new List<int>();
        var triangles = new List<(int, int, int, string)>();
        string material = "surface";
        try
        {
            foreach (var words in lines.Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
                switch (words)
                {
                    case ["v", var x, var y, var z, ..]:
                        var p = new Vector3(Number(x), Number(y), Number(z));
                        if (ZUp) p = new(p.X, p.Z, -p.Y);
                        // 同じ位置の点は、1 つにまとめる（面がつながっていると分かるように）
                        if (!index.TryGetValue(p, out int at)) { at = index[p] = points.Count; points.Add(p); }
                        number.Add(at);
                        break;
                    case ["usemtl", var name, ..]: material = name; break;
                    case ["f", _, _, _, ..]:
                        var corners = words[1..].Select(w => int.Parse(w.Split('/')[0], CultureInfo.InvariantCulture)).Select(i => number[i < 0 ? number.Count + i : i - 1]).ToArray();
                        for (int k = 2; k < corners.Length; k++)
                            if (corners[0] != corners[k - 1] && corners[k - 1] != corners[k] && corners[k] != corners[0]) triangles.Add((corners[0], corners[k - 1], corners[k], material));
                        break;
                }
        }
        catch (Exception e) when (e is FormatException or ArgumentOutOfRangeException) { throw new DrawException($"OBJ ファイルの中身が正しくありません: {e.Message}"); }
        return triangles.Count == 0 ? throw new DrawException("OBJ ファイルに面がありません") : ([.. points], [.. triangles]);
    }

    static float Number(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
}
