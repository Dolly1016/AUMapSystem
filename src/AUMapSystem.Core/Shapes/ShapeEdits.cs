namespace AUMapSystem.Core;

/// <summary>形（ShapeSpec）の種類</summary>
public enum ShapeKind { Rect, Circle, Polygon, Curve }

/// <summary>
/// 形（ShapeSpec。背景の輪郭など）の編集。どれも新しい形を返す（元は変えない）。
/// つまみ（Handles）:
///   矩形     4 つの角（0: 左下、1: 右下、2: 右上、3: 左上）。角を動かすと、向かいの角は動かない
///   円       0: 中心（円ごと動く）、1: 半径（中心の右）
///   多角形   頂点（並びの番号）
///   曲線     曲線の点（並びの番号）
/// </summary>
public static class ShapeEdits
{
    public static ShapeKind KindOf(ShapeSpec s) => s.Circle != null ? ShapeKind.Circle : s.Polygon != null ? ShapeKind.Polygon : s.Curve != null ? ShapeKind.Curve : ShapeKind.Rect;

    /// <summary>頂点を足し引きできる形（多角形・曲線）</summary>
    public static bool HasVertices(ShapeSpec s) => s.Polygon != null || s.Curve != null;

    /// <summary>画面で曲線を折れ線にするときの許容差（単位）</summary>
    public const double ViewTolerance = 0.005;

    /// <summary>中心 center、幅 w・高さ h の矩形</summary>
    public static ShapeSpec Rect(WorldPoint center, double w, double h) =>
        new() { Rect = new[] { center.X - w / 2, center.Y - h / 2, center.X + w / 2, center.Y + h / 2 } };

    public static List<WorldPoint> Handles(ShapeSpec s)
    {
        switch (KindOf(s))
        {
            case ShapeKind.Circle:
                var c = s.Circle!;
                return new() { c.Center, new(c.Center.X + c.Radius, c.Center.Y) };
            case ShapeKind.Polygon:
                return s.Polygon!.ToList();
            case ShapeKind.Curve:
                return s.Curve!.Select(q => q.At).ToList();
            default:
                var r = s.Rect!;
                return new() { new(r[0], r[1]), new(r[2], r[1]), new(r[2], r[3]), new(r[0], r[3]) };
        }
    }

    /// <summary>つまみ index を to へ動かす（矩形は、向かいの角を残して並べ直す）</summary>
    public static ShapeSpec MoveHandle(ShapeSpec s, int index, WorldPoint to)
    {
        switch (KindOf(s))
        {
            case ShapeKind.Circle:
                var c = s.Circle!;
                if (index == 0) return s with { Circle = c with { Center = to } };
                double r = Math.Sqrt((to.X - c.Center.X) * (to.X - c.Center.X) + (to.Y - c.Center.Y) * (to.Y - c.Center.Y));
                return s with { Circle = c with { Radius = Math.Max(0.25, Math.Round(r, 4)) } };
            case ShapeKind.Polygon:
                var pg = s.Polygon!.ToList();
                pg[index] = to;
                return s with { Polygon = pg };
            case ShapeKind.Curve:
                var cv = s.Curve!.ToList();
                cv[index] = cv[index] with { At = to };
                return s with { Curve = cv };
            default:
                var h = Handles(s);
                var opposite = h[(index + 2) % 4];
                return s with { Rect = new[] { Math.Min(to.X, opposite.X), Math.Min(to.Y, opposite.Y), Math.Max(to.X, opposite.X), Math.Max(to.Y, opposite.Y) } };
        }
    }

    /// <summary>辺の中ほど（番号 i は、頂点 i と i + 1 の間）。open なら、最後の点から最初の点への辺は無い。頂点の無い形は空</summary>
    public static List<WorldPoint> Midpoints(ShapeSpec s, bool open = false)
    {
        if (s.Curve is { Count: >= 2 } cv) return CurveMidpoints(cv, !open);
        if (s.Polygon is not { Count: >= 2 } pg) return new();
        return pg.Select((p, i) => { var q = pg[(i + 1) % pg.Count]; return new WorldPoint((p.X + q.X) / 2, (p.Y + q.Y) / 2); }).ToList();
    }

    /// <summary>曲線の辺の中ほど（ベジエの t = 0.5。番号 i は、点 i と i + 1 の間）。開いた曲線（closed でない）は、最後の点から最初の点への辺を除く</summary>
    static List<WorldPoint> CurveMidpoints(IReadOnlyList<CurvePoint> cv, bool closed)
    {
        var outp = new List<WorldPoint>();
        int segs = closed ? cv.Count : cv.Count - 1;
        for (int i = 0; i < segs; i++)
        {
            var (p1, c1, c2, p2) = SmoothCurves.Segment(cv, closed, i);
            outp.Add(new((p1.X + 3 * c1.X + 3 * c2.X + p2.X) / 8, (p1.Y + 3 * c1.Y + 3 * c2.Y + p2.Y) / 8));
        }
        return outp;
    }

    /// <summary>曲線の点 index の角（corner）を切り替える</summary>
    public static ShapeSpec ToggleCorner(ShapeSpec s, int index)
    {
        var cv = s.Curve!.ToList();
        cv[index] = cv[index] with { Corner = cv[index].Corner == true ? null : true };
        return s with { Curve = cv };
    }

    /// <summary>多角形・曲線の頂点 after の後に、頂点 at を足す</summary>
    public static ShapeSpec InsertVertex(ShapeSpec s, int after, WorldPoint at)
    {
        if (s.Curve is { } c0)
        {
            var cl = c0.ToList();
            cl.Insert(after + 1, new CurvePoint { At = at });
            return s with { Curve = cl };
        }
        var pg = s.Polygon!.ToList();
        pg.Insert(after + 1, at);
        return s with { Polygon = pg };
    }

    /// <summary>頂点 index を消す（min 個より少なくなるなら null）</summary>
    public static ShapeSpec? RemoveVertex(ShapeSpec s, int index, int min = 3)
    {
        if (s.Curve is { } cv && cv.Count > min) return s with { Curve = cv.Where((_, i) => i != index).ToList() };
        if (s.Polygon is { } pg && pg.Count > min) return s with { Polygon = pg.Where((_, i) => i != index).ToList() };
        return null;
    }

    /// <summary>形ごと (dx, dy) 動かす</summary>
    public static ShapeSpec Translate(ShapeSpec s, double dx, double dy)
    {
        WorldPoint M(WorldPoint p) => new(Math.Round(p.X + dx, 4), Math.Round(p.Y + dy, 4));
        return KindOf(s) switch
        {
            ShapeKind.Circle => s with { Circle = s.Circle! with { Center = M(s.Circle!.Center) } },
            ShapeKind.Polygon => s with { Polygon = s.Polygon!.Select(M).ToList() },
            ShapeKind.Curve => s with { Curve = s.Curve!.Select(q => q with { At = M(q.At) }).ToList() },
            _ => s with { Rect = new[] { Math.Round(s.Rect![0] + dx, 4), Math.Round(s.Rect[1] + dy, 4), Math.Round(s.Rect[2] + dx, 4), Math.Round(s.Rect[3] + dy, 4) } },
        };
    }

    /// <summary>
    /// ほかの種類にする: 矩形・円 → 多角形は輪郭の点（円は 16 角形）、多角形・円 → 矩形は外接矩形、矩形・多角形 → 円は外接矩形に内接する円。
    /// 曲線へは、多角形の頂点を曲線の点にする（矩形の角は角のまま。円は 8 点）。曲線から多角形へは、曲線の点を頂点にする
    /// </summary>
    public static ShapeSpec Convert(ShapeSpec s, ShapeKind kind)
    {
        var from = KindOf(s);
        if (from == kind) return s;
        if (kind == ShapeKind.Curve)
        {
            var pts = from == ShapeKind.Curve ? s.Curve!.Select(q => q.At).ToList() : from == ShapeKind.Circle ? Outline(s, 8) : Handles(s);
            return new ShapeSpec { Curve = pts.Select(p => new CurvePoint { At = new(Math.Round(p.X, 4), Math.Round(p.Y, 4)), Corner = from == ShapeKind.Rect ? true : null }).ToList() };
        }
        if (from == ShapeKind.Curve && kind == ShapeKind.Polygon) return new ShapeSpec { Polygon = Handles(s) };
        var o = Outline(s, 16);
        double x0 = o.Min(p => p.X), y0 = o.Min(p => p.Y), x1 = o.Max(p => p.X), y1 = o.Max(p => p.Y);
        return kind switch
        {
            ShapeKind.Polygon => new ShapeSpec { Polygon = o.Select(p => new WorldPoint(Math.Round(p.X, 4), Math.Round(p.Y, 4))).ToList() },
            ShapeKind.Circle => new ShapeSpec { Circle = new CircleShape { Center = new((x0 + x1) / 2, (y0 + y1) / 2), Radius = Math.Max(0.25, Math.Round(Math.Min(x1 - x0, y1 - y0) / 2, 4)) } },
            _ => new ShapeSpec { Rect = new[] { x0, y0, x1, y1 } },
        };
    }

    /// <summary>輪郭の点の並び（円は segments 角形）</summary>
    public static List<WorldPoint> Outline(ShapeSpec s, int segments = 64)
    {
        if (KindOf(s) == ShapeKind.Circle)
        {
            var c = s.Circle!;
            return Enumerable.Range(0, segments).Select(i => new WorldPoint(c.Center.X + c.Radius * Math.Cos(2 * Math.PI * i / segments), c.Center.Y + c.Radius * Math.Sin(2 * Math.PI * i / segments))).ToList();
        }
        if (s.Curve is { } cv) return SmoothCurves.Flatten(cv, true, ViewTolerance);
        return Handles(s);
    }

    public static bool Contains(ShapeSpec s, WorldPoint p) => Inside(Outline(s), p);

    /// <summary>点 p が、閉じた折れ線の中にあるか</summary>
    public static bool Inside(IReadOnlyList<WorldPoint> ring, WorldPoint p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y) && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }
}
