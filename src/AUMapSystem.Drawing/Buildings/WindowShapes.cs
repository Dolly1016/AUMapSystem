using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>窓の、まっすぐな部分 1 つ。A → B は、見る人の左から右への下端の線。From・To は、窓の左端からの長さ</summary>
public sealed record WindowPiece(G Quad, Coordinate A, Coordinate B, double From, double To, bool Outer);

/// <summary>窓 1 つの形</summary>
/// <param name="Pointer">窓を書いた所（JSON Pointer）</param>
/// <param name="Partition">領域の境界の窓なら、境界の番号</param>
/// <param name="Pieces">見えている壁面の上の部分（左右の壁には無い）</param>
/// <param name="Gap">影を無くす窓の、壁の上面を抜く所（影が残る窓は空）</param>
public sealed record WindowShape(string Pointer, int? Partition, WallWindow Window, WindowStyle Style, double WallHeight, List<WindowPiece> Pieces, G Gap)
{
    public G Area => Shapes.Union(Pieces.Select(p => p.Quad));
}

static class WindowShapes
{
    /// <summary>壁面がほとんど見えない向き</summary>
    const double Side = 0.02;

    /// <param name="floorMode">輪郭の線が、南の壁でも足元（ふつうは、壁の上端の内側の線）</param>
    public static List<WindowShape> Build(MapProject project, Building b, VertexOutline vo, Func<RoomPoint, RoomPoint> place, double tolerance, bool ccw,
        Func<int, double> height, Func<int, double> thickness, Func<int, bool> open, bool floorMode, IReadOnlyList<DoorInfo> doors, List<CeilingShape> ceilings, string file, DiagnosticLog diags)
    {
        var made = new List<WindowShape>();
        var used = new List<(int Edge, double From, double To)>();
        for (int k = 0; k < (b.Windows?.Count ?? 0); k++)
        {
            var w = b.Windows![k];
            if (w.Full == true) continue;   // GlassEdges
            string ptr = $"/windows/{k}";
            int i = vo.Vertices.FindIndex(v => Names.Same(v.Id, w.Edge ?? ""));
            if (i < 0 || project.AssetType(WindowStyle.Section, w.Type) == null) continue;   // 参照の検査で知らせている
            if (open(i)) { diags.Add(DiagnosticCode.WindowOnOpenEdge, file, ptr + "/edge", new { edge = Named.VertexLabel(b, w.Edge ?? "") }); continue; }
            var style = WindowStyle.Of(project, w);
            var line = Curves.EdgeLine(vo, i, tolerance);
            double T = thickness(i);
            var spots = Spots(w, style, Polyline.Length(line), file, ptr, diags);
            var others = doors.Where(d => d.Edge == i).Select(d => (At: Polyline.Along(line.Select(place).ToList(), new(d.Center.X, d.Center.Y)), d.Width));
            Overlaps(others.Select(d => (d.At - d.Width / 2, d.At + d.Width / 2)), used.Where(o => o.Edge == i).Select(o => (o.From, o.To)), spots, style, file, ptr, diags);
            used.AddRange(spots.Select(at => (i, at - style.Width / 2, at + style.Width / 2)));
            foreach (double at in spots)
            {
                double H = height(i), from = at - style.Width / 2, to = at + style.Width / 2;
                // 曲線の天井の下では、天井の線まで
                var foot = Polyline.Part(line, from, to).Select(place).ToList();
                var above = ceilings.FirstOrDefault(c => c.Edges.Contains(i));
                if (above != null) H = foot.Zip(foot.Skip(1), (p, q) => above.Lowest(new(p.X, p.Y), new(q.X, q.Y))).DefaultIfEmpty(H).Min();
                if (!(style.Height > 0) || style.Bottom < 0 || style.Bottom + style.Height > H + 1e-6) { diags.Add(DiagnosticCode.WindowHeightRange, file, ptr, new { bottom = style.Bottom, height = style.Height, wall = H }); break; }

                var outer = Outward(foot, ccw, T);
                var pieces = new List<WindowPiece>();
                var gap = new List<G>();
                double done = 0, total = Polyline.Length(foot);
                for (int s = 0; s + 1 < foot.Count; s++)
                {
                    var (p, q) = (foot[s], foot[s + 1]);
                    double len = Polyline.Distance(p, q);
                    if (len < 1e-9) continue;
                    double ny = -(q.X - p.X) / len * (ccw ? 1 : -1);
                    var (po, qo) = (outer[s], outer[s + 1]);
                    // 壁の上面の、内側の縁の高さ。左右の壁は、床と同じ高さで切る
                    double top = ny > Side ? H : ny < -Side && floorMode ? H : 0;
                    if (!style.Shadow && above != null) gap.Add(above.Rim(p.X, q.X, 0.02));
                    else if (!style.Shadow)
                    {
                        // 上面の両側へ少しはみ出させて、薄い影を残さない
                        const double Past = 0.02;
                        Coordinate At(RoomPoint a, RoomPoint c, double t) => new(a.X + (c.X - a.X) * t, a.Y + (c.Y - a.Y) * t + top);
                        double e = T > 0 ? Past / T : 0;
                        gap.Add(Shapes.Quad(At(p, po, -e), At(q, qo, -e), At(q, qo, 1 + e), At(p, po, 1 + e)));
                    }
                    if (Math.Abs(ny) > Side)
                    {
                        // 内壁は足元の線から上へ、外壁は壁の外の線から下（floor では上）へ見える
                        bool outside = ny < 0;
                        double lift = style.Bottom - (outside && !floorMode ? H : 0);
                        var (a, c) = outside ? (po, qo) : (p, q);
                        var (l, r, u0, u1) = a.X <= c.X ? (a, c, done, done + len) : (c, a, total - done - len, total - done);
                        var (A, B) = (new Coordinate(l.X, l.Y + lift), new Coordinate(r.X, r.Y + lift));
                        pieces.Add(new(Shapes.Quad(A, B, new(B.X, B.Y + style.Height), new(A.X, A.Y + style.Height)), A, B, u0, u1, outside));
                    }
                    done += len;
                }
                made.Add(new(ptr, null, w, style, H, pieces, Shapes.Union(gap)));
            }
        }
        return made;
    }

    /// <summary>窓の中心の位置。壁からはみ出す窓があれば、1 つも置かない</summary>
    static List<double> Spots(WallWindow w, WindowStyle style, double length, string file, string ptr, DiagnosticLog diags)
    {
        var spots = w.Spots(length);
        if (style.Width > 0 && spots.All(at => at >= style.Width / 2 - 1e-6 && at <= length - style.Width / 2 + 1e-6)) return spots;
        double worst = spots.DefaultIfEmpty(0).MaxBy(at => Math.Abs(at - length / 2));
        diags.Add(DiagnosticCode.WindowOverflow, file, ptr + (w.Positions != null ? "/positions" : w.At != null ? "/at" : ""), new { length, at = Math.Round(worst, 4), width = style.Width });
        return [];
    }

    /// <summary>ドア・通行口（doors）と、ほかの窓に重なる窓を知らせる</summary>
    static void Overlaps(IEnumerable<(double From, double To)> doors, IEnumerable<(double From, double To)> windows, List<double> spots, WindowStyle style, string file, string ptr, DiagnosticLog diags)
    {
        double half = style.Width / 2;
        bool Hit(IEnumerable<(double From, double To)> others) => others.Any(o => spots.Any(at => o.To > at - half + 1e-6 && o.From < at + half - 1e-6));
        void Add(string what) => diags.Add(DiagnosticCode.WindowOverlap, file, ptr, new { what });
        if (Hit(doors)) Add(UiText.T("AssetCatalog.KindName.2"));
        if (Hit(windows) || spots.Order().Zip(spots.Order().Skip(1)).Any(p => p.Second - p.First < style.Width - 1e-6)) Add(UiText.T("asset.kind.window"));
    }

    /// <summary>領域の境界の壁の窓。壁面は、境界の線の南側に、壁の厚さの半分だけ離れた足元から立つ</summary>
    /// <param name="thin">境界の壁（壁面は、見える所だけ）</param>
    public static List<WindowShape> OnPartitions(MapProject project, Building b, List<ThinWall> thin, double H, double T, Func<RoomPoint, RoomPoint> place, string file, DiagnosticLog diags)
    {
        var made = new List<WindowShape>();
        var faces = thin.SelectMany(w => w.Faces).ToList();
        foreach (var (p, pi) in (b.Interior?.Partitions ?? new()).Select((p, i) => (p, i)))
        {
            if (p.Windows is not { Count: > 0 } || p.Wall is { IsSet: true, Value: null }) continue;   // 壁の無い境界は、検査で知らせている
            double t = p.Wall.Value?.Kind == PartitionWallKinds.Thick ? T : p.Wall.Value?.Thickness ?? 0.1;
            var line = p.Points.Select(place).ToList();
            var open = (p.Passages ?? new()).Select(o => (o.At - o.Width / 2, o.At + o.Width / 2)).Concat((p.Doors ?? new()).Select(d =>
            {
                double half = MapLayout.DoorWidth(project, new Door { Type = d.Type }, Polyline.Horizontal(line, d.At)) / 2;
                return (d.At - half, d.At + half);
            })).ToList();
            var used = new List<(double From, double To)>();
            foreach (var (w, k) in p.Windows.Select((w, k) => (w, k)))
            {
                string ptr = $"/interior/partitions/{pi}/windows/{k}";
                if (w.Full == true)
                {
                    if (p.Windows.Count > 1) diags.Add(DiagnosticCode.WindowOverlap, file, ptr, new { what = UiText.T("asset.kind.window") });
                    continue;   // GlassEdges
                }
                if (project.AssetType(WindowStyle.Section, w.Type) == null) continue;   // 参照の検査で知らせている
                var style = WindowStyle.Of(project, w);
                var spots = Spots(w, style, Polyline.Length(line), file, ptr, diags);
                if (spots.Count == 0) continue;
                if (!(style.Height > 0) || style.Bottom < 0 || style.Bottom + style.Height > H + 1e-6) { diags.Add(DiagnosticCode.WindowHeightRange, file, ptr, new { bottom = style.Bottom, height = style.Height, wall = H }); continue; }
                Overlaps(open, used, spots, style, file, ptr, diags);
                used.AddRange(spots.Select(at => (at - style.Width / 2, at + style.Width / 2)));
                foreach (double at in spots) made.Add(OnPartition(w, style, Polyline.Part(line, at - style.Width / 2, at + style.Width / 2), pi, ptr, t, H, faces));
            }
        }
        foreach (var hidden in made.GroupBy(w => w.Pointer).Where(g => g.All(w => w.Pieces.Count == 0 && w.Style.Shadow))) diags.Add(DiagnosticCode.WindowNoEffect, file, hidden.Key);
        return made;
    }

    static WindowShape OnPartition(WallWindow w, WindowStyle style, List<RoomPoint> foot, int partition, string ptr, double t, double H, List<Shapes.Face> faces)
    {
        var (right, left) = (Outward(foot, true, t / 2), Outward(foot, false, t / 2));
        var (wideRight, wideLeft) = (Outward(foot, true, t / 2 + 0.02), Outward(foot, false, t / 2 + 0.02));
        var pieces = new List<WindowPiece>();
        var gap = new List<G>();
        double done = 0, total = Polyline.Length(foot);
        for (int s = 0; s + 1 < foot.Count; s++)
        {
            double len = Polyline.Distance(foot[s], foot[s + 1]), x = len < 1e-9 ? 0 : (foot[s + 1].X - foot[s].X) / len;
            if (len < 1e-9) continue;
            bool seen = Math.Abs(x) > Side;
            Coordinate Top(RoomPoint q) => new(q.X, q.Y + (seen ? H : 0));   // 左右を向く壁は、床と同じ高さで切る
            if (!style.Shadow) gap.Add(Shapes.Quad(Top(wideRight[s]), Top(wideRight[s + 1]), Top(wideLeft[s + 1]), Top(wideLeft[s])));
            if (seen)
            {
                var (a, c, u0, u1) = x > 0 ? (right[s], right[s + 1], done, done + len) : (left[s + 1], left[s], total - done - len, total - done);
                var (A, B) = (new Coordinate(a.X, a.Y), new Coordinate(c.X, c.Y));
                // 同じ足元の線に立つ壁面の、見えている所だけ
                var shown = Shapes.Union(faces.Where(f => new LineSegment(f.A, f.B) is var on && on.Length > 1e-9 && on.DistancePerpendicular(A) < 1e-3 && on.DistancePerpendicular(B) < 1e-3).Select(f => (G)f.Quad));
                (A, B) = (new(A.X, A.Y + style.Bottom), new(B.X, B.Y + style.Bottom));
                var quad = Shapes.SolidIntersection(Shapes.Quad(A, B, new(B.X, B.Y + style.Height), new(A.X, A.Y + style.Height)), shown);
                if (quad.Area > 1e-6) pieces.Add(new(quad, A, B, u0, u1, false));
            }
            done += len;
        }
        return new(ptr, partition, w, style, H, pieces, Shapes.Union(gap));
    }

    /// <summary>窓を、見えている壁の分だけにする。exterior は外壁の見える所、openings はドア・通行口の開口</summary>
    public static List<WindowShape> Shown(List<WindowShape> windows, Func<G> exterior, G openings, string file, DiagnosticLog diags)
    {
        if (windows.Count == 0) return windows;
        var outside = exterior();
        return windows.Select(w =>
        {
            var left = w.Pieces.Select(p => p with { Quad = Shapes.SolidDifference(p.Outer ? p.Quad.Intersection(outside) : p.Quad, openings) }).Where(p => p.Quad.Area > 1e-6).ToList();
            return w with { Pieces = left };
        }).GroupBy(w => w.Pointer).SelectMany(g =>
        {
            if (g.All(w => w.Pieces.Count == 0 && w.Style.Shadow)) diags.Add(DiagnosticCode.WindowNoEffect, file, g.Key + "/edge");
            return g;
        }).ToList();
    }

    /// <summary>線を、壁の外へ d だけずらした点</summary>
    static List<RoomPoint> Outward(List<RoomPoint> line, bool ccw, double d)
    {
        double side = ccw ? 1 : -1;
        (double X, double Y) Normal(int s)
        {
            double dx = line[s + 1].X - line[s].X, dy = line[s + 1].Y - line[s].Y, l = Math.Max(1e-12, Math.Sqrt(dx * dx + dy * dy));
            return (dy / l * side, -dx / l * side);
        }
        return line.Select((p, i) =>
        {
            var (a, b) = (Normal(Math.Max(0, i - 1)), Normal(Math.Min(line.Count - 2, i)));
            double x = a.X + b.X, y = a.Y + b.Y, l = Math.Max(0.5, x * x + y * y);   // (a + b) · 2 / |a + b|² で、どちらの線からも d だけ離れる
            return new RoomPoint(p.X + x * 2 / l * d, p.Y + y * 2 / l * d);
        }).ToList();
    }
}
