using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 埋め込み（embedded）と枠線（line）の辺（と、上書きでそうした範囲）: 辺の外の、描かない所を作る。
/// 形（建物の全体・当たり判定・影・ドアの通行口）は殻（shell）と同じ。描くとき、All（上面の中ほどから外）では外壁と上面の外側の輪郭線を、Faces では外壁を描かない
/// </summary>
sealed class HiddenWalls
{
    /// <summary>描かない所を作る幅（上面の外から。画像の余白より広ければよい）</summary>
    const double Margin = 1.5;

    readonly RoomOutline outline;
    /// <summary>辺ごとの、上書きの範囲（後の物が優先）</summary>
    readonly List<(double T0, double T1, string Kind)>[] overrides;

    public G All { get; } = Shapes.Empty;
    public G Faces { get; } = Shapes.Empty;

    /// <summary>R は床と壁面、lifted は scale 倍の厚さの上面までの形</summary>
    public HiddenWalls(RoomOutline outline, VertexOutline written, List<Door>? doors, G R, Func<double, G> lifted, EdgeWalls edgeWalls, List<CeilingShape> ceilings, double lineWidth)
    {
        this.outline = outline;
        overrides = outline.Edges.Select(_ => new List<(double T0, double T1, string Kind)>()).ToArray();
        foreach (var ov in written.WallOverrides ?? new())
        {
            var res = WallOverrideRanges.Resolve(written, doors, ov);   // 割合かドアの名前を、辺の始点 0・終点 1 の割合に
            if (res.Error != null || !WallKinds.KnownOverride(ov.Kind) || outline.IsOpen(res.Edge)) continue;   // 検査で知らせている
            overrides[res.Edge].Add((res.T0, res.T1, ov.Kind));
        }
        if (!outline.Edges.Any(i => BaseKind(i) is WallKinds.Embedded or WallKinds.Line || overrides[i].Any(o => o.Kind != WallKinds.Shell))) return;

        double highest = Math.Max(outline.Edges.Max(outline.HeightOf), ceilings.Select(c => c.Height).DefaultIfEmpty(0).Max());
        double W = outline.Widest + Math.Max(Margin, highest + 0.1);   // 外壁は壁の高さだけ下がるので、高い壁でも隠し切る
        double reach = highest + outline.Widest + 1e-6;                // 北の辺の R の縁は、輪郭から壁の高さだけ上
        var parts = new List<G>();        // 埋め込みの辺の外
        var lineParts = new List<G>();    // 枠線の辺の外（外壁だけを描かない）
        var facades = new List<G>();      // 外壁を描く南向きの辺の下（隣の埋め込みの辺が、ここまで隠さない）
        foreach (var poly in Shapes.Polys(R)) Outer(R, poly.Shell.Coordinates, W, reach, highest + lineWidth, parts, lineParts, facades);
        Corners(W, lineWidth, parts, lineParts);
        foreach (var e in outline.SameThickness ? [] : edgeWalls.WallEnds())
            if (KindAt(e.Edge.Index, e.Upper == outline.Next(e.Edge.Index).Y > outline.Vertices[e.Edge.Index].Y ? 1 : 0) is var kind && kind != WallKinds.Shell)
                (kind == WallKinds.Line ? lineParts : parts).Add(e.Strip(W));
        var shown = Shapes.Union(facades);
        G Outside(List<G> ps) => Shapes.Union(ps).Intersection(Shapes.BufferMitre(R, W)).Difference(R).Difference(shown);
        All = Outside(parts).Difference(lifted(0.5));
        Faces = lineParts.Count == 0 ? All : Shapes.Union([All, Outside(lineParts)]);
    }

    // ---------------------------------------------------------------- 壁の作り

    string BaseKind(int i) => outline.Kind(i) is WallKinds.Embedded or WallKinds.Line or WallKinds.Open ? outline.Kind(i)! : WallKinds.Shell;

    /// <summary>辺 i の上の割合 t の所の作り</summary>
    string KindAt(int i, double t)
    {
        var kind = BaseKind(i);
        foreach (var o in overrides[i]) if (t >= o.T0 - 1e-9 && t <= o.T1 + 1e-9) kind = o.Kind;
        return kind;
    }

    /// <summary>点の作り: 一番近い輪郭の線分の辺と、その辺の上の割合（頂点を結ぶ弦に射影）</summary>
    string KindNear(Coordinate p)
    {
        int i = outline.EdgeNear(p);
        var (a, c) = (outline.Vertices[i], outline.Next(i));
        double ex = c.X - a.X, ey = c.Y - a.Y, l2 = ex * ex + ey * ey;
        return KindAt(i, l2 < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * ex + (p.Y - a.Y) * ey) / l2, 0, 1));
    }

    static double R9(double v) => Math.Round(v, 9);
    /// <summary>座標は 9 桁に丸める（−1.9999999999999998 と −2 のような誤差で、合成が失敗しないように）</summary>
    static Coordinate Rounded(double x, double y) => new(R9(x), R9(y));

    // ---------------------------------------------------------------- 外の形

    /// <summary>R の縁（cs）の線分を、上書きの範囲の境目で切って、作りを決める</summary>
    List<(Coordinate A, Coordinate C, string Kind)> Pieces(Coordinate[] cs, double reach)
    {
        var cuts = new List<Coordinate>();
        foreach (int i in outline.Edges)
            foreach (var o in overrides[i])
                foreach (var t in new[] { o.T0, o.T1 })
                    cuts.Add(new Coordinate(outline.Vertices[i].X + (outline.Next(i).X - outline.Vertices[i].X) * t, outline.Vertices[i].Y + (outline.Next(i).Y - outline.Vertices[i].Y) * t));
        var pieces = new List<(Coordinate A, Coordinate C, string Kind)>();
        for (int j = 0; j + 1 < cs.Length; j++)
        {
            var a = cs[j]; var c = cs[j + 1];
            double ex = c.X - a.X, ey = c.Y - a.Y, l2 = ex * ex + ey * ey;
            if (l2 < 1e-18) continue;
            var us = new List<double> { 0, 1 };
            foreach (var q in cuts)
            {
                double u = ((q.X - a.X) * ex + (q.Y - a.Y) * ey) / l2;
                if (u <= 1e-9 || u >= 1 - 1e-9) continue;
                double px = a.X + ex * u - q.X, py = a.Y + ey * u - q.Y;
                if (Math.Sqrt(px * px + py * py) <= reach) us.Add(u);
            }
            us.Sort();
            for (int k = 0; k + 1 < us.Count; k++)
            {
                if (us[k + 1] - us[k] < 1e-9) continue;
                var pa = new Coordinate(a.X + ex * us[k], a.Y + ey * us[k]); var pc = new Coordinate(a.X + ex * us[k + 1], a.Y + ey * us[k + 1]);
                pieces.Add((pa, pc, KindNear(new Coordinate((pa.X + pc.X) / 2, (pa.Y + pc.Y) / 2))));
            }
        }
        return pieces;
    }

    /// <summary>R の縁の、埋め込みと枠線の線分の外へ、幅 W の四角形を足す。外壁を描く線分からは、外壁の下がる所（上面の厚さと drop）を facades に足す</summary>
    void Outer(G R, Coordinate[] cs, double W, double reach, double drop, List<G> parts, List<G> lineParts, List<G> facades)
    {
        var pieces = Pieces(cs, reach);
        // 線分ごとの外向きの法線
        var normals = pieces.Select(pc =>
        {
            double dx = pc.C.X - pc.A.X, dy = pc.C.Y - pc.A.Y, l = Math.Sqrt(dx * dx + dy * dy);
            double nx = dy / l, ny = -dx / l;
            if (R.Contains(Shapes.F.CreatePoint(new Coordinate((pc.A.X + pc.C.X) / 2 + nx * 1e-3, (pc.A.Y + pc.C.Y) / 2 + ny * 1e-3)))) { nx = -nx; ny = -ny; }
            return (X: nx, Y: ny);
        }).ToList();
        for (int j = 0; j < pieces.Count; j++)
        {
            var (a, c, kind) = pieces[j];
            if (kind == WallKinds.Shell && normals[j].Y < -1e-6)
            {
                double down = outline.Widest / -normals[j].Y + drop;
                facades.Add(Shapes.Quad(Rounded(a.X, a.Y), Rounded(c.X, c.Y), Rounded(c.X, c.Y - Math.Min(down, W)), Rounded(a.X, a.Y - Math.Min(down, W))));
            }
            if (kind is WallKinds.Shell or WallKinds.Open) continue;
            var into = kind == WallKinds.Line ? lineParts : parts;
            var (nx, ny) = normals[j];
            into.Add(Shapes.Quad(Rounded(a.X, a.Y), Rounded(c.X, c.Y), Rounded(c.X + nx * W, c.Y + ny * W), Rounded(a.X + nx * W, a.Y + ny * W)));
            // 埋め込みどうしの継ぎ目（角）は、角の外のくさびも埋める: 角の頂点から、前の線分と今の線分の外向きの法線で作る四角形
            // （R を W 太らせた形で切るので、角は留め継ぎの形になる）。くさびは 2 つの線分の外側だけで、隣の辺の上には広がらない
            int jp = (j - 1 + pieces.Count) % pieces.Count;
            if (pieces[jp].Kind is not (WallKinds.Shell or WallKinds.Open))
            {
                var (px, py) = normals[jp];
                if (Math.Abs(px * ny - py * nx) > 1e-9 || px * nx + py * ny < 0)   // 向きが変わる所だけ（まっすぐ続く所は要らない）
                {
                    into.Add(Shapes.Polygon(new[] { (R9(a.X), R9(a.Y)), (R9(a.X + px * W), R9(a.Y + py * W)), (R9(a.X + (px + nx) * W), R9(a.Y + (py + ny) * W)), (R9(a.X + nx * W), R9(a.Y + ny * W)) }).Buffer(0));
                }
            }
        }
    }

    /// <summary>南を向く埋め込み・枠線の辺の、両脇の縦の壁: 角の下に外壁の切れ端を残さない。枠線なら、角の下の線は残す</summary>
    void Corners(double W, double lineWidth, List<G> parts, List<G> lineParts)
    {
        var segments = outline.Segments;
        for (int i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            if (s.Open || s.Ny > -0.5) continue;
            foreach (var (at, next, right) in new[] { (s.A, segments[(i - 1 + segments.Count) % segments.Count], -1), (s.B, segments[(i + 1) % segments.Count], 1) })
            {
                if (next.Open || Math.Abs(next.Ny) > 0.02 || next.Nx * right < 0) continue;
                var kind = KindNear(new Coordinate(at.X + (s.A.X + s.B.X - 2 * at.X) * 1e-3, at.Y + (s.A.Y + s.B.Y - 2 * at.Y) * 1e-3));
                G Below(double width, double y) => Shapes.Box(Math.Min(at.X, at.X + right * width), y - W, Math.Max(at.X, at.X + right * width), y);
                if (kind is WallKinds.Embedded or WallKinds.Line) lineParts.Add(Below(next.Width + 1e-3, at.Y - s.Width + 1e-3));
                if (kind == WallKinds.Embedded) parts.Add(Below(next.Width - lineWidth, at.Y));
            }
        }
    }
}
