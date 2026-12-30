using System.Numerics;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>立体の、ひと続きの面。となりの面との境目に、線が引かれる</summary>
/// <param name="Name">模様を置くときの名前</param>
/// <param name="Points">頂点</param>
/// <param name="Normals">頂点ごとの、外への向き</param>
/// <param name="Triangles">3 つずつの、頂点の番号</param>
sealed record Patch(string Name, Vector3[] Points, Vector3[] Normals, int[] Triangles)
{
    /// <summary>面の上の割合（左上が 0、右下が 1）を、立体の位置へ移す</summary>
    public Func<SKPoint, Vector3>? Place { get; init; }
    /// <summary>曲がった面か。明るさが、面の中で変わる</summary>
    public bool Curved { get; init; }
    /// <summary>裏からも見えるか（葉・布）</summary>
    public bool Thin { get; init; }
    /// <summary>筒のように、縦に長い光の筋が付くか</summary>
    public bool Round { get; init; }
    /// <summary>金属や樹脂のときの凹凸</summary>
    public Action<Brush, Face>? Relief { get; init; }
    /// <summary>つやの通る線（面の上の割合）</summary>
    public List<double[]>? Bright { get; init; }
    /// <summary>葉の根元と先</summary>
    public (Vector3 Root, Vector3 Tip)? Axis { get; init; }
    /// <summary>細かい凹凸のある面か。明るさを、まわりとならしてから分ける</summary>
    public bool Scanned { get; init; }
    /// <summary>三角形の番号と、3 つの角の重みから決まる色。無ければ、立体の色</summary>
    public Func<int, float, float, float, SKColor?>? Paint { get; init; }
    /// <summary>この面だけの色</summary>
    public SKColor? Color { get; init; }
    /// <summary>描き込みをしない面（切り口・器の中）</summary>
    public bool Bare { get; init; }

    /// <summary>平らな面。点は、外から見て、輪郭の順</summary>
    public static Patch Flat(string name, Vector3[] outline, Vector3 normal, Func<SKPoint, Vector3>? place = null)
    {
        // 面の上の 2 軸へ移して、三角形に分ける
        var across = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY, normal));
        var up = Vector3.Cross(normal, across);
        return new(name, outline, [.. outline.Select(_ => normal)], Triangulate([.. outline.Select(p => new Vector2(Vector3.Dot(p, across), Vector3.Dot(p, up)))])) { Place = place };
    }

    /// <summary>網の目の面。i は列、j は行</summary>
    public static Patch Grid(string name, int columns, int rows, Func<float, float, Vector3> at, bool closed)
    {
        var points = new Vector3[(columns + 1) * (rows + 1)];
        for (int j = 0; j <= rows; j++)
            for (int i = 0; i <= columns; i++) points[j * (columns + 1) + i] = at((float)i / columns, (float)j / rows);
        var triangles = new List<int>();
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < columns; i++)
            {
                int a = j * (columns + 1) + i, b = a + 1, c = a + columns + 1, d = c + 1;
                triangles.AddRange([a, c, b, b, c, d]);
            }
        return new(name, points, Smooth(points, [.. triangles], closed ? columns + 1 : 0), [.. triangles]) { Curved = true };
    }

    /// <summary>まわりの三角形の向きの平均</summary>
    /// <param name="seam">1 行の点の数。両端の点が同じ位置なら、向きもそろえる（0 なら、そろえない）</param>
    public static Vector3[] Smooth(Vector3[] points, int[] triangles, int seam = 0)
    {
        var normals = new Vector3[points.Length];
        for (int t = 0; t < triangles.Length; t += 3)
        {
            var (a, b, c) = (triangles[t], triangles[t + 1], triangles[t + 2]);
            var n = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            (normals[a], normals[b], normals[c]) = (normals[a] + n, normals[b] + n, normals[c] + n);
        }
        if (seam > 0)
            for (int row = 0; row < points.Length; row += seam) normals[row] = normals[row + seam - 1] = normals[row] + normals[row + seam - 1];
        return [.. normals.Select(Unit)];
    }

    public static Vector3 Unit(Vector3 v) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitY;

    /// <summary>へこみのある輪郭も、三角形に分ける</summary>
    static int[] Triangulate(Vector2[] p)
    {
        static float Turn(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        var left = Enumerable.Range(0, p.Length).ToList();
        if (Enumerable.Range(0, p.Length).Sum(i => p[i].X * p[(i + 1) % p.Length].Y - p[(i + 1) % p.Length].X * p[i].Y) < 0) left.Reverse();
        var triangles = new List<int>();
        while (left.Count > 3)
        {
            int n = left.Count, ear = Enumerable.Range(0, n).FirstOrDefault(i =>
            {
                var (a, b, c) = (p[left[(i + n - 1) % n]], p[left[i]], p[left[(i + 1) % n]]);
                return Turn(a, b, c) > 0 && !left.Any(k => p[k] != a && p[k] != b && p[k] != c && Turn(a, b, p[k]) >= 0 && Turn(b, c, p[k]) >= 0 && Turn(c, a, p[k]) >= 0);
            }, 0);
            triangles.AddRange([left[(ear + n - 1) % n], left[ear], left[(ear + 1) % n]]);
            left.RemoveAt(ear);
        }
        triangles.AddRange(left);
        return [.. triangles];
    }

    /// <summary>立体を動かした面</summary>
    public Patch Moved(Func<Vector3, Vector3> point, Func<Vector3, Vector3> direction) => this with
    {
        Points = [.. Points.Select(point)], Normals = [.. Normals.Select(n => Unit(direction(n)))],
        Place = Place is { } place ? p => point(place(p)) : null, Axis = Axis is { } axis ? (point(axis.Root), point(axis.Tip)) : null,
    };
}
