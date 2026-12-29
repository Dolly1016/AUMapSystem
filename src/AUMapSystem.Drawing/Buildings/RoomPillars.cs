using System.Text.Json.Nodes;
using AUMapSystem.Geometry;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using NetTopologySuite.LinearReferencing;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>柱を立てる: 決まった位置・辺に沿った並び・辺の上の位置</summary>
static class RoomPillars
{
    public static (List<PillarPart> Drawn, List<PillarStand> Stands) Build(MapProject project, Building b, VertexOutline vo, List<RoomPoint> vs, LineString loop, G F, G Ftrue, G R, G Bfull, G O,
        double H, Func<Coordinate, double> at, List<CeilingShape> ceilings, Func<Coordinate, double> thickness, bool floorMode, Func<RoomPoint, RoomPoint> place,
        string file, DiagnosticLog diags)
    {
        var outp = new List<PillarPart>();
        var stands = new List<PillarStand>();
        var list = b.Interior?.Pillars ?? new();
        for (int k = 0; k < list.Count; k++)
        {
            var pl = list[k];
            string ptr = $"/interior/pillars/{k}";
            if (pl.Shape?.Polygon is { } poly && pl.Type == null)
            {
                // 形を直接書いた柱: 足元の形を上へ H だけ掃く
                var S = Shapes.Orient(Shapes.Polygon(poly.Select(place).Select(p => (p.X, p.Y))).Buffer(0));
                var (V, faces) = Shapes.SweepUp(S, H);
                outp.Add(new PillarPart(V, Shapes.Translate(S, 0, H), faces, true, null, H));
                continue;
            }
            if (project.AssetType(PillarType.Section, pl.Type) is not var (pack, def)) continue;   // 参照の検査で知らせている
            var type = PillarType.Of(def, pl.Override);
            var (collider, pattern) = (type.Collider, type.Pattern);
            bool layered = type.Layered || pl.Outside;   // 壁の外側の柱も、別のレイヤーにする
            var (tall, own) = (type.Height, type.Own);
            // out = 張り出す向き。多角形は、x が壁に沿う向き（左から右）、y が壁の線から張り出す向き
            G Footprint(double x, double y, Coordinate? toward = null, bool turned = false)
            {
                switch (type.Foot)
                {
                    case PillarFoot.Polygon { Points: var points }:
                        var to = toward ?? new(0, -1);
                        bool aside = Math.Abs(to.X) > Math.Abs(to.Y) + 1e-6;
                        return Shapes.Polygon(points.Select(q => aside ? (x + Math.Sign(to.X) * q.Y, y + q.X) : (x + q.X, y + (to.Y > 0 ? q.Y : -q.Y)))).Buffer(0);
                    case PillarFoot.Rect size:
                        var (w, h) = turned ? (size.Depth, size.Width) : (size.Width, size.Depth);
                        return Shapes.Box(x - w / 2, y - h / 2, x + w / 2, y + h / 2);
                    case PillarFoot.Circle circle: return Shapes.Circle(x, y, circle.Radius);
                    default: throw new System.Diagnostics.UnreachableException();
                }
            }
            // 壁の線と天井の線のうち、傾きの大きい方の法線
            static Coordinate Steeper(Coordinate wall, Coordinate top) => Math.Abs(top.X) > Math.Abs(wall.X) ? top : wall;
            // 頭を、付いている壁へ入れる。円は中心が壁の線の上にあるので、そのままで届く。
            // 多角形は、縁の線が壁の線と重ならないように少し入れる。傾いた壁では、奥の角が届くまで入れる（部屋の中に見える幅は変わらない）
            G Rooted(G shape, Coordinate toward, Coordinate nrm)
            {
                if (type.Foot is PillarFoot.Circle) return shape;
                bool turned = Math.Abs(nrm.X) > Math.Abs(nrm.Y) + 1e-6;
                var e = shape.EnvelopeInternal;
                double reach = (turned ? Math.Abs(nrm.Y / nrm.X) * e.Height / 2 : Math.Abs(nrm.X / nrm.Y) * e.Width / 2) + (type.Foot is PillarFoot.Polygon ? 0.05 : 0);
                return reach < 1e-6 ? shape : Shapes.Sweep(shape, turned ? -Math.Sign(toward.X) * reach : 0, turned ? 0 : -Math.Sign(toward.Y) * reach);
            }
            if (pl.At is { } atp)
            {
                double h = own ?? tall ?? H;
                var c = place(atp);
                var full = Footprint(c.X, c.Y);
                var S = full.Intersection(F);
                if (S.IsEmpty) { diags.Add(DiagnosticCode.PillarOutsideFloor, file, ptr); continue; }
                var (V, faces) = Shapes.SweepUp(S, h);
                if (layered) { stands.Add(new(k, pl, new Coordinate(c.X, c.Y), full, h, null, collider, V, Shapes.Translate(S, 0, h)) { Seen = full, Head = Shapes.Translate(full, 0, h) }); continue; }
                outp.Add(new PillarPart(V, Shapes.Translate(S, 0, h), faces, collider, Shapes.Translate(full, 0, h), h, pattern, pack));
                continue;
            }
            int Index(string? id) => id == null ? -1 : vo.Vertices.FindIndex(v => Names.Same(v.Id, id));
            var (from, to) = pl.Edge != null ? (Index(pl.Edge), 0) : (Index(pl.Along?.From), Index(pl.Along?.To));
            if (from < 0 || to < 0) continue;
            double off = pl.Offset ?? 0;
            List<(Coordinate P, Coordinate N)> spots;
            if (pl.Edge != null)
            {
                var (min, max) = PillarSpots.Range(project, b, from, pl.Outside);
                foreach (var s in (pl.Positions ?? []).Where(s => s < min - 1e-6 || s > max + 1e-6))
                    diags.Add(DiagnosticCode.PillarOutsideEdge, file, ptr, new { edge = Named.VertexLabel(vo, vo.Vertices[from]), at = Math.Round(s, 3), min = Math.Round(min, 3), max = Math.Round(max, 3) });
                spots = PillarSpots.Of(project, b, pl).Select(s => (place(s.Point), s.Outward)).Select(s => (new Coordinate(s.Item1.X, s.Item1.Y), new Coordinate(s.Outward.X, s.Outward.Y))).ToList();
            }
            else spots = WallPositions(vs, loop, Ftrue, from, to, pl.Count ?? 1, pl.Span ?? 1.0);
            foreach (var (p, nrm) in spots)
            {
                // 曲線の天井の下では、天井の線まで。頭は、線の傾きに合わせて壁へ入れる
                var above = nrm.Y > 0.02 ? ceilings.FirstOrDefault(c => c.Over(p)) : null;
                var slope = above?.NormalAt(p) ?? nrm;
                double wall = above?.HeightAt(p) ?? at(new Coordinate(p.X, p.Y)), hp = own ?? wall;
                // 輪郭が天井の位置を表す壁では、足元は壁の高さだけ下にある
                bool foot = nrm.Y > 0.02 || floorMode && nrm.Y < -0.02;
                double way = pl.Outside ? 1 : -1;
                var toward = new Coordinate(nrm.X * way, nrm.Y * way);
                if (layered)
                {
                    double away = off + (pl.Outside ? thickness(p) : 0);
                    var stand = new Coordinate(p.X + nrm.X * away, p.Y + nrm.Y * away - (foot ? 0 : wall));
                    bool turned = Math.Abs(nrm.X) > Math.Abs(nrm.Y) + 1e-6;   // 左右の壁では、幅が壁に沿うように向きを変える
                    var whole = Footprint(stand.X, stand.Y, toward, turned);
                    var rooted = Rooted(whole, toward, Steeper(nrm, slope));
                    // 見える体は、壁の上面と同じ高さで壁に埋まらない所の、下（部屋の画像に描く柱と同じ決め方）
                    var level = Shapes.Translate(rooted, 0, wall);
                    var seen = Shapes.Union(Shapes.Polys(Shapes.Translate(pl.Outside ? level.Difference(Bfull) : level.Intersection(R), 0, -wall)));
                    if (seen.IsEmpty || seen.Area < Shapes.Eps) continue;
                    var (swept, _) = Shapes.SweepUp(Shapes.Orient(seen), hp);
                    var blocked = pl.Outside ? swept.Difference(R) : swept.Intersection(R);
                    if (!O.IsEmpty && blocked.Intersection(O).Area > Shapes.Eps) diags.Add(DiagnosticCode.PillarOverDoor, file, ptr, new { x = p.X, y = p.Y });
                    stands.Add(new(k, pl, stand, whole, hp, turned ? nrm.X > 0 ? "east" : "west" : nrm.Y > 0 ? "north" : "south", collider, blocked, Shapes.Translate(seen, 0, hp))
                    {
                        Seen = seen, Head = Shapes.Translate(rooted, 0, hp), Joined = Math.Abs(hp - wall) < 1e-3, Along = nrm.Y >= 0 ? new(nrm.Y, -nrm.X) : new(-nrm.Y, nrm.X), Facing = !pl.Outside && nrm.Y > 0.02,
                    });
                    continue;
                }
                var cc = new Coordinate(p.X + nrm.X * off, p.Y + nrm.Y * off + (foot ? hp : hp - wall));
                var top = Rooted(Footprint(cc.X, cc.Y, toward), toward, Steeper(nrm, slope));
                if (above is { Cap: false }) top = top.Intersection(R);   // 上面の無い天井の線からは、はみ出さない
                var E = top.Intersection(R);
                if (E.IsEmpty || E.Area < Shapes.Eps) continue;
                var (V0, faces0) = Shapes.SweepUp(Shapes.Translate(E, 0, -hp), hp);
                var V = V0.Intersection(R);
                var pfaces = new List<Shapes.Face>();
                foreach (var f in faces0)
                {
                    var g = f.Quad.Intersection(R).Difference(E);
                    if (!g.IsEmpty && g.Area > Shapes.Eps)
                        foreach (var gp in Shapes.Polys(g)) pfaces.Add(new Shapes.Face(gp, f.A, f.B));
                }
                if (!O.IsEmpty && V.Intersects(O))
                    diags.Add(DiagnosticCode.PillarOverDoor, file, ptr, new { x = p.X, y = p.Y });
                outp.Add(new PillarPart(V, E, pfaces, collider, top, hp, pattern, pack));
            }
        }
        return (outp, stands);
    }

    /// <summary>輪郭の from 番目の頂点から to 番目の頂点までの、輪郭の線の上の等間隔の位置と外向きの法線（今の wall_positions）</summary>
    static List<(Coordinate P, Coordinate N)> WallPositions(List<RoomPoint> vs, LineString loop, G F, int frm, int to, int count, double span)
    {
        int n = vs.Count;
        var lil = new LengthIndexedLine(loop);
        double L = loop.Length;
        double Proj(RoomPoint p) => lil.Project(new Coordinate(p.X, p.Y));
        double Mod(double x) => ((x % L) + L) % L;
        double sa = Proj(vs[frm]), sb = Proj(vs[to]), nxt = Proj(vs[(frm + 1) % n]);
        bool forward = Mod(nxt - sa) < L / 2;
        double d = frm == to ? L : forward ? Mod(sb - sa) : Mod(sa - sb);
        if (count <= 0) return new();
        var fr = count == 1 ? new[] { 0.5 } : Enumerable.Range(0, count).Select(i => (1 - span) / 2 + span * i / (count - 1)).ToArray();
        var outp = new List<(Coordinate, Coordinate)>();
        foreach (var f in fr)
        {
            double s = forward ? Mod(sa + f * d) : Mod(sa - f * d);
            var p = lil.ExtractPoint(s);
            var q0 = lil.ExtractPoint(Mod(s - 1e-3)); var q1 = lil.ExtractPoint(Mod(s + 1e-3));
            double tx = q1.X - q0.X, ty = q1.Y - q0.Y, tl = Math.Sqrt(tx * tx + ty * ty);
            if (tl == 0) tl = 1;
            double nx = -ty / tl, ny = tx / tl;
            if (F.Contains(Shapes.F.CreatePoint(new Coordinate(p.X + nx * 0.01, p.Y + ny * 0.01)))) { nx = -nx; ny = -ny; }
            outp.Add((p, new Coordinate(nx, ny)));
        }
        return outp;
    }
}
