using AUMapSystem.Core;

namespace AUMapSystem.Geometry;

/// <summary>折れ線の長さ・途中の点・部分</summary>
public static class Polyline
{
    public static double Distance(RoomPoint a, RoomPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public static RoomPoint Middle(RoomPoint a, RoomPoint b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    public static double Length(IReadOnlyList<RoomPoint> pts) => pts.Zip(pts.Skip(1), Distance).Sum();

    /// <summary>始点からの距離 from〜to の部分</summary>
    public static List<RoomPoint> Part(IReadOnlyList<RoomPoint> pts, double from, double to)
    {
        var part = new List<RoomPoint>();
        double done = 0;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            var (p, q) = (pts[i], pts[i + 1]);
            double len = Distance(p, q), start = done, s0 = Math.Max(from, done), s1 = Math.Min(to, done + len);
            if (len > 0 && s1 > s0)
            {
                RoomPoint At(double s) => new(p.X + (q.X - p.X) * (s - start) / len, p.Y + (q.Y - p.Y) * (s - start) / len);
                if (part.Count == 0) part.Add(At(s0));
                part.Add(At(s1));
            }
            done += len;
        }
        return part;
    }

    /// <summary>始点から at の所の点</summary>
    public static RoomPoint? PointAt(IReadOnlyList<RoomPoint> pts, double at) =>
        Part(pts, 0, at) is { Count: > 1 } part ? part[^1] : pts.Count > 0 ? pts[0] : null;

    /// <summary>点 q から折れ線までの、いちばん近い所の、始点からの距離</summary>
    public static double Along(IReadOnlyList<RoomPoint> pts, RoomPoint q)
    {
        double best = double.MaxValue, at = 0, done = 0;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            var (a, c) = (pts[i], pts[i + 1]);
            double len = Distance(a, c), dx = c.X - a.X, dy = c.Y - a.Y;
            double t = len == 0 ? 0 : Math.Clamp(((q.X - a.X) * dx + (q.Y - a.Y) * dy) / (len * len), 0, 1);
            double d = Distance(q, new RoomPoint(a.X + dx * t, a.Y + dy * t));
            if (d < best) (best, at) = (d, done + len * t);
            done += len;
        }
        return at;
    }

    /// <summary>始点から at の所の区間が、縦より横に長いか</summary>
    public static bool Horizontal(IReadOnlyList<RoomPoint> pts, double at)
    {
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            double len = Distance(pts[i], pts[i + 1]);
            if (at <= len || i + 2 == pts.Count) return Math.Abs(pts[i + 1].X - pts[i].X) >= Math.Abs(pts[i + 1].Y - pts[i].Y);
            at -= len;
        }
        return true;
    }

    // ---------------------------------------------------------------- 境界の通行口

    /// <summary>
    /// 幅 width の通行口を、境界に置ける位置（境界の始点からの、通行口の中心の距離）の範囲: 通行口が境界からはみ出さない [幅/2, 長さ − 幅/2]。
    /// 境界が通行口より短ければ、真ん中だけ
    /// </summary>
    public static (double Min, double Max) PassageRange(IReadOnlyList<RoomPoint> pts, double width)
    {
        double len = Length(pts), half = width / 2;
        return len >= width ? (Math.Round(half, 4), Math.Round(len - half, 4)) : (len / 2, len / 2);
    }

    /// <summary>at を、幅 width の通行口の置ける範囲に収める（step があれば、その刻みに丸める）</summary>
    public static double ClampPassage(IReadOnlyList<RoomPoint> pts, double width, double at, double step = 0)
    {
        if (step > 0) at = Math.Round(at / step) * step;
        var (min, max) = PassageRange(pts, width);
        return Math.Round(Math.Clamp(at, min, max), 4);
    }
}
