using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 立っている物（壁・柱）。画像の上の位置ではなく、床の上の位置で持つ
/// </summary>
/// <remarks>
/// 床の上の点 (x, y) の、高さ z の所は、画像では (x, y + z) に見える。
/// だから、画像で見える天井の y は、床の上の y ではない。天井を高さだけ下ろした所が足元（Foot）。
/// 前後は足元の y だけで決まる（小さいほど手前）。物ごとに手前・奥を指定する設定は作らない（床の上の位置と食い違う画像になる）
/// </remarks>
public sealed record WallSolid(G Foot, double Height);

/// <summary>柵のある所の、柵と立っている物の前後</summary>
public static class RailingDepth
{
    const double Tie = 1e-3;

    /// <summary>柵の画像のうち、手前に立っている物に隠れる画素を消す</summary>
    /// <param name="image">柵の画像（左下がワールドの x0, y0）</param>
    /// <param name="line">柵の足元の線（左から右）</param>
    /// <param name="height">柵の高さ</param>
    /// <param name="wallEnds">始点と終点が壁に当たるか。壁に当たる端より先にはみ出した部品は、壁の中にある物とする</param>
    /// <param name="half">縁の線の太さの半分。壁の縁の線は、壁から外へこれだけはみ出す</param>
    public static void Hide(Rgba8Image image, double x0, double y0, double ppu, Coordinate[] line, double height, (bool Start, bool End) wallEnds, IEnumerable<WallSolid> solids, double half)
    {
        double x1 = x0 + image.Width / ppu, y1 = y0 + image.Height / ppu;
        var near = solids.Select(s => (Foot: Shapes.BufferMitre(s.Foot, half), s.Height)).Where(s => s.Foot.EnvelopeInternal is var e && e.MaxX > x0 && e.MinX < x1 && e.MaxY + s.Height > y0 && e.MinY < y1).ToList();
        if (near.Count == 0) return;
        for (int px = 0; px < image.Width; px++)
        {
            double x = x0 + (px + 0.5) / ppu;
            var spans = near.SelectMany(s => Column(s.Foot, x).Select(c => (From: c.From + half, To: c.To - half, s.Height))).ToList();
            if (spans.Count == 0) continue;
            for (int py = 0; py < image.Height; py++)
            {
                int i = (py * image.Width + px) * 4 + 3;
                if (image.Data[i] == 0) continue;
                double y = y0 + (image.Height - py - 0.5) / ppu;
                var (foot, past) = Foot(line, height, wallEnds, x, y);
                foreach (var s in spans)
                {
                    if (y < s.From - half || y > s.To + s.Height + half) continue;
                    if (past ? s.From > foot + Tie : s.From >= foot - Tie) continue;   // 壁の足元の方が奥なら、柵は壁の手前
                    image.Data[i] = 0;
                    break;
                }
            }
        }
    }

    /// <summary>画素 (x, y) に写っている柵の、足元の y。Past は、壁に当たる端より先か</summary>
    static (double Y, bool Past) Foot(Coordinate[] line, double height, (bool Start, bool End) wallEnds, double x, double y)
    {
        (double D, double Y, bool Past) best = (double.MaxValue, 0, false);
        for (int i = 0; i + 1 < line.Length; i++)
        {
            var (a, b) = (line[i], line[i + 1]);
            double dx = b.X - a.X, dy = b.Y - a.Y, dist, foot;
            bool past = false;
            if (Math.Abs(dx) > 0.1 * Math.Sqrt(dx * dx + dy * dy))
            {
                double u = (x - a.X) / dx, k = Math.Clamp(u, 0, 1);
                past = u < 0 && i == 0 && wallEnds.Start || u > 1 && i + 2 == line.Length && wallEnds.End;
                foot = a.Y + dy * k;
                dist = Distance(x - (a.X + dx * k), Outside(y, foot, foot + height));
            }
            else
            {
                // 縦に続く所は、手すり（柵の上の端）がその画素に見える足元
                double lo = Math.Min(a.Y, b.Y), hi = Math.Max(a.Y, b.Y);
                foot = Math.Clamp(y - height, lo, hi);
                dist = Distance(x - (a.X + b.X) / 2, Outside(y, lo, hi + height));
            }
            if (dist < best.D - 1e-9 || dist < best.D + 1e-9 && foot < best.Y) best = (dist, foot, past);
        }
        return (best.Y, best.Past);
    }

    static double Distance(double dx, double dy) => dx * dx + dy * dy;
    static double Outside(double v, double lo, double hi) => v < lo ? lo - v : v > hi ? v - hi : 0;

    internal static IEnumerable<(double From, double To)> Column(G g, double x)
    {
        var e = g.EnvelopeInternal;
        if (x < e.MinX || x > e.MaxX) yield break;
        var hit = g.Intersection(Shapes.F.CreateLineString([new(x, e.MinY - 1), new(x, e.MaxY + 1)]));
        for (int i = 0; i < hit.NumGeometries; i++)
            if (hit.GetGeometryN(i) is LineString { IsEmpty: false } l) yield return (l.EnvelopeInternal.MinY, l.EnvelopeInternal.MaxY);
    }
}
