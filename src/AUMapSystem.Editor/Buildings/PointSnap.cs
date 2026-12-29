using AUMapSystem.Core;
using AUMapSystem.Geometry;

namespace AUMapSystem.Editor;

/// <summary>
/// ドラッグする点のスナップ。
///   ふつう       0.05 の格子にスナップする
///   Alt          スナップしない（0.0001 に丸めるだけ）
///   勧める点     Points（円弧の半円の点、なめらかにつながる点など）。ShiftOnly でない物は、Alt でなければいつでも、画面で reach 以内ならスナップする。
///                ShiftOnly の物は Shift を押しているときだけ
///   Shift        次の線のうち、画面で reach 以内の物にスナップする（丸めない）。2 本が近ければ、その交わる所（直角の角など）
///                - 直前・直後の点（Neighbors）と x が同じ線・y が同じ線
///                - Lines（前後の辺となめらかにつながる線。辺の延長・接線）
///                - どれも無ければ、直前・直後の点からの 45° の線
///                そろわなかった軸は、ふつう（Alt なら自由）
/// 座標は建物の座標系。unitsPerPixel は画面の 1 画素の長さ。結果には、スナップした理由（画面の下に出す）とガイドの線を付ける
/// </summary>
public static class PointSnap
{
    public const double Grid = 0.05;

    /// <summary>位置を 0.05 の格子にそろえる（free なら 0.0001 に丸めるだけ）</summary>
    public static RoomPoint OnGrid(double x, double y, bool free)
    {
        double R(double v) => Math.Round(free ? v : Math.Round(v / Grid) * Grid, 4);
        return new RoomPoint(R(x), R(y));
    }

    /// <summary>スナップする距離（画面の画素）</summary>
    public const double ReachPixels = 12;

    /// <summary>そろえる相手の点（Name は理由に出す名前。頂点の名前など）</summary>
    public sealed record Neighbor(RoomPoint P, string Name);
    /// <summary>勧める点</summary>
    /// <summary>曲線の点が、どの辺となめらかにつながるか（ボタンの出し分けに使う。理由の文章では見分けない）</summary>
    public enum Smooth { None, Both, Prev, Next }

    public sealed record Special(RoomPoint P, string Reason, bool ShiftOnly = false, Smooth Smooth = Smooth.None);
    /// <summary>スナップする線（Origin を通り、向き Dx, Dy）</summary>
    public sealed record SnapLine(RoomPoint Origin, double Dx, double Dy, string Reason);

    public sealed class Targets
    {
        public List<Neighbor> Neighbors { get; } = new();
        public List<Special> Points { get; } = new();
        public List<SnapLine> Lines { get; } = new();
    }

    /// <summary>ガイド: 線（Origin を通る向き Dx, Dy の線。相手の点 Origin に印）か、点（IsPoint。スナップした勧める点）</summary>
    public sealed record Guide(RoomPoint Origin, double Dx, double Dy, bool IsPoint);

    public sealed record Result(RoomPoint At, IReadOnlyList<Guide> Guides, IReadOnlyList<string> Reasons);

    public static Result Snap(RoomPoint raw, double unitsPerPixel, Targets t, bool shift, bool alt)
    {
        double reach = ReachPixels * unitsPerPixel;
        double Plain(double v) => alt ? Math.Round(v, 4) : Math.Round(Math.Round(v / Grid) * Grid, 4);
        var plain = new Result(new RoomPoint(Plain(raw.X), Plain(raw.Y)), Array.Empty<Guide>(), Array.Empty<string>());

        // ---- 勧める点
        if (!alt)
        {
            var sp = t.Points.Where(p => (shift || !p.ShiftOnly) && Dist(p.P, raw) <= reach).OrderBy(p => Dist(p.P, raw)).FirstOrDefault();
            if (sp != null) return new Result(sp.P, new[] { new Guide(sp.P, 0, 0, true) }, new[] { sp.Reason });
        }
        if (!shift) return plain;

        // ---- 線
        var lines = new List<(SnapLine L, bool Axis, char AxisName)>();
        foreach (var n in t.Neighbors)
        {
            lines.Add((new SnapLine(n.P, 0, 1, UiText.T("PointSnap.Snap.1", new { name = n.Name })), true, 'x'));
            lines.Add((new SnapLine(n.P, 1, 0, UiText.T("PointSnap.Snap.2", new { name = n.Name })), true, 'y'));
        }
        lines.AddRange(t.Lines.Select(l => (l, false, ' ')));
        var near = lines.Select(l => (l.L, l.Axis, l.AxisName, D: LineDist(l.L, raw))).Where(x => x.D <= reach).OrderBy(x => x.D).ToList();
        if (near.Count == 0)
        {
            // 45°
            var diag = t.Neighbors.SelectMany(n => new[]
            {
                new SnapLine(n.P, 1, 1, UiText.T("PointSnap.Snap.3", new { name = n.Name })), new SnapLine(n.P, 1, -1, UiText.T("PointSnap.Snap.3", new { name = n.Name })),
            }).Select(l => (L: l, D: LineDist(l, raw))).Where(x => x.D <= reach).OrderBy(x => x.D).FirstOrDefault();
            if (diag.L == null) return plain;
            return new Result(Round(Project(diag.L, raw)), new[] { G(diag.L) }, new[] { diag.L.Reason });
        }
        var first = near[0];
        // 同じ線（重なる線）の理由もまとめて出す（点 v1 と同じ y で、前の辺の接線でもある、など）
        bool Same(SnapLine x, SnapLine y) => Intersect(x, y) == null && LineDist(x, y.Origin) < 1e-9;
        List<string> ReasonsOf(SnapLine l) => near.Where(x => Same(x.L, l)).Select(x => x.L.Reason).Distinct().ToList();
        // 2 本目: 向きが違い、交わる所が近い物（x と y で直角の角、x と接線など）
        foreach (var second in near.Skip(1))
        {
            if (Intersect(first.L, second.L) is not { } ip || Dist(ip, raw) > reach * 1.5) continue;
            return new Result(Round(ip), new[] { G(first.L), G(second.L) }, ReasonsOf(first.L).Concat(ReasonsOf(second.L)).ToList());
        }
        var at = first.Axis
            ? first.AxisName == 'x' ? new RoomPoint(first.L.Origin.X, Plain(raw.Y)) : new RoomPoint(Plain(raw.X), first.L.Origin.Y)
            : Round(Project(first.L, raw));
        return new Result(at, new[] { G(first.L) }, ReasonsOf(first.L));
    }

    static Guide G(SnapLine l) => new(l.Origin, l.Dx, l.Dy, false);
    static RoomPoint Round(RoomPoint p) => new(Math.Round(p.X, 9), Math.Round(p.Y, 9));
    static double Dist(RoomPoint a, RoomPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    static RoomPoint Project(SnapLine l, RoomPoint p)
    {
        double len2 = l.Dx * l.Dx + l.Dy * l.Dy;
        double s = ((p.X - l.Origin.X) * l.Dx + (p.Y - l.Origin.Y) * l.Dy) / len2;
        return new RoomPoint(l.Origin.X + l.Dx * s, l.Origin.Y + l.Dy * s);
    }

    static double LineDist(SnapLine l, RoomPoint p) => Dist(Project(l, p), p);

    static RoomPoint? Intersect(SnapLine a, SnapLine b)
    {
        double den = a.Dx * b.Dy - a.Dy * b.Dx;
        if (Math.Abs(den) < 1e-9 * Math.Sqrt((a.Dx * a.Dx + a.Dy * a.Dy) * (b.Dx * b.Dx + b.Dy * b.Dy))) return null;
        double s = ((b.Origin.X - a.Origin.X) * b.Dy - (b.Origin.Y - a.Origin.Y) * b.Dx) / den;
        return new RoomPoint(a.Origin.X + a.Dx * s, a.Origin.Y + a.Dy * s);
    }

    /// <summary>2 本の線（点と向き）の交わる所（平行なら null）</summary>
    public static RoomPoint? Intersect(RoomPoint p, (double X, double Y) d, RoomPoint q, (double X, double Y) e) =>
        Intersect(new SnapLine(p, d.X, d.Y, ""), new SnapLine(q, e.X, e.Y, ""));

    // ---------------------------------------------------------------- 円弧

    /// <summary>
    /// 辺 a→c をちょうど半円の円弧にする通る点（両端が直径になる）: 中点から、辺に垂直に半径（辺の長さの半分）動いた所。
    /// Out は輪郭の外へふくらむ方、In は内へ。輪郭の向き ccw（左回りなら辺の右が外）
    /// </summary>
    public static (RoomPoint Out, RoomPoint In) Semicircle(RoomPoint a, RoomPoint c, bool ccw)
    {
        double dx = c.X - a.X, dy = c.Y - a.Y;
        double mx = (a.X + c.X) / 2, my = (a.Y + c.Y) / 2;
        // 半径 = 長さ / 2。外向きの法線 × 半径 = (dy, -dx) / 2（左回り）
        double ox = (ccw ? dy : -dy) / 2, oy = (ccw ? -dx : dx) / 2;
        static double R(double v) => Math.Round(v, 9);
        return (new RoomPoint(R(mx + ox), R(my + oy)), new RoomPoint(R(mx - ox), R(my - oy)));
    }

    /// <summary>
    /// a で向き (tx, ty) に接して出発し、c に着く円弧の、真ん中の点（通る点にすると、a で前の辺となめらかにつながる）。
    /// 向きが弦 a→c と平行なら円にならないので null
    /// </summary>
    public static RoomPoint? TangentArcMid(RoomPoint a, double tx, double ty, RoomPoint c)
    {
        double tl = Math.Sqrt(tx * tx + ty * ty);
        if (tl < 1e-12) return null;
        tx /= tl; ty /= tl;
        double nx = -ty, ny = tx;                            // 左の法線
        double cx = c.X - a.X, cy = c.Y - a.Y;
        double k = cx * nx + cy * ny;
        if (Math.Abs(k) < 1e-9 * Math.Sqrt(cx * cx + cy * cy)) return null;
        double r = (cx * cx + cy * cy) / (2 * k);            // 符号付き（正なら左回り）
        double ox = a.X + nx * r, oy = a.Y + ny * r;
        double t0 = Math.Atan2(a.Y - oy, a.X - ox), t1 = Math.Atan2(c.Y - oy, c.X - ox);
        double sweep = t1 - t0;
        if (r > 0) { while (sweep <= 0) sweep += 2 * Math.PI; } else { while (sweep >= 0) sweep -= 2 * Math.PI; }
        double tm = t0 + sweep / 2, R = Math.Abs(r);
        return new RoomPoint(Math.Round(ox + R * Math.Cos(tm), 9), Math.Round(oy + R * Math.Sin(tm), 9));
    }

    // ---------------------------------------------------------------- 辺の向き

    static VertexOutline Outline(Building b) => b.Outline.AsVertices() ?? throw new InvalidOperationException(UiText.T("PointSnap.Outline.1"));

    /// <summary>辺 i（頂点 i → 次の頂点）の、始点での進む向き（単位ではない）</summary>
    public static (double X, double Y) StartDir(Building b, int i) => EdgeDir(b, i, true);

    /// <summary>辺 i の、終点での進む向き</summary>
    public static (double X, double Y) EndDir(Building b, int i) => EdgeDir(b, i, false);

    static (double X, double Y) EdgeDir(Building b, int i, bool start)
    {
        var vs = Outline(b).Vertices;
        int n = vs.Count;
        i = ((i % n) + n) % n;
        var a = vs[i].At; var c = vs[(i + 1) % n].At;
        var cv = vs[i].Edge?.Curve;
        if (cv?.Bezier is { Count: > 0 } bz)
            return start ? (bz[0].X - a.X, bz[0].Y - a.Y) : (c.X - bz[^1].X, c.Y - bz[^1].Y);
        RoomPoint? through = cv?.Arc ?? (cv?.Circle is { } cc ? Curves.CirclePoints(a, c, cc, Curves.IsCcw(vs.Select(v => v.At).ToList())).Apex : null);
        if (through is { } th && Curves.Circle3(a, th, c) is { } circ)
        {
            // 進む向き: a → th → c が左回りなら、中心からの向きを左へ 90°
            bool left = (th.X - a.X) * (c.Y - th.Y) - (th.Y - a.Y) * (c.X - th.X) > 0;
            var p = start ? a : c;
            double rx = p.X - circ.X, ry = p.Y - circ.Y;
            return left ? (-ry, rx) : (ry, -rx);
        }
        return (c.X - a.X, c.Y - a.Y);
    }

    // ---------------------------------------------------------------- 輪郭の点のスナップ先

    /// <summary>頂点 i を動かすとき: 前後の頂点、前の前の辺・後の後の辺の延長（その間の辺が直線なら、なめらかにつながる）</summary>
    public static Targets ForVertex(Building b, int i)
    {
        var vs = Outline(b).Vertices;
        int n = vs.Count;
        var t = new Targets();
        int ip = (i + n - 1) % n, inx = (i + 1) % n;
        var vo = Outline(b);
        string L(int k) => Named.VertexLabel(vo, vs[((k % n) + n) % n]);
        t.Neighbors.Add(new Neighbor(vs[ip].At, L(ip)));
        t.Neighbors.Add(new Neighbor(vs[inx].At, L(inx)));
        if (n >= 4)
        {
            // 辺 ip→i が直線なら、前の辺（ip-1 → ip）の延長上で、ip でなめらかにつながる
            if (vs[ip].Edge?.Curve == null)
            {
                var d = EndDir(b, ip - 1);
                t.Lines.Add(new SnapLine(vs[ip].At, d.X, d.Y, UiText.T("PointSnap.ForVertex.1", new { ip = L(ip - 1), ip2 = L(ip), ip3 = L(ip) })));
            }
            if (vs[i].Edge?.Curve == null)
            {
                var d = StartDir(b, inx);
                t.Lines.Add(new SnapLine(vs[inx].At, d.X, d.Y, UiText.T("PointSnap.ForVertex.2", new { inx = L(inx), inx2 = L(inx + 1), inx3 = L(inx) })));
            }
        }
        return t;
    }

    /// <summary>
    /// 曲線の辺 i の制御点（ベジエ）か通る点（円弧）を動かすとき。k はベジエの制御点の番号（円弧は 0）。
    ///   円弧: 両端、半円の点（いつも）、前の辺・後の辺・両辺となめらかにつながる点（Shift）
    ///   ベジエ: 並びの前後、最初の制御点は前の辺の接線、最後の制御点は後の辺の接線（Shift）、制御点が 1 つなら両方の接線の交わる所（両辺となめらか）
    /// </summary>
    public static Targets ForCurvePoint(Building b, int i, int k)
    {
        var vs = Outline(b).Vertices;
        int n = vs.Count;
        var a = vs[i].At; var c = vs[(i + 1) % n].At;
        var vo = Outline(b);
        string L(int k) => Named.VertexLabel(vo, vs[((k % n) + n) % n]);
        string aId = L(i), cId = L(i + 1);
        var cv = vs[i].Edge!.Curve!;
        var t = new Targets();
        var tp = EndDir(b, i - 1);       // 前の辺の、a に着く向き
        var tn = StartDir(b, i + 1);     // 後の辺の、c を出る向き
        string prevName = UiText.T("PointSnap.ForCurvePoint.1", new { i = L(i - 1), aId = aId }), nextName = UiText.T("PointSnap.ForCurvePoint.2", new { cId = cId, i = L(i + 2) });
        if (cv.Arc != null)
        {
            t.Neighbors.Add(new Neighbor(a, aId));
            t.Neighbors.Add(new Neighbor(c, cId));
            var (o, iN) = Semicircle(a, c, Curves.IsCcw(vs.Select(v => v.At).ToList()));
            t.Points.Add(new Special(o, UiText.T("PointSnap.ForCurvePoint.3")));
            t.Points.Add(new Special(iN, UiText.T("PointSnap.ForCurvePoint.4")));
            var mp = TangentArcMid(a, tp.X, tp.Y, c);
            var mn = TangentArcMid(c, -tn.X, -tn.Y, a);
            // データの値は 0.0001 ほどに丸めてあるので、弦の 0.001 倍まで近ければ同じ点とみなす
            if (mp is { } p1 && mn is { } p2 && Dist(p1, p2) < 1e-3 * Math.Max(1, Dist(a, c)))
                t.Points.Add(new Special(p1, UiText.T("PointSnap.ForCurvePoint.5", new { prevName = prevName, nextName = nextName }), true, Smooth.Both));
            else
            {
                if (mp is { } q1) t.Points.Add(new Special(q1, UiText.T("PointSnap.ForCurvePoint.6", new { prevName = prevName }), true, Smooth.Prev));
                if (mn is { } q2) t.Points.Add(new Special(q2, UiText.T("PointSnap.ForCurvePoint.7", new { nextName = nextName }), true, Smooth.Next));
            }
        }
        else if (cv.Bezier is { } bz)
        {
            var chain = new List<(RoomPoint P, string Name)> { (a, aId) };
            chain.AddRange(bz.Select((q, j) => (q, UiText.T("PointSnap.ForCurvePoint.8", new { j = j }))));
            chain.Add((c, cId));
            t.Neighbors.Add(new Neighbor(chain[k].P, chain[k].Name));
            t.Neighbors.Add(new Neighbor(chain[k + 2].P, chain[k + 2].Name));
            if (k == 0) t.Lines.Add(new SnapLine(a, tp.X, tp.Y, UiText.T("PointSnap.ForCurvePoint.9", new { prevName = prevName, aId = aId })));
            if (k == bz.Count - 1) t.Lines.Add(new SnapLine(c, tn.X, tn.Y, UiText.T("PointSnap.ForCurvePoint.10", new { nextName = nextName, cId = cId })));
            if (bz.Count == 1 && Intersect(a, tp, c, tn) is { } both)
                t.Points.Add(new Special(Round(both), UiText.T("PointSnap.ForCurvePoint.5", new { prevName = prevName, nextName = nextName }), true, Smooth.Both));
        }
        return t;
    }
}
