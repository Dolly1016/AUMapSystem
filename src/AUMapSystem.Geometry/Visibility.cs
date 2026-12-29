namespace AUMapSystem.Geometry;

/// <summary>
/// 光源から見える範囲（影のシミュレーションの土台）。
/// ゲームの視界と同じく、影の当たり判定の線（線分）が光をさえぎり、光は半径 radius まで届く。
/// 求める範囲は、光源を中心にした角度の順の多角形（光源から見える一番近い所を結んだ物）
/// </summary>
public static class Visibility
{
    /// <summary>線分</summary>
    public readonly record struct Segment(double Ax, double Ay, double Bx, double By);

    /// <summary>
    /// 見える範囲の多角形（頂点は角度の順。光源は含まない）。
    /// 線分の端の向き（と、そのわずかに左右）と、円の周りの arcSteps 本の向きに光を飛ばし、一番近い線分か半径で止める
    /// </summary>
    public static List<(double X, double Y)> Polygon(double lx, double ly, IReadOnlyList<Segment> segments, double radius, int arcSteps = 96)
    {
        // 半径より遠い線分は光に関わらない
        var near = segments.Where(s => DistanceToSegment(lx, ly, s) < radius).ToList();
        var angles = new List<double>(near.Count * 6 + arcSteps);
        for (int i = 0; i < arcSteps; i++) angles.Add(2 * Math.PI * i / arcSteps - Math.PI);
        const double tilt = 1e-5;
        foreach (var s in near)
            foreach (var (x, y) in new[] { (s.Ax, s.Ay), (s.Bx, s.By) })
            {
                double a = Math.Atan2(y - ly, x - lx);
                angles.Add(a - tilt); angles.Add(a); angles.Add(a + tilt);
            }
        angles.Sort();
        var poly = new List<(double X, double Y)>(angles.Count);
        foreach (var a in angles)
        {
            double dx = Math.Cos(a), dy = Math.Sin(a), t = radius;
            foreach (var s in near)
                if (Hit(lx, ly, dx, dy, s) is { } h && h < t) t = h;
            var p = (lx + dx * t, ly + dy * t);
            if (poly.Count == 0 || Math.Abs(poly[^1].X - p.Item1) > 1e-9 || Math.Abs(poly[^1].Y - p.Item2) > 1e-9) poly.Add(p);
        }
        return poly;
    }

    /// <summary>光源 (lx, ly) から向き (dx, dy)（長さ 1）の光が線分に当たる距離（当たらなければ null）</summary>
    static double? Hit(double lx, double ly, double dx, double dy, Segment s)
    {
        double ex = s.Bx - s.Ax, ey = s.By - s.Ay;
        double den = dx * ey - dy * ex;
        if (Math.Abs(den) < 1e-12) return null;   // 平行
        double wx = s.Ax - lx, wy = s.Ay - ly;
        double t = (wx * ey - wy * ex) / den;     // 光の上の距離
        double u = (wx * dy - wy * dx) / den;     // 線分の上の位置（0〜1）
        return t > 1e-9 && u >= -1e-9 && u <= 1 + 1e-9 ? t : null;
    }

    static double DistanceToSegment(double px, double py, Segment s)
    {
        double ex = s.Bx - s.Ax, ey = s.By - s.Ay, l2 = ex * ex + ey * ey;
        double t = l2 == 0 ? 0 : Math.Clamp(((px - s.Ax) * ex + (py - s.Ay) * ey) / l2, 0, 1);
        double x = s.Ax + ex * t - px, y = s.Ay + ey * t - py;
        return Math.Sqrt(x * x + y * y);
    }

    /// <summary>点が見える範囲の中か（偶奇の判定）</summary>
    public static bool Contains(IReadOnlyList<(double X, double Y)> poly, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            if ((poly[i].Y > y) != (poly[j].Y > y) && x < (poly[j].X - poly[i].X) * (y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }
}
