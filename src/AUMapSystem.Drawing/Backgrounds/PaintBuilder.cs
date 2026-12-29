using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Operation.Buffer;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>塗り分けた面の 1 つ（色、形。Base は背景の地の色の面）</summary>
public sealed record PaintFace(float[] Color, G Geometry, bool Base);

/// <summary>
/// 描き込みが使う物: メッシュアセットの定義（節、"パック/UID"）と、散布の範囲のマスクの画素
/// </summary>
public sealed class PaintSources
{
    public required Func<string, string?, JsonObject?> Asset { get; init; }
    public required Func<PaintMaskSpec, PaintMask?> Mask { get; init; }

    /// <summary>プロジェクトのアセットパックとファイルから（まだ書いていない変更も読む）</summary>
    public static PaintSources For(MapProject project)
    {
        var cache = new Dictionary<string, PaintMask?>(StringComparer.OrdinalIgnoreCase);
        return new PaintSources
        {
            Asset = (section, reference) => MeshAssets.Find(project.Packs, section, reference),
            Mask = spec => cache.TryGetValue(spec.Image, out var read) ? read : cache[spec.Image] = ScatterMask.Read(project.Files, spec.Image),
        };
    }
}

/// <summary>
/// 背景の描き込み（backgrounds[].paint）を、重ならない面に塗り分ける。Polus の地面のメッシュと同じ作り:
///   背景の面（形 − くり抜き）を地の色の面として始め、描き込みを上から順に重ねる。描き込みの形は、それより前の面から抜き、新しい面にする。
///   どの点も、ちょうど 1 つの面に入る（三角形も重ならない）。面は色ごとにまとめる。
///   area     形を塗る。rim は縁の内側の帯（形 − 形を内へ rim.width 縮めた物）
///   path     点を通る曲線（開いた曲線）を中心に、幅 width の道。端は丸い
///   scatter  散布ブラシの絵を、範囲の中にだけ置く（範囲からはみ出す物は置かない）。範囲は、within を書けばその描き込みの描いた所、
///            書かなければ、まだ何も描いていない地（地の色の面の残り）。mask を書けば、ブラシで塗った所（2 値）とも重ねる
///            （絵の点がどれもマスクの中にある物だけを置く）。
///            向きは angle ± angleJitter の中で決める。絵どうしは重ならず、小さい方の size の 0.1 倍より近づけない。並びは seed で決まる（同じ seed なら、いつも同じ）
///   stamp    メッシュスタンプの絵を、at に angle・scale で置く（面の外は切る）
/// 曲線・道の端の丸みは、折れ線にする許容差（tolerance）で点の数が決まる
/// </summary>
public static class PaintBuilder
{
    /// <summary>1 つの散布で置く数の上限</summary>
    public const int MaxItems = 20000;


    /// <summary>曲線の点を通る折れ線（開いた曲線）</summary>
    public static LineString PathLine(IReadOnlyList<CurvePoint> pts, double tol) =>
        Shapes.F.CreateLineString(SmoothCurves.Flatten(pts, false, tol).Select(p => new Coordinate(p.X, p.Y)).ToArray());

    /// <summary>半径 r の丸みを許容差 tol で描く時の、4 分の 1 周の分け数</summary>
    static int Quadrant(double r, double tol)
    {
        if (r <= tol) return 2;
        double theta = 2 * Math.Acos(1 - tol / r);
        return Math.Clamp((int)Math.Ceiling(Math.PI / 2 / theta), 2, 48);
    }

    /// <summary>道の形（幅 width の、端の丸い帯）</summary>
    public static G PathShape(IReadOnlyList<CurvePoint> pts, double width, double tol)
    {
        var line = PathLine(pts, tol);
        if (line.NumPoints < 2) return Shapes.Empty;
        return BufferOp.Buffer(line, width / 2, new BufferParameters { EndCapStyle = EndCapStyle.Round, JoinStyle = JoinStyle.Round, QuadrantSegments = Quadrant(width / 2, tol) });
    }

    static float[] Color(string? c, float[] fallback) => c != null && MapColor.TryParse(c, out var v) ? v : fallback;


    /// <summary>
    /// 背景 bg の塗り分けた面（地の色の面が先頭。描き込みが無ければ地の色の面だけ）。背景の面が空なら空。
    /// diags を渡せば、散布の数の上限を超えた時に知らせる（aumap・ptr は場所）
    /// </summary>
    public static List<PaintFace> Faces(BackgroundSpec bg, float[] baseColor, double tol, PaintSources? src = null, DiagnosticLog? diags = null, string? aumap = null, string? ptr = null)
    {
        var outp = new List<PaintFace>();
        if (MeshBuilder.Fill(bg.Shape, bg.Holes, tol) is not { IsEmpty: false } area) return outp;
        var faces = new List<PaintFace> { new(baseColor, area, true) };
        var painted = new Dictionary<string, G>(StringComparer.OrdinalIgnoreCase);
        var list = bg.Paint ?? new();
        for (int i = 0; i < list.Count; i++)
        {
            var q = list[i];
            if (q.Hidden == true) continue;
            var color = Color(q.Color, baseColor);
            var pieces = new List<(float[] Color, G Geom)>();
            G? drawn = null;
            switch (q.Kind)
            {
                case "area" when q.Shape != null && MeshBuilder.Shape(q.Shape, tol) is { } s:
                    drawn = Shapes.SolidIntersection(s, area);
                    AddWithRim(pieces, drawn, color, q.Rim, tol);
                    break;
                case "path" when q.Points is { Count: >= 2 } pts && q.Width is > 0 and var w:
                    drawn = Shapes.SolidIntersection(PathShape(pts, w, tol), area);
                    AddWithRim(pieces, drawn, color, q.Rim, tol);
                    break;
                case "scatter" when q.Density is > 0 && q.Size is { Length: 2 } sz && sz[0] > 0 && sz[0] <= sz[1] && Art.Of(src?.Asset(MeshAssets.BrushSection, q.Brush)) is { } art:
                    G region = q.Within == null ? faces.Where(f => f.Base).Select(f => f.Geometry).FirstOrDefault() ?? Shapes.Empty
                        : painted.TryGetValue(q.Within, out var wg) ? wg : Shapes.Empty;
                    PaintMask? mask = null;
                    if (q.Mask is { } mspec)
                    {
                        mask = src!.Mask(mspec);
                        if (mask == null) region = Shapes.Empty;   // 範囲の画像が無い（検査で知らせている）
                    }
                    var colors = (q.Colors is { Count: > 0 } cs ? cs : new List<string> { q.Color ?? "" }).Select(c => Color(c, MapColor.Darker(baseColor))).ToList();
                    var items = Scatter(region, mask, q.Mask, q.Density!.Value, sz[0], sz[1], art, q.Angle ?? 0, q.AngleJitter ?? 180, q.Seed ?? 1, colors, tol, out int wanted);
                    if (wanted > MaxItems && diags != null)
                        diags.Add(DiagnosticCode.PaintTooMany, aumap ?? "", $"{ptr}/paint/{i}", new { id = bg.Id, index = i + 1, count = wanted, max = MaxItems });
                    foreach (var grp in items.GroupBy(t => MapColor.Hex(t.Color)))
                        pieces.Add((grp.First().Color, Shapes.Union(grp.Select(t => t.Geom).ToList())));
                    drawn = pieces.Count > 0 ? Shapes.Union(pieces.Select(p => p.Geom).ToList()) : null;
                    break;
                case "stamp" when q.At is { } at && q.Scale is null or > 0 && Art.Of(src?.Asset(MeshAssets.StampSection, q.Stamp), center: false) is { } stamp:
                    double scale = q.Scale ?? 1, rad = (q.Angle ?? 0) * Math.PI / 180;
                    foreach (var (c, g) in stamp.Pieces(p => Place(p, at.X, at.Y, scale, rad), scale, null, color, tol))
                        if (Shapes.SolidIntersection(g, area) is { IsEmpty: false } cut) pieces.Add((c, cut));
                    drawn = pieces.Count > 0 ? Shapes.Union(pieces.Select(p => p.Geom).ToList()) : null;
                    break;
            }
            if (q.Id != null) painted[q.Id] = drawn ?? Shapes.Empty;
            if (drawn is not { IsEmpty: false }) continue;
            // 前の面から抜き、新しい面を足す（重ならない）
            faces = faces.Select(f => f with { Geometry = Shapes.SolidDifference(f.Geometry, drawn) }).Where(f => !f.Geometry.IsEmpty && f.Geometry.Area > 1e-10).ToList();
            foreach (var (c, g) in pieces)
                if (!g.IsEmpty && g.Area > 1e-10) faces.Add(new PaintFace(c, g, false));
        }
        // 色ごとにまとめる（地の色の面は先頭のまま、ほかの面とはまとめない）
        outp.AddRange(faces.Where(f => f.Base));
        foreach (var grp in faces.Where(f => !f.Base).GroupBy(f => MapColor.Hex(f.Color)))
        {
            var gs = grp.Select(f => f.Geometry).ToList();
            outp.Add(new PaintFace(grp.First().Color, gs.Count == 1 ? gs[0] : Shapes.Union(gs), false));
        }
        return Weld(outp);
    }

    /// <summary>
    /// 継ぎ目をそろえる: どの面の頂点も、ほかの面の辺の上にあれば、その辺にも頂点として足す（T 字の継ぎ目を無くす）。
    /// 例えば、道と道の縁の帯にまたがる筋は、帯の側にだけ交点の頂点ができる。そのままだと三角形の辺が食い違い、ゲームで細い隙間が見えることがある
    /// </summary>
    static List<PaintFace> Weld(List<PaintFace> faces)
    {
        if (faces.Count < 2) return faces;
        const double cell = 0.05, eps = 1e-7;
        var grid = new Dictionary<(long, long), List<Coordinate>>();
        (long, long) Cell(double x, double y) => ((long)Math.Floor(x / cell), (long)Math.Floor(y / cell));
        foreach (var f in faces)
            foreach (var c in f.Geometry.Coordinates)
            {
                var k = Cell(c.X, c.Y);
                if (!grid.TryGetValue(k, out var l)) grid[k] = l = new();
                l.Add(c);
            }
        Coordinate[] Ring(Coordinate[] cs)
        {
            var outp = new List<Coordinate>(cs.Length);
            var on = new List<(double T, Coordinate C)>();
            for (int i = 0; i + 1 < cs.Length; i++)
            {
                var a = cs[i]; var b = cs[i + 1];
                outp.Add(a);
                double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
                if (l2 < 1e-18) continue;
                on.Clear();
                var (x0, y0) = Cell(Math.Min(a.X, b.X) - eps, Math.Min(a.Y, b.Y) - eps);
                var (x1, y1) = Cell(Math.Max(a.X, b.X) + eps, Math.Max(a.Y, b.Y) + eps);
                for (long gx = x0; gx <= x1; gx++)
                    for (long gy = y0; gy <= y1; gy++)
                    {
                        if (!grid.TryGetValue((gx, gy), out var l)) continue;
                        foreach (var c in l)
                        {
                            double t = ((c.X - a.X) * dx + (c.Y - a.Y) * dy) / l2;
                            if (t <= 1e-9 || t >= 1 - 1e-9) continue;
                            double cross = (c.X - a.X) * dy - (c.Y - a.Y) * dx;
                            if (cross * cross / l2 > eps * eps) continue;
                            if (!on.Any(o => o.C.Equals2D(c))) on.Add((t, c));
                        }
                    }
                foreach (var (_, c) in on.OrderBy(o => o.T)) outp.Add(c.Copy());
            }
            outp.Add(cs[^1]);
            return outp.ToArray();
        }
        G Fix(G g)
        {
            var polys = Shapes.Polys(g).Select(p => Shapes.F.CreatePolygon(
                Shapes.F.CreateLinearRing(Ring(p.ExteriorRing.Coordinates)),
                p.InteriorRings.Select(h => Shapes.F.CreateLinearRing(Ring(h.Coordinates))).ToArray())).ToArray();
            return polys.Length == 1 ? polys[0] : Shapes.F.CreateMultiPolygon(polys);
        }
        return faces.Select(f => f with { Geometry = Fix(f.Geometry) }).ToList();
    }

    static void AddWithRim(List<(float[], G)> pieces, G drawn, float[] color, RimSpec? rim, double tol)
    {
        if (drawn.IsEmpty) return;
        if (rim == null) { pieces.Add((color, drawn)); return; }
        double w = rim.Width ?? RimSpec.DefaultWidth;
        var inner = BufferOp.Buffer(drawn, -w, new BufferParameters { JoinStyle = JoinStyle.Round, QuadrantSegments = Quadrant(w, tol) });
        var band = Shapes.SolidDifference(drawn, inner);
        if (!inner.IsEmpty) pieces.Add((color, inner));
        pieces.Add((Color(rim.Color, MapColor.Darker(color)), band));
    }

    /// <summary>絵の点 p を、大きさ scale・角度 rad（ラジアン）で回して (x, y) に置いた点</summary>
    static WorldPoint Place(WorldPoint p, double x, double y, double scale, double rad)
    {
        double c = Math.Cos(rad), s = Math.Sin(rad);
        return new(x + (p.X * c - p.Y * s) * scale, y + (p.X * s + p.Y * c) * scale);
    }

    /// <summary>
    /// メッシュアセットの絵。面の点（曲線か多角形）と色と縁の帯。center なら、点を外接する四角の真ん中が原点になるようにずらし、
    /// Extent（四角の長い辺）を持つ（散布ブラシ。大きさを size に合わせる）
    /// </summary>
    public sealed record Art(List<(List<CurvePoint> Points, bool Curve, string? Color, RimSpec? Rim)> Faces, double Extent, double Jitter)
    {
        public static Art? Of(JsonObject? def, bool center = true)
        {
            var faces = MeshAssets.Faces(def).Where(f => f.Shape.Problem() == null).ToList();
            if (faces.Count == 0 || MeshAssets.Bounds(faces) is not { } b) return null;
            double cx = center ? (b.X0 + b.X1) / 2 : 0, cy = center ? (b.Y0 + b.Y1) / 2 : 0;
            double extent = Math.Max(b.X1 - b.X0, b.Y1 - b.Y0);
            if (extent <= 1e-9) return null;
            return new Art(faces.Select(f =>
            {
                var (pts, curve) = MeshAssets.Points(f.Shape);
                return (pts.Select(p => p with { At = new(p.At.X - cx, p.At.Y - cy) }).ToList(), curve, f.Color, f.Rim);
            }).ToList(), extent, MeshAssets.Jitter(def));
        }

        /// <summary>
        /// 絵の面（色、形）。点を xf で置く。jitter を渡せば、点を 1 つずつ Extent × Jitter までずらす（乱数は jitter から）。
        /// 色の無い面は fill の色。後の面は前の面の上（前の面から抜く）。縁の帯の幅は scale 倍
        /// </summary>
        public List<(float[] Color, G Geom)> Pieces(Func<WorldPoint, WorldPoint> xf, double scale, Random? jitter, float[] fill, double tol)
        {
            var outp = new List<(float[] Color, G Geom)>();
            double amp = Extent * Jitter;
            foreach (var (pts, curve, color, rim) in Faces)
            {
                var moved = pts.Select(p =>
                {
                    var at = jitter != null && amp > 0 ? new WorldPoint(p.At.X + (jitter.NextDouble() * 2 - 1) * amp, p.At.Y + (jitter.NextDouble() * 2 - 1) * amp) : p.At;
                    return p with { At = xf(at) };
                }).ToList();
                var ring = curve ? SmoothCurves.Flatten(moved, true, Math.Max(tol, Extent * scale / 60)) : moved.Select(p => p.At).ToList();
                var g = Ring(ring);
                if (g.IsEmpty) continue;
                for (int k = 0; k < outp.Count; k++) outp[k] = (outp[k].Color, Shapes.SolidDifference(outp[k].Geom, g));
                var c = color != null && MapColor.TryParse(color, out var v) ? v : fill;
                var mine = new List<(float[], G)>();
                AddWithRim(mine, g, c, rim == null ? null : rim with { Width = (rim.Width ?? RimSpec.DefaultWidth) * scale }, tol);
                outp.AddRange(mine);
            }
            return outp.Where(p => !p.Geom.IsEmpty && p.Geom.Area > 1e-12).ToList();
        }
    }

    /// <summary>メッシュアセットの絵の面（原点のまま、大きさ 1。エディタで絵を描くとき。色の無い面は fill の色）</summary>
    public static List<PaintFace> ArtFaces(IEnumerable<MeshFace> faces, float[] fill, double tol)
    {
        var def = new JsonObject();
        MeshAssets.WriteFaces(def, faces);
        if (Art.Of(def, center: false) is not { } art) return new();
        return art.Pieces(p => p, 1, null, fill, tol).Select(p => new PaintFace(p.Color, p.Geom, false)).ToList();
    }

    /// <summary>
    /// 散布の物（色、形）。region の中（mask を渡せば、その範囲とも重ねる）にだけ置く。数は density × 面積（上限 MaxItems。wanted は上限の前の数）。
    /// 向きは angle ± angleJitter（度）。物どうしは重ならず、min × 0.1 より近づけない
    /// </summary>
    public static List<(G Geom, float[] Color)> Scatter(G region, PaintMask? mask, PaintMaskSpec? mspec, double density, double min, double max, Art art,
        double angle, double angleJitter, int seed, List<float[]> colors, double tol, out int wanted)
    {
        var outp = new List<(G, float[])>();
        wanted = 0;
        if (region.IsEmpty) return outp;
        var env = region.EnvelopeInternal;
        var prep = PreparedGeometryFactory.Prepare(region);
        double area = region.Area;
        if (mask != null && mspec != null)
        {
            // マスクの範囲の画素で、範囲（region）に入る物を数える。置く所も、その画素の入る四角に絞る
            if (mask.OnBounds() is not { } ob) return outp;
            double ppu = mspec.Ppu ?? PaintMask.DefaultPpu;
            double mx0 = mspec.Origin.X + ob.X0 / ppu, mx1 = mspec.Origin.X + (ob.X1 + 1) / ppu;
            double my0 = mspec.Origin.Y + (mask.Height - 1 - ob.Y1) / ppu, my1 = mspec.Origin.Y + (mask.Height - ob.Y0) / ppu;
            env = env.Intersection(new Envelope(mx0, mx1, my0, my1));
            if (env.IsNull) return outp;
            int count = 0;
            var locator = new NetTopologySuite.Algorithm.Locate.IndexedPointInAreaLocator(region);
            for (int y = ob.Y0; y <= ob.Y1; y++)
                for (int x = ob.X0; x <= ob.X1; x++)
                {
                    if (!mask.On(x, y)) continue;
                    var c = new Coordinate(mspec.Origin.X + (x + 0.5) / ppu, mspec.Origin.Y + (mask.Height - 1 - y + 0.5) / ppu);
                    if (locator.Locate(c) != Location.Exterior) count++;
                }
            area = count / (ppu * ppu);
        }
        wanted = (int)Math.Round(density * area);
        if (wanted <= 0) return outp;
        int target = Math.Min(wanted, MaxItems);
        var rnd = new Random(seed);
        double reach = max * (1 + 2 * art.Jitter) * 0.75, gap = min * 0.1;   // 物の中心から外れの点までの長さ（の上限の目安）
        var grid = new Dictionary<(long, long), List<G>>();
        (long, long) Cell(double x, double y) => ((long)Math.Floor(x / (2 * reach + gap)), (long)Math.Floor(y / (2 * reach + gap)));
        bool Free(G g, double x, double y)
        {
            var (cx, cy) = Cell(x, y);
            for (long gx = cx - 1; gx <= cx + 1; gx++)
                for (long gy = cy - 1; gy <= cy + 1; gy++)
                    if (grid.TryGetValue((gx, gy), out var l))
                        foreach (var o in l)
                            if (o.IsWithinDistance(g, gap)) return false;
            return true;
        }
        bool InMask(G g) => mask == null || mspec == null || g.Coordinates.All(c => mask.Inside(mspec, c.X, c.Y));
        int tries = target * 30;
        while (outp.Count < target && tries-- > 0)
        {
            // 乱数は 1 回に同じ数だけ引く（置けなかった物でも引くので、並びは seed だけで決まる）
            double x = env.MinX + rnd.NextDouble() * env.Width, y = env.MinY + rnd.NextDouble() * env.Height;
            double size = min + rnd.NextDouble() * (max - min);
            double deg = angle + (rnd.NextDouble() * 2 - 1) * angleJitter;
            var color = colors[colors.Count > 1 ? rnd.Next(colors.Count) : 0];
            int sub = rnd.Next();
            if (mask != null && mspec != null && !mask.Inside(mspec, x, y)) continue;
            double scale = size / art.Extent, rad = deg * Math.PI / 180;
            var pieces = art.Pieces(p => Place(p, x, y, scale, rad), scale, new Random(sub), color, tol);
            if (pieces.Count == 0) continue;
            var whole = pieces.Count == 1 ? pieces[0].Geom : Shapes.Union(pieces.Select(p => p.Geom).ToList());
            if (whole.IsEmpty || !prep.Covers(whole) || !InMask(whole) || !Free(whole, x, y)) continue;
            var key = Cell(x, y);
            if (!grid.TryGetValue(key, out var cell)) grid[key] = cell = new();
            cell.Add(whole);
            foreach (var (c, g) in pieces) outp.Add((g, c));
        }
        return outp;
    }

    static G Ring(List<WorldPoint> pts)
    {
        if (pts.Count < 3) return Shapes.Empty;
        var cs = pts.Select(p => new Coordinate(p.X, p.Y)).Append(new Coordinate(pts[0].X, pts[0].Y)).ToArray();
        var g = Shapes.F.CreatePolygon(cs);
        return g.IsValid ? g : g.Buffer(0);
    }
}
