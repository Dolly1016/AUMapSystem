using System.Numerics;

namespace AUMapSystem.Draw;

/// <summary>モデルの三角形を、線で区切る面に分ける</summary>
static class ModelParts
{
    /// <param name="points">描く大きさにした点（画素）</param>
    /// <param name="crease">折れ目とみなす角度（ラジアン）</param>
    /// <param name="slim">これより細い面は、となりの面に含める（画素）。角の面取りや、細かすぎる部品で、線だらけにならない</param>
    /// <returns>面ごとの、三角形の番号。広い順</returns>
    public static List<int[]> Split(Vector3[] points, IReadOnlyList<ModelTriangle> triangles, float crease, float slim)
    {
        var normals = triangles.Select(t => Vector3.Cross(points[t.B.Point] - points[t.A.Point], points[t.C.Point] - points[t.A.Point])).ToArray();
        var units = normals.Select(Patch.Unit).ToArray();
        var neighbors = new List<(int A, int B, float Length)>();
        var open = new Dictionary<(int, int), int>();
        for (int i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            foreach (var (a, b) in new[] { (t.A.Point, t.B.Point), (t.B.Point, t.C.Point), (t.C.Point, t.A.Point) })
            {
                var key = (Math.Min(a, b), Math.Max(a, b));
                if (open.TryGetValue(key, out int other)) neighbors.Add((other, i, Vector3.Distance(points[a], points[b])));
                else open[key] = i;
            }
        }
        var group = Enumerable.Range(0, triangles.Count).ToArray();
        int Root(int i) { while (group[i] != i) i = group[i] = group[group[i]]; return i; }
        float smooth = MathF.Cos(crease);
        foreach (var (a, b, _) in neighbors)
            if (ReferenceEquals(triangles[a].Material, triangles[b].Material) && Vector3.Dot(units[a], units[b]) > smooth) group[Root(a)] = Root(b);

        // 細い面を、向きのいちばん近いとなりへ含める。広い面が残るまで繰り返す
        for (int round = 0; round < 12; round++)
        {
            var borders = neighbors.Select(n => (A: Root(n.A), B: Root(n.B), n.Length)).Where(n => n.A != n.B).ToList();
            if (borders.Count == 0) break;
            var (area, facing, around) = (new Dictionary<int, float>(), new Dictionary<int, Vector3>(), new Dictionary<int, float>());
            for (int i = 0; i < normals.Length; i++)
            {
                int r = Root(i);
                area[r] = area.GetValueOrDefault(r) + normals[i].Length() / 2;
                facing[r] = facing.GetValueOrDefault(r) + normals[i];
            }
            foreach (var (a, b, length) in borders) { around[a] = around.GetValueOrDefault(a) + length; around[b] = around.GetValueOrDefault(b) + length; }
            var choice = new Dictionary<int, (int To, float Score)>();
            void Consider(int from, int to, float length)
            {
                if (2 * area[from] / around[from] >= slim || area[to] < area[from]) return;
                float score = (Vector3.Dot(Patch.Unit(facing[from]), Patch.Unit(facing[to])) + 1.2f) * length;
                if (!choice.TryGetValue(from, out var best) || score > best.Score) choice[from] = (to, score);
            }
            foreach (var border in borders.GroupBy(b => (b.A, b.B)))
            {
                float length = border.Sum(b => b.Length);
                Consider(border.Key.A, border.Key.B, length);
                Consider(border.Key.B, border.Key.A, length);
            }
            if (choice.Count == 0) break;
            foreach (var (from, (to, _)) in choice) if (Root(from) != Root(to)) group[Root(from)] = Root(to);
        }
        return [.. Enumerable.Range(0, triangles.Count).GroupBy(Root).OrderByDescending(g => g.Sum(i => normals[i].Length())).Select(g => g.ToArray())];
    }
}
