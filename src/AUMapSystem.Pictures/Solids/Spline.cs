using System.Numerics;

namespace AUMapSystem.Draw;

/// <summary>立体の中の、滑らかな線</summary>
static class Spline
{
    const float Step = 1.5f;

    /// <summary>点を滑らかに通る線を、ほぼ等しい間隔の点に分ける</summary>
    public static Vector3[] Of(Vector3[] points, bool straight)
    {
        var line = new List<Vector3> { points[0] };
        for (int i = 0; i < points.Length - 1; i++)
        {
            var (b, c) = (points[i], points[i + 1]);
            var (a, d) = (i > 0 ? points[i - 1] : 2 * b - c, i + 2 < points.Length ? points[i + 2] : 2 * c - b);
            int n = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(b, c) / Step));
            for (int k = 1; k <= n; k++)
            {
                float t = (float)k / n;
                line.Add(straight || points.Length == 2 ? Vector3.Lerp(b, c, t) : CatmullRom(a, b, c, d, t));
            }
        }
        return [.. line];
    }

    static Vector3 CatmullRom(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        // 点の間隔が違っても、膨らみすぎない（間隔に合わせた接線）
        float l0 = Math.Max(Vector3.Distance(a, b), 1e-3f), l1 = Math.Max(Vector3.Distance(b, c), 1e-3f), l2 = Math.Max(Vector3.Distance(c, d), 1e-3f);
        var m1 = ((b - a) / l0 * l1 + (c - b) / l1 * l0) / (l0 + l1) * l1;
        var m2 = ((c - b) / l1 * l2 + (d - c) / l2 * l1) / (l1 + l2) * l1;
        float t2 = t * t, t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * b + (t3 - 2 * t2 + t) * m1 + (-2 * t3 + 3 * t2) * c + (t3 - t2) * m2;
    }

    /// <summary>線に垂直な 2 つの向き。ねじれないように、前の点の向きを引き継ぐ</summary>
    public static (Vector3 Side, Vector3 Up)[] Frames(Vector3[] line)
    {
        var frames = new (Vector3, Vector3)[line.Length];
        var up = Vector3.Zero;
        for (int i = 0; i < line.Length; i++)
        {
            var way = Patch.Unit(line[Math.Min(i + 1, line.Length - 1)] - line[Math.Max(i - 1, 0)]);
            if (i == 0) up = MathF.Abs(way.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitY;
            up = Patch.Unit(up - way * Vector3.Dot(up, way));
            frames[i] = (Vector3.Cross(up, way), up);
        }
        return frames;
    }
}
