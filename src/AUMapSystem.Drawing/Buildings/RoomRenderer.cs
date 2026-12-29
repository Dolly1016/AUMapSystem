using System.Text.Json.Nodes;
using AUMapSystem.Geometry;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 部屋の建物の画像を描く（）。形は RoomBuilder の結果を使う。
/// 描く順: 床 → 領域の床 → 通路の敷居 → 外壁 → 内壁 → 窓 → 領域の境界の壁面 → 柱の壁面 → 上面 →
/// ドアの脇の壁の端 → 輪郭線 → 柱の頭 → レール
/// </summary>
public static class RoomRenderer
{
    /// <summary>既定の床のパターンが見える所（自分の床を持つ領域を除く）</summary>
    static G DefaultFloor(RoomBuildResult r)
    {
        const double seam = 1e-3;   // 境界で分かれた領域どうしの、ごく細いすき間をふさぐ
        return Shapes.BufferMitre(Shapes.BufferMitre(Shapes.Union(r.Regions.Where(x => x.Item?.Floor?.Pattern == null).Select(x => x.Shape)), seam), -seam);
    }

    /// <summary>建物の内壁（outer なら外壁）のパターン。外壁を決めていなければ、内壁と同じ</summary>
    /// <summary>部屋の建物の画像を描く</summary>
    public static Rgba8Image? Render(MapProject project, LoadedBuilding lb, RoomBuildResult r, PatternLibrary lib, DiagnosticLog diags) => Render(project, lb, r, lib, diags, out _);

    /// <summary>
    /// 部屋の建物の画像を描く。輪郭に wallTopOverlay があれば、壁の天井（上面とその縁の線）だけを写した画像も作る（top。同じ範囲・同じ大きさ）
    /// </summary>
    /// <param name="others">
    /// 重なるほかの部屋の建物（ワールド）。
    ///   Full   上面までの形（Bfull）。外壁とその縁は、ここと重なる所を描かない
    ///          （重なった建物の内壁・上面が見えるように。切った所の縁の線は、残った外壁の縁として、この建物でも引く）
    ///   Caps   上面。上面の縁の線は、この中を通る所を引かない（上面どうしが 1 つにつながる。上面の縁に沿う線は残す）
    ///   Faces  外壁。この建物の外壁は、それより手前（同じ x で上端の辺が下）にあるほかの外壁と重なる所を描かない（描く順によらず、手前の外壁が見える）
    /// </param>
    public static Rgba8Image? Render(MapProject project, LoadedBuilding lb, RoomBuildResult r, PatternLibrary lib, DiagnosticLog diags,
        out Rgba8Image? top, Neighbors? others = null)
    {
        // 外壁を描かない所: 自分の上面まで（Bfull）・ドアの開口（O）・埋め込みの辺（Hidden）・ほかの部屋の建物（others）
        var joins = others?.Joins;
        // ほかの建物が壁面の続きを描く所には、縁の線の形では切れ目を作らない。塗る所は、続きの下へ少しだけ入り込ませる
        var full = others?.Full;
        G? fullOutline = full, fullPaint = full;
        if (joins is { Covered.Count: > 0 })
        {
            fullOutline = full!.Difference(Shapes.Union(joins.Covered.Select(c => c.Area)));
            fullPaint = Shapes.Union([fullOutline, .. joins.Covered.Select(c => c.Area.Intersection(c.Inside))]);
        }
        G Cut(G g, G? by)
        {
            g = g.Difference(r.Bfull).Difference(r.O).Difference(r.HiddenFaces);
            return by == null ? g : g.Difference(by);
        }
        G ExteriorCut(G g) => Cut(g, fullPaint);
        // 外壁 f の描く所: ExteriorCut から、f より手前にあるほかの建物の外壁を除く
        var nearer = r.ExteriorFaces.ToDictionary(f => f, f => others == null ? Shapes.Empty : Neighbors.Nearer(f, others.Faces));
        var faceShown = r.ExteriorFaces.ToDictionary(f => f, f =>
        {
            var g = ExteriorCut(f.Quad);
            return g.IsEmpty || nearer[f].IsEmpty ? g : g.Difference(nearer[f]);
        });
        // 手前のほかの外壁（この建物の外壁の縁の線は、ここには引かない）
        var nearerAll = nearer.Values.Any(g => !g.IsEmpty) ? Shapes.Union(nearer.Values.Where(g => !g.IsEmpty)) : null;
        // 上面の縁の線を引く所: 埋め込みの辺の外側の縁（壁色の空間に続く）と、ほかの部屋の上面の中は引かない。
        // ほかの部屋の上面は少しだけ縮めて切る（その縁に重なる線は残す。奥に描く建物の縁の線を、手前の上面が半分覆うので）
        var capCut = others == null ? null : Shapes.BufferMitre(others.Caps, -1e-4);
        G CapEdge(G l)
        {
            l = l.Difference(r.Hidden);
            return capCut == null ? l : l.Difference(capCut);
        }
        top = null;
        var b = lb.Building;
        var file = lb.Placement.File;
        var style = project.Map.Style ?? new MapStyle();
        double H = r.H, ppu = r.Ppu, patPpu = r.PatternPpu;
        // 壁の色・縁の色: style.colors → マップのアセットテーマ → 既定
        float[] cap = Color(b.Walls?.Color ?? AssetThemes.CapColor(project));
        byte[] line = Color(AssetThemes.LineColor(project)).Select(v => (byte)(int)(v * 255f)).ToArray();
        int linePx = Math.Max(1, (int)Math.Round((style.LineWidth ?? 0.03) * ppu * Canvas.SS));

        // ---- パターン
        PatternSet? Pat(string? reference, string ptr, AssetPack? context = null)
        {
            if (reference == null) return null;
            try { return lib.Resolve(reference, context); }
            catch (DiagnosticException e) { diags.Add(e, file, ptr); return null; }
        }
        // 書かなかったパターンは、建物のテーマ → マップの style.patterns → マップのテーマ
        var wallRef = AssetThemes.InnerWallOf(project, b);
        var wallPat = Pat(wallRef, "/walls/pattern");
        var def = b.Interior?.Regions?.Default;
        var floorRef = def?.Floor?.Pattern ?? AssetThemes.FloorOf(project, b);
        var floorPat = Pat(floorRef, "/interior/regions/default/floor/pattern");
        if (wallPat == null || floorPat == null)
        {
            if (wallPat == null && wallRef == null) diags.Add(DiagnosticCode.PatternWallMissing, file, "/walls");
            if (floorPat == null && floorRef == null) diags.Add(DiagnosticCode.PatternFloorMissing, file, "/interior");
            return null;
        }
        PatternSet extPat;
        var extRef = b.Walls?.Exterior is { IsSet: true } ex ? ex.Value : AssetThemes.OuterWallOf(project, b);
        if (extRef != null) extPat = Pat(extRef, "/walls/exterior") ?? wallPat;
        else
        {
            // 外壁のパターンが無ければ、壁のパターンの default を暗くした物
            var src = wallPat.Image();
            var dark = new FloatImage(src.Width, src.Height, (float[])src.Data.Clone());
            for (int i = 0; i < dark.Data.Length; i++) if (i % 4 != 3) dark.Data[i] *= WallFace.DarkLight;
            extPat = PatternSet.Single(dark, stretch: wallPat.Stretch);
        }

        // ---- 壁の影（walls.shading）
        var shading = BuildShading(b, r, wallPat, file, diags);

        // ---- マスク
        var regionIndex = BuildRegionNames(b, r, lb.Placement.Id);
        var masks = new MaskImages(r.Regions.Select(x => x.Shape).ToList());
        LoadMasks(project, b, r, masks, regionIndex, file, diags);
        void ValueMissing(MaskImages.Layer ly, DiagnosticException e)
        {
            if (ly.ValueMissingReported) return;
            ly.ValueMissingReported = true;
            diags.Add(DiagnosticCode.MaskValueUnknown, file, $"/masks/{ly.MaskIndex}", new
            {
                mask = ly.MaskId, layer = ly.Name, pattern = e.Args.GetValueOrDefault("pattern"),
                dimension = e.Args.GetValueOrDefault("dimension"), value = e.Args.GetValueOrDefault("value"),
            });
        }
        List<WeightLayer> MaskAt(double[] X, double[] Y, PatternSet p, string target, Func<double[], (double[], double[])>? foot) =>
            masks.LayersAt(X, Y, p, target, foot, ValueMissing);

        // ---- キャンバス
        var bnd = r.Canvas.Bounds;
        var cv = new Canvas(bnd[0], bnd[1], bnd[2], bnd[3], ppu);
        // 壁面の縁。ほかの建物の壁面へ続く所には、縦の線を引かない
        void FaceOutline(G g, byte[] color, int px, G? except = null)
        {
            if (joins == null || joins.Seams.IsEmpty) cv.Outline(g, color, px, except);
            else cv.Lines(g.Boundary.Difference(joins.Seams), color, px, except);
        }
        var floorR = Shapes.Union(new[] { r.F }.Concat(r.Doors.Select(d => Shapes.Box(d.Floor[0], d.Floor[1], d.Floor[2], d.Floor[3]).Intersection(r.B))));
        var capR = r.Bfull.Difference(r.R).Difference(r.O);
        if (!r.GlassCap.IsEmpty) capR = GlassEdges.Rest(capR, r.GlassCap);
        G Beneath(G region) => r.GlassFloor.IsEmpty ? Shapes.Empty : Shapes.Sweep(region, 0, -2 * (H + r.T)).Intersection(r.GlassFloor);   // 半透明な壁の後ろに続く床
        var (lineColor, lineWidth) = ($"#{line[0]:X2}{line[1]:X2}{line[2]:X2}", style.LineWidth ?? 0.03);
        var assets = new ScriptAssets(project, wallRef);
        var scripts = new SurfaceScripts(cv, r.O, r.Levels.Lower, lineColor, lineWidth, assets, e => diags.Add(e, file, "/")) { Frames = b.Frames?.Places ?? [] };
        G Open(G region) => Shapes.Union([r.O, .. r.Regions.Where(x => !region.Contains(x.Shape.InteriorPoint)).Select(x => x.Shape)]);   // 床の縁のうち、壁の無い所
        G Rooms(G area, G floor) => Shapes.Union([area.Intersection(floor), .. r.Doors.Select(d => (G)Shapes.Box(d.Floor[0], d.Floor[1], d.Floor[2], d.Floor[3])).Where(d => d.Distance(area) < 1e-6).Select(d => d.Intersection(floor))]);

        // 床（パターンはワールド座標に固定して繰り返す）
        var fm = cv.Mask(r.GlassFloor.IsEmpty ? floorR : Shapes.Union([floorR, r.GlassFloor]));
        List<string> baseCoord;
        try { baseCoord = floorPat.Coord(def?.Floor?.Variant); }
        catch (DiagnosticException e) { diags.Add(e, file, "/interior/regions/default/floor/variant"); baseCoord = floorPat.Default; }
        cv.Paint(fm, scripts.Floor(fm, floorPat, def?.Floor?.Values, Rooms(DefaultFloor(r), floorR), Open(DefaultFloor(r))) ?? FacePainter.Surface(cv, fm, floorPat, baseCoord, patPpu, (X, Y) => MaskAt(X, Y, floorPat, "floor", null)));
        // 領域の床（領域ごとのパターンと差分の座標）。書いた順に塗る
        var items = b.Interior?.Regions?.Items ?? new();
        for (int k = 0; k < items.Count; k++)
        {
            var it = items[k];
            if (it.Floor is not { } fl || fl.Pattern == null && fl.Variant is not { Count: > 0 } && fl.Values is not { Count: > 0 }) continue;
            foreach (var (g, item) in r.Regions)
            {
                if (!ReferenceEquals(item, it)) continue;
                var am = cv.Mask(r.GlassFloor.IsEmpty ? g.Intersection(floorR) : Shapes.Union([g.Intersection(floorR), Beneath(g)])).And(fm);
                var pat = fl.Pattern != null ? Pat(fl.Pattern, $"/interior/regions/items/{k}/floor/pattern") : floorPat;
                if (pat == null) continue;
                List<string> coord;
                try { coord = pat.Coord(fl.Variant); }
                catch (DiagnosticException e) { diags.Add(e, file, $"/interior/regions/items/{k}/floor/variant"); continue; }
                cv.Paint(am, scripts.Floor(am, pat, fl.Values, g, Open(g)) ?? FacePainter.Surface(cv, am, pat, coord, patPpu, (X, Y) => MaskAt(X, Y, pat, "floor", null)));
            }
        }

        // 領域の境界の壁の通路の敷居（足元の中心線に沿って、通路の長さだけ繰り返して敷く）
        foreach (var (gap, _, patRef) in r.Passages)
        {
            var pref = patRef ?? style.Patterns?.Passage;
            if (pref == null) continue;
            var ps = Pat(pref, "/interior/partitions");
            if (ps == null) continue;
            var c0 = gap.Coordinates[0]; var c1 = gap.Coordinates[^1];
            var strip = Repeat(ps.Image(), c0.Distance(c1), patPpu);
            double th = strip.Height / patPpu;
            if (Math.Abs(c1.Y - c0.Y) < 1e-6)
                cv.Blit(strip, new[] { Math.Min(c0.X, c1.X), c0.Y - th / 2, Math.Max(c0.X, c1.X), c0.Y + th / 2 });
            else
                cv.Blit(Rot90(strip), new[] { c0.X - th / 2, Math.Min(c0.Y, c1.Y), c0.X + th / 2, Math.Max(c0.Y, c1.Y) });
        }

        // 領域ごとの壁: 壁面の前（内壁）か内側（外壁）にある領域の設定（regions.items[].walls）。無ければ建物の壁
        var regionPats = new Dictionary<string, PatternSet?>();
        PatternSet? RegionPat(string reference, string ptr) =>
            regionPats.TryGetValue(reference, out var ps) ? ps : regionPats[reference] = Pat(reference, ptr);
        int ItemIndex(RegionItem it) => b.Interior!.Regions!.Items!.IndexOf(it);
        // 内壁のパターン: 壁面の足元の少し手前（下）の領域
        PatternSet InnerPat(Coordinate a, Coordinate c, PatternSet fallback)
        {
            if (r.RegionNear((a.X + c.X) / 2, (a.Y + c.Y) / 2 - 0.1) is { Walls.Pattern: { } pr } it)
                return RegionPat(pr, $"/interior/regions/items/{ItemIndex(it)}/walls/pattern") ?? fallback;
            return fallback;
        }
        // 外周の壁の壁面のパターン: 描く側（内壁・外壁）の、領域の設定か建物の値
        PatternSet FacePat(WallFace w) => w.Outer
            ? w.Region is { Walls.Exterior: { } er } eit ? RegionPat(er, $"/interior/regions/items/{ItemIndex(eit)}/walls/exterior") ?? extPat : extPat
            : w.Region is { Walls.Pattern: { } ir } iit ? RegionPat(ir, $"/interior/regions/items/{ItemIndex(iit)}/walls/pattern") ?? wallPat : wallPat;
        // 壁の影の層はパターンごとに引く（領域のパターンが影の次元を持たなければ、影は付けない）
        var shadings = new Dictionary<PatternSet, WallShading> { [wallPat] = shading };
        WallShading ShadingOf(PatternSet p) =>
            shadings.TryGetValue(p, out var s) ? s : shadings[p] = BuildShading(b, r, p, file, new DiagnosticLog());

        // パターンを壁の長さに沿って並べるときの、壁面ごとの始まりの位置
        Dictionary<(Coordinate A, Coordinate B), double>? Along(IEnumerable<Shapes.Face> fs) => FacePainter.AlongStarts(fs);
        double? U0(Dictionary<(Coordinate A, Coordinate B), double>? along, Coordinate a, Coordinate c) => along?[(a, c)];
        // 縁の線の太さの半分（ワールドの長さ）。壁のパターンの縦の始端・終端の調整に使う
        double lineHalf = linePx / (2.0 * ppu * Canvas.SS);
        List<Shapes.Face> Solid(List<Shapes.Face> faces) => r.GlassFaces.Count == 0 ? faces : faces.Where(f => !r.GlassFaces.Contains(f)).ToList();
        var (solidOuter, solidInner) = (Solid(r.ExteriorFaces), Solid(r.InnerFaces));
        var wallFaces = r.GlassFaces.Count == 0 ? r.WallFaces : r.WallFaces.Where(w => !r.GlassFaces.Contains(w.Shape)).ToList();
        var extAlong = Along(solidOuter);
        var innerAlong = Along(solidInner);

        // 壁なしの辺の、床の縁と手前の側面。スクリプトで描く物は、奥から順に重ねる
        foreach (var rim in r.Rims.Where(x => x.Drawing != null).OrderByDescending(x => x.Drawing!.Line.Min(c => c.Y)))
        {
            try { rim.Drawing!.Draw(cv, rim, r.F, Shapes.Union(r.Rims.Where(x => x != rim).Select(x => x.Top)), rim.Color ?? b.Walls?.Color ?? AssetThemes.CapColor(project), lineColor, lineWidth, assets); }
            catch (DiagnosticException e) { diags.Add(e, file, rim.Drawing!.Pointer); }
            if (!rim.Top.IsEmpty) cv.Lines(r.F.Boundary.Intersection(rim.Top), line, linePx);
        }
        foreach (var rim in r.Rims.Where(x => x.Drawing == null))
        {
            var color = Color(rim.Color ?? b.Walls?.Color ?? AssetThemes.CapColor(project));
            float[] Dark(float k) => [color[0] * k, color[1] * k, color[2] * k, 1];
            var free = Shapes.Union([r.F, .. r.Rims.Select(x => x.Top)]);
            foreach (var g in SmoothGroups(rim.Faces).Select(g => Shapes.SolidDifference(g, free)).Where(g => !g.IsEmpty))
            {
                cv.PaintColor(cv.Mask(g), Dark(0.6f));
                cv.PaintColor(cv.Mask(Shapes.SolidIntersection(g, rim.Lit)), Dark(0.76f));
                cv.Outline(g, line, linePx);
            }
            if (rim.Top.IsEmpty) continue;
            cv.PaintColor(cv.Mask(rim.Top), color);
            cv.Outline(rim.Top, line, linePx);
        }

        // 外壁
        // 続いた壁面の割り付けは、同じ側として描く壁面の中で決める
        var alike = r.ChangedFaces.Count == 0 ? null : wallFaces.GroupBy(w => (w.South, w.Outer)).ToDictionary(k => k.Key, k => k.Select(w => w.Shape).ToList());
        List<Shapes.Face> Alike(WallFace w) => alike?[(w.South, w.Outer)] ?? (w.South ? solidOuter : solidInner);
        static string Side(WallFace w) => w.Outer ? "outer" : "inner";
        static string Target(WallFace w) => w.Outer ? "exterior" : "wall";
        foreach (var w in wallFaces.Where(w => w.South))
        {
            var f = w.Shape;
            var g = faceShown[f];   // 埋め込みの辺・ほかの部屋の建物と重なる所・手前のほかの外壁の所には外壁を描かない
            if (g.IsEmpty) continue;
            var mm = cv.Mask(g);
            var (a, c) = (f.A, f.B);
            double T = r.EdgeThickness(a, c);
            var ep = FacePat(w);
            Func<double[], (double[], double[])> foot = X => (X, FacePainter.EdgeY(a, c, X).Select(y => y + T + 0.02).ToArray());
            cv.Paint(mm, scripts.Wall(mm, ep, f, Alike(w), r.EdgeHeight, Side(w)) ?? FacePainter.Face(cv, mm, ep, a, c, r.EdgeHeight(a, c), true, (X, Y, t) => MaskAt(X, Y, ep, Target(w), foot), U0(extAlong, a, c), lineHalf));
        }

        // 上面（外壁の上面と、部屋の中の壁・柱の上面を 1 つにまとめる。つなぎ目に境界線を作らないため）
        var capAll = Shapes.Union(new[] { capR }.Concat(r.ThinWalls.Where(w => w.Glass == null).Select(w => w.Cap)).Concat(r.Pillars.Select(p => p.Cap)));

        // 内壁（壁の影の層と、マスク）。部屋の中の壁の上面が乗る所は除く
        // ほかの建物の壁面と続く所は、その壁面の割り付けの続きで描く
        var roomScripts = new Dictionary<RoomBuildResult, SurfaceScripts>();
        var roomAlong = new Dictionary<RoomBuildResult, Dictionary<(Coordinate A, Coordinate B), double>>();
        foreach (var w in wallFaces.Where(w => !w.South))
        {
            var f = w.Shape;
            var g = f.Quad.Difference(r.O).Difference(capAll);
            if (g.IsEmpty) continue;
            var mm = cv.Mask(g);
            var (a, c) = (f.A, f.B);
            Func<double[], (double[], double[])> foot = X => (X, FacePainter.EdgeY(a, c, X).Select(y => y - 0.02).ToArray());
            var ip = FacePat(w);
            var sh = w.Outer ? null : ShadingOf(ip);
            List<WeightLayer> Layers(double[] X, double[] Y, double[] t) => (sh?.Masks(a, c, X, t) ?? []).Concat(MaskAt(X, Y, ip, Target(w), foot)).ToList();
            var u0 = U0(innerAlong, a, c);
            if (joins?.Follow.TryGetValue(f, out var next) == true)
            {
                if (!roomAlong.TryGetValue(next.Room, out var starts)) roomAlong[next.Room] = starts = FacePainter.AlongStarts(next.Room.ExteriorFaces);
                var (na, nb) = (next.Other.Shape.A, next.Other.Shape.B);
                u0 = starts[(na, nb)] + (a.X - na.X) * na.Distance(nb) / Math.Abs(nb.X - na.X);
            }
            cv.Paint(mm, scripts.Wall(mm, ip, f, Alike(w), r.EdgeHeight, Side(w)) ?? FacePainter.Face(cv, mm, ip, a, c, w.Height, false, Layers, u0, lineHalf));
            if (ip.Script == null) continue;
            foreach (var part in joins?.Parts.Where(p => ReferenceEquals(p.Mine, w)) ?? [])
            {
                var pm = cv.Mask(part.Area.Intersection(g));
                if (pm.Count == 0) continue;
                if (!roomScripts.TryGetValue(part.Room, out var made))
                    roomScripts[part.Room] = made = new SurfaceScripts(cv, part.Room.O, part.Room.Levels.Lower, lineColor, lineWidth, assets, e => diags.Add(e, file, "/"));
                var faces = part.Room.WallFaces.Where(o => o.South && o.Outer == w.Outer).Select(o => o.Shape).ToList();
                cv.Paint(pm, made.Wall(pm, ip, part.Other.Shape, faces, part.Room.EdgeHeight, Side(w))!);
            }
        }

        // 曲線の天井の、いまの壁の上に載せる面
        foreach (var c in r.Ceilings.Where(c => !c.Ceiling.Whole))
        {
            var g = c.Area.Difference(capAll).Difference(r.O);
            var ledge = c.Ledge(c.Ceiling.Ledge ?? 0);
            if (c.Ceiling.Window != null)
            {
                var pane = WindowPainter.Pane(project, c, c.Area.Difference(ledge), cv.S, assets, lineColor, 2 * lineHalf, file, diags);
                if (pane != null) { var m = cv.Mask(g.Difference(ledge)); cv.Paint(m, SurfaceScripts.Place(cv, m, pane, c.Area.EnvelopeInternal)); }
            }
            else if (Pat(c.Ceiling.Pattern, $"/ceilings/{c.Index}/pattern") is { } up)
            {
                var along = Along(c.Faces);
                foreach (var f in c.Faces)
                {
                    var m = cv.Mask(f.Quad.Intersection(g));
                    cv.Paint(m, scripts.Wall(m, up, f, c.Faces, (_, _) => c.Height, "inner") ?? FacePainter.Face(cv, m, up, f.A, f.B, c.Height, false, null, U0(along, f.A, f.B), lineHalf));
                }
            }
            if (!ledge.IsEmpty) cv.PaintColor(cv.Mask(ledge.Intersection(g)), cap);
        }

        // 半透明な壁
        foreach (var glass in r.Glass) WindowPainter.Glass(cv, project, glass, faceShown, Shapes.Union([capAll, r.O]), assets, line, linePx, 2 * lineHalf, file, diags);

        // 窓
        if (r.Windows.Count > 0)
            WindowPainter.Paint(cv, project, r, Shapes.Union(faceShown.Values.Where(g => !g.IsEmpty)), Shapes.Union([capAll, r.O]), assets, lineColor, 2 * lineHalf, file, diags);

        // 柱の壁面（床の上に立つので床で切らない。上面の下は除く）
        foreach (var pl in r.Pillars)
        {
            var pat = pl.Pattern != null ? Pat(pl.Pattern, "/interior/pillars", pl.Pack) ?? wallPat : wallPat;
            var along = Along(pl.Faces);
            foreach (var f in pl.Faces)
            {
                var g = f.Quad.Difference(capAll);
                if (g.IsEmpty) continue;
                var mm = cv.Mask(g);
                var (a, c) = (f.A, f.B);
                Func<double[], (double[], double[])> foot = X => (X, FacePainter.EdgeY(a, c, X).Select(y => y - 0.02).ToArray());
                cv.Paint(mm, scripts.Wall(mm, pat, f, pl.Faces, (_, _) => pl.Height, "pillar") ?? FacePainter.Face(cv, mm, pat, a, c, pl.Height, false, (X, Y, t) => MaskAt(X, Y, pat, "pillar", foot), U0(along, a, c), lineHalf));
            }
        }

        // 上面（境界の壁の壁面は上面に掛からないので、先に塗ってよい）
        cv.PaintColor(cv.Mask(capAll), cap);
        foreach (var ly in masks.Layers.Where(l => !l.Used))
            diags.Add(DiagnosticCode.MaskLayerUnused, file, $"/masks/{ly.MaskIndex}", new { mask = ly.MaskId, layer = ly.Name, dimension = ly.DimName });

        // 垂直な壁のドア: 開口の上に見える壁の端の面（ドアの種類の wallPattern、無ければ部屋の壁のパターン）
        foreach (var d in r.Doors)
        {
            if (d.Jamb is not { } j) continue;
            var pat = d.WallPattern != null ? Pat(d.WallPattern, "/doors", d.Pack) ?? wallPat : wallPat;
            var mm = cv.Mask(Shapes.Box(j[0], j[1], j[2], j[3]));
            cv.Paint(mm, scripts.Single(mm, pat, new Coordinate(j[0], j[1]), new Coordinate(j[2], j[1]), d.Height) ?? FacePainter.Face(cv, mm, pat, new Coordinate(j[0], j[1]), new Coordinate(j[2], j[1]), d.Height, false, null));
        }

        // 床の縁・内壁の縁（柱が覆う所には引かない）と柱の壁面の縁。この後に描く境界の壁の壁面が、その奥の線を覆う。
        // 線は不透明な色で引くので、線どうしの順は結果を変えない
        IEnumerable<G> Groups(bool south) => alike == null ? SmoothGroups(south ? solidOuter : solidInner) : alike.Where(k => k.Key.South == south).SelectMany(k => SmoothGroups(k.Value));
        var pillarCover = r.Pillars.Count > 0 ? Shapes.Union(r.Pillars.Select(p => p.V)) : Shapes.Empty;
        var floorEdge = floorR.Difference(capAll).Difference(pillarCover);
        if (r.GlassFloor.IsEmpty) cv.Outline(floorEdge, line, linePx);
        else cv.Lines(floorEdge.Boundary.Difference(r.GlassFloor.Buffer(1e-3)), line, linePx);   // 半透明な壁の後ろへ続く所には、床の端が無い
        foreach (var g in Groups(false)) FaceOutline(g.Difference(r.O).Difference(capAll).Difference(pillarCover), line, linePx);
        foreach (var c in r.Ceilings.Where(c => !c.Ceiling.Whole))
        {
            var g = c.Area.Difference(capAll).Difference(pillarCover);
            var color = c.Ceiling.Window != null ? WindowPainter.LineColor(project, c.Ceiling.Window) ?? line : line;
            var ledge = c.Ledge(c.Ceiling.Ledge ?? 0);
            cv.Outline(g.Difference(ledge), color, linePx);
            if (!ledge.IsEmpty) cv.Outline(ledge.Intersection(g), line, linePx);
        }
        foreach (var pl in r.Pillars)
            foreach (var g in SmoothGroups(pl.Faces)) cv.Outline(g.Difference(capAll), line, linePx);

        // 通路の枠（床と壁の間の線の上に描く）
        if (b.Frames is { } frames)
            FramePainter.Paint(cv, project, frames, MapLayout.WallOf(project, b).Height, Shapes.Union([floorR, .. r.InnerFaces.Select(f => f.Quad)]).Difference(capAll), assets, lineColor, 2 * lineHalf, file, diags);

        // 領域の境界の壁面（見える所は RoomBuilder.Occlude で決めてある。床と内壁の上だけ、上面の下は除く）と、その縁
        var behind = WindowPainter.Behind(cv, r, capAll);   // 境界の壁の窓は、壁の後ろの床や壁が見える
        foreach (var w in r.ThinWalls.Where(w => w.Glass == null))
        {
            // 境界の壁のパターンが書いてあればそれ、無ければ壁面の前の領域の内壁、それも無ければ建物の壁
            var wp = w.Wall?.Pattern != null ? Pat(w.Wall.Pattern, "/interior/partitions") : null;
            var along = Along(w.Faces);
            foreach (var f in w.Faces)
            {
                var g = Shapes.SolidDifference(Shapes.SolidIntersection(f.Quad, r.R), capAll);
                if (g.IsEmpty) continue;
                var mm = cv.Mask(g);
                var (a, c) = (f.A, f.B);
                var pat = wp ?? InnerPat(a, c, wallPat);
                Func<double[], (double[], double[])> foot = X => (X, FacePainter.EdgeY(a, c, X).Select(y => y - 0.02).ToArray());
                cv.Paint(mm, scripts.Wall(mm, pat, f, w.Faces, (_, _) => H, "inner") ?? FacePainter.Face(cv, mm, pat, a, c, H, false, (X, Y, t) => MaskAt(X, Y, pat, "partition", foot), U0(along, a, c), lineHalf));
            }
        }
        WindowPainter.PaintPartitions(cv, project, behind, assets, lineColor, 2 * lineHalf, file, diags);
        foreach (var g in SmoothGroups(r.ThinWalls.Where(w => w.Glass == null).SelectMany(w => w.Faces).ToList()))
            cv.Outline(Shapes.SolidDifference(Shapes.SolidIntersection(g, r.R), capAll), line, linePx);

        foreach (var glass in r.InnerGlass) WindowPainter.Glass(cv, project, glass, null, Shapes.Union([capAll, r.O]), assets, line, linePx, 2 * lineHalf, file, diags);

        LowFloors.Paint(cv, r, wallPat, scripts, capAll, cap, line, linePx);

        // 残りの輪郭線（床・内壁・柱・境界の壁面の縁は、上で引いた）
        // 上面の縁。埋め込みの辺の外側の縁は引かない（壁色の空間に続く）
        if (r.Hidden.IsEmpty && capCut == null) cv.Outline(capAll, line, linePx);
        else foreach (var p in Shapes.Polys(capAll))
            {
                cv.Lines(CapEdge(Shapes.F.CreateLineString(p.Shell.Coordinates)), line, linePx, nearerAll);
                foreach (var h in p.Holes) cv.Lines(CapEdge(Shapes.F.CreateLineString(h.Coordinates)), line, linePx, nearerAll);
            }
        // 外壁の縁（手前のほかの外壁に隠れる所は、描いた外壁だけで輪郭を作る）
        var shownAll = others == null || others.Faces.Count == 0 ? null : Shapes.Union(faceShown.Values.Where(g => !g.IsEmpty));
        foreach (var g in Groups(true).Select(g => Cut(g, fullOutline))) FaceOutline(shownAll == null ? g : g.Intersection(joins is { Covered.Count: > 0 } ? Shapes.Union([shownAll, .. joins.Covered.Select(x => x.Area)]) : shownAll), line, linePx, nearerAll);
        foreach (var d in r.Doors)
            if (d.Jamb is { } j) cv.Outline(Shapes.Box(j[0], j[1], j[2], j[3]), line, linePx);

        // ドアの脇の線（outline.doorSideLines）: 外壁を描かない所（埋め込み）に掛かるドアでも、開口の両脇の、互いに向かい合う 2 本の線を引く
        if (b.Outline.AsVertices() is { DoorSideLines: true } && !r.Hidden.IsEmpty)
            foreach (var d in r.Doors)
            {
                double cx = d.Center.X, cy = d.Center.Y, T = d.Thickness, o0 = d.Opening[0], o1 = d.Opening[1];
                (double X0, double Y0, double X1, double Y1)[] sides = d.Side switch
                {
                    "south" => new[] { (o0, d.Floor[1], o0, cy), (o1, d.Floor[1], o1, cy) },      // 開口の足元（外壁の下端）から辺まで
                    "north" => new[] { (o0, cy, o0, cy + d.Height + T), (o1, cy, o1, cy + d.Height + T) },
                    "east" => new[] { (cx, o0, cx + T, o0), (cx, o1, cx + T, o1) },
                    _ => new[] { (cx - T, o0, cx, o0), (cx - T, o1, cx, o1) },
                };
                var box = d.Side is "south" or "north" ? Shapes.Box(o0, Math.Min(sides[0].Y0, sides[0].Y1), o1, Math.Max(sides[0].Y0, sides[0].Y1))
                                                        : Shapes.Box(Math.Min(sides[0].X0, sides[0].X1), o0, Math.Max(sides[0].X0, sides[0].X1), o1);
                if (!box.Intersects(r.Hidden)) continue;   // 外壁を描く辺のドアは、もとから縁取られている
                foreach (var (x0, y0, x1, y1) in sides)
                    cv.Lines(Shapes.F.CreateLineString(new[] { new Coordinate(x0, y0), new Coordinate(x1, y1) }), line, linePx);
            }

        // 柱の頭: 頭の形を上面の色で上書きで塗り、部屋の側（R の中）だけ縁取る
        foreach (var pl in r.Pillars)
        {
            if (pl.Top == null) continue;
            cv.PaintColor(cv.Mask(pl.Top), cap);
            foreach (var p in Shapes.Polys(pl.Top))
                cv.Lines(Shapes.F.CreateLineString(p.Shell.Coordinates).Intersection(r.R), line, linePx);
        }

        // レール（輪郭線の上に重ねる）
        foreach (var d in r.Doors)
        {
            if (d.Rail is not { } rail) continue;
            if (d.Threshold != null)   // 通行口の敷居
            {
                if (Pat(d.Threshold, "/doors") is not { } threshold) continue;
                var strip = Repeat(threshold.Image(), d.Width, patPpu);
                cv.Blit(rail.Vertical ? Rot90(strip) : strip, rail.Rect);
                cv.Outline(Shapes.Box(rail.Rect[0], rail.Rect[1], rail.Rect[2], rail.Rect[3]), line, linePx);
                continue;
            }
            if (d.RailImage == null || d.Pack == null) continue;
            FloatImage img;
            try { img = lib.PackImage(d.Pack, d.RailImage); }
            catch (DiagnosticException e) { diags.Add(e, file, "/doors"); continue; }
            cv.Blit(rail.Vertical ? Rot90(img) : img, rail.Rect);
        }
        if (b.Outline.AsVertices() is { WallTopOverlay: not null })
        {
            // 壁の天井: 上面（外周の壁・部屋の中の壁・柱の上面）と、その縁の線（線の太さの分だけ太らせた所）
            var topCv = new Canvas(bnd[0], bnd[1], bnd[2], bnd[3], ppu);
            var keep = cv.Mask(capAll.Buffer(linePx / cv.S));
            foreach (var i in keep.Index) Array.Copy(cv.Rgba, i * 4, topCv.Rgba, i * 4, 4);
            top = topCv.Image();
            if (!r.Hidden.IsEmpty) FlattenEmbeddedEdge(topCv, top, r.Hidden, cap);
        }
        // 焼き込むオブジェクト（背面の装飾で、部屋の画像に収まる物）: 部屋の絵の上に、奥（y の大きい物）から描く
        var local = ObjectsBuilder.LocalCanvas(r, lb);
        foreach (var info in (b.Objects ?? new()).Select(o => ObjectInfo.Of(project, o, canvas: local)).OfType<ObjectInfo>().Where(x => x.Bake).OrderByDescending(x => x.Placed.At.Y))
        {
            FloatImage img;
            try { img = lib.PackImage(info.Pack, info.Image); }
            catch (DiagnosticException e) { diags.Add(e, file, "/objects"); continue; }
            if (info.FlipX) img = ImageTurns.FlipX(img);
            var rc = info.Rect(img.Width, img.Height);
            cv.Blit(img, new[] { rc[0] + lb.Origin.X, rc[1] + lb.Origin.Y, rc[2] + lb.Origin.X, rc[3] + lb.Origin.Y });
        }
        var image = cv.Image();
        if (!r.Hidden.IsEmpty) FlattenEmbeddedEdge(cv, image, r.Hidden, cap);
        if (b.Artwork != null) ApplyArtwork(project, b, r, image, bnd[0], bnd[3], ppu, diags, file);
        return image;
    }

    /// <summary>縁の線の太さの半分（ワールドの長さ。Render と同じく、縮める前の画素の数に丸めた太さから）</summary>
    public static double HalfLine(MapProject project, double ppu)
    {
        int linePx = Math.Max(1, (int)Math.Round(((project.Map.Style ?? new MapStyle()).LineWidth ?? 0.03) * ppu * Canvas.SS));
        return linePx / 2.0 / (ppu * Canvas.SS);
    }

    /// <summary>
    /// 手前の建物を塗り直す: 建物 a の画像の、手前の建物 q に譲る所（Neighbors.Yield）の画素に、q の画像の画素を重ねて塗る。
    /// a はゲームで q より手前の順（z が小さい）に置くので、a の画像が q の外壁の上に重なる。そこに q の見た目を描き込んでおく。
    /// 画像は同じ ppu で、左上の位置はどちらも画素の格子に乗る。塗った画素があれば true
    /// </summary>
    public static bool Repaint(Rgba8Image a, JsonObject aOut, RoomBuildResult aRes, Rgba8Image q, JsonObject qOut, RoomBuildResult qRes, double half)
    {
        var faces = Neighbors.Of(new[] { qRes })?.Faces;
        if (faces == null) return false;
        var region = Shapes.Union(aRes.ExteriorFaces.Select(f => Neighbors.Yield(f, faces, half, qRes.Bfull)).Where(g => !g.IsEmpty).DefaultIfEmpty(Shapes.Empty));
        if (region.IsEmpty) return false;
        double ppu = aRes.Ppu;
        double ax = aOut["min"]![0]!.GetValue<double>(), ay1 = aOut["min"]![1]!.GetValue<double>() + aOut["size"]![1]!.GetValue<double>();
        double qx = qOut["min"]![0]!.GetValue<double>(), qy1 = qOut["min"]![1]!.GetValue<double>() + qOut["size"]![1]!.GetValue<double>();
        int dx = (int)Math.Round((ax - qx) * ppu), dy = (int)Math.Round((qy1 - ay1) * ppu);   // a の画素 (x, y) → q の画素 (x + dx, y + dy)
        bool any = false;
        foreach (var i in Canvas.Cover(region, ax, ay1, a.Width, a.Height, ppu))
        {
            int x = i % a.Width + dx, y = i / a.Width + dy;
            if (x < 0 || y < 0 || x >= q.Width || y >= q.Height) continue;
            int s = (y * q.Width + x) * 4, d = i * 4;
            int sa = q.Data[s + 3];
            if (sa == 0) continue;
            // q を a の上に重ねる（ふつうの重ね方。8 ビット）
            int da = a.Data[d + 3], oa = sa * 255 + da * (255 - sa);   // 出来上がりの A × 255
            for (int c = 0; c < 3; c++)
                a.Data[d + c] = (byte)Math.Round((q.Data[s + c] * sa * 255.0 + a.Data[d + c] * da * (255 - sa)) / oa);
            a.Data[d + 3] = (byte)Math.Round(oa / 255.0);
            any = true;
        }
        return any;
    }

    /// <summary>
    /// カスタムレイヤー: 建物の artwork の PSD を、生成した画像に重ねる。
    ///   MapMask      塗った所（アルファ × 不透明度）だけ、生成した画像を透明にする
    ///   ほかのレイヤー（GeneratedImage を除く。見える物）  下から順に、ふつうの重ね方で重ねる（MapMask は効かない）
    /// 画像の画素ごとに、そのワールドの位置にある PSD の画素を取る（ppu が同じなら 1 対 1）。画像の範囲の外に描いた物は出ない
    /// </summary>
    public static void ApplyArtwork(MapProject project, Building b, RoomBuildResult r, Rgba8Image image, double minX, double maxY, double ppu, DiagnosticLog diags, string file)
    {
        var art = b.Artwork!;
        if (!project.Files.Exists(art.Image)) return;   // 参照の検査で知らせている
        var vo = b.Outline.NeedVertices();
        if (art.BottomLeft(b) is not { } bl || vo.Vertices.Count == 0) return;   // 参照の検査で知らせている
        // 建物の座標系の原点（ワールド）: 頂点のワールドの位置 − 建物の座標系の位置
        double originX = r.Vertices[0].X - vo.Vertices[0].At.X, originY = r.Vertices[0].Y - vo.Vertices[0].At.Y;
        int aw, ah; List<ImageLayer> layers;
        try { (aw, ah, layers) = LayeredImage.Read(project.Files, art.Image); }
        catch (Exception e) when (Faults.IsLibrary(e)) { diags.Add(DiagnosticCode.ArtworkReadFailed, file, "/artwork/image", new { image = art.Image, error = e.Message }); return; }
        double appu = art.Ppu ?? ppu;
        double ax = originX + bl.X, ay = originY + bl.Y, ay1 = ay + ah / appu;
        int W = image.Width, H = image.Height;
        // 画像の画素 → PSD の画素（無ければ -1）
        var map = new int[W * H];
        for (int j = 0; j < H; j++)
            for (int i = 0; i < W; i++)
            {
                double x = minX + (i + 0.5) / ppu, y = maxY - (j + 0.5) / ppu;
                int ai = (int)Math.Floor((x - ax) * appu), aj = (int)Math.Floor((ay1 - y) * appu);
                map[j * W + i] = ai >= 0 && aj >= 0 && ai < aw && aj < ah ? aj * aw + ai : -1;
            }
        static bool Is(ImageLayer l, string name) => Names.Same(l.Name, name);
        var mask = layers.FirstOrDefault(l => Is(l, Artwork.MaskLayer));
        if (mask == null) diags.Add(DiagnosticCode.ArtworkNoMask, file, "/artwork/image", new { image = art.Image });
        else if (mask.Visible)
            for (int k = 0; k < W * H; k++)
            {
                int s = map[k];
                if (s < 0) continue;
                float a = mask.Rgba.Data[s * 4 + 3] * (float)mask.Opacity;
                if (a <= 0) continue;
                image.Data[k * 4 + 3] = (byte)Math.Round(image.Data[k * 4 + 3] * (1 - Math.Clamp(a, 0, 1)));
            }
        foreach (var l in layers)
        {
            if (!l.Visible || Is(l, Artwork.GeneratedLayer) || Is(l, Artwork.MaskLayer)) continue;
            var d = l.Rgba.Data;
            for (int k = 0; k < W * H; k++)
            {
                int s = map[k];
                if (s < 0) continue;
                float a = d[s * 4 + 3] * (float)l.Opacity;
                if (a <= 0) continue;
                float da = image.Data[k * 4 + 3] / 255f, oa = a + da * (1 - a);
                for (int c = 0; c < 3; c++)
                {
                    float v = (d[s * 4 + c] * a + image.Data[k * 4 + c] / 255f * da * (1 - a)) / oa;
                    image.Data[k * 4 + c] = (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
                }
                image.Data[k * 4 + 3] = (byte)Math.Round(Math.Clamp(oa, 0, 1) * 255);
            }
        }
    }

    /// <summary>
    /// 埋め込みの辺の上面の外の縁: 縮めるとき（LANCZOS）に縁の色が行き過ぎて、壁色の空間の上に明るい線が 1 画素出る。
    /// 縁の画素（Hidden の中で、元の画素が上面の色か透明だけの所）は、色を上面の色にそろえる（透明度はそのまま）。
    /// 埋め込みの辺の外に上面の色の背景メッシュを置けば、重ねても境目が見えない
    /// </summary>
    static void FlattenEmbeddedEdge(Canvas cv, Rgba8Image image, G hidden, float[] cap)
    {
        var zone = cv.Mask(hidden.Buffer(2.0 / (cv.S / Canvas.SS)));
        var inZone = new bool[cv.W * cv.H];
        foreach (var i in zone.Index) inZone[i] = true;
        bool Plain(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= cv.W || cy >= cv.H) return true;
            int k = (cy * cv.W + cx) * 4;
            if (cv.Rgba[k + 3] < 1e-3) return true;
            return Math.Abs(cv.Rgba[k] - cap[0]) < 2e-3 && Math.Abs(cv.Rgba[k + 1] - cap[1]) < 2e-3 && Math.Abs(cv.Rgba[k + 2] - cap[2]) < 2e-3;
        }
        byte[] c = cap.Take(3).Select(v => (byte)Math.Round(v * 255)).ToArray();
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                int cx = x * Canvas.SS, cy = y * Canvas.SS;
                if (cx >= cv.W || cy >= cv.H || !inZone[cy * cv.W + cx]) continue;
                bool plain = true;
                for (int dy = -2; dy <= 3 && plain; dy++)
                    for (int dx = -2; dx <= 3 && plain; dx++) plain = Plain(cx + dx, cy + dy);
                if (!plain) continue;
                int o = (y * image.Width + x) * 4;
                image.Data[o] = c[0]; image.Data[o + 1] = c[1]; image.Data[o + 2] = c[2];
            }
    }

    /// <summary>"#RRGGBB" → 0〜1 の RGBA</summary>
    /// <summary>画像を、横に length（ワールド）まで繰り返す</summary>
    static FloatImage Repeat(FloatImage img, double length, double ppu)
    {
        int n = Math.Max(1, (int)Math.Round(length * ppu));
        var strip = new FloatImage(n, img.Height);
        for (int y = 0; y < img.Height; y++)
            for (int x = 0; x < n; x++)
                Array.Copy(img.Data, (y * img.Width + x % img.Width) * 4, strip.Data, (y * n + x) * 4, 4);
        return strip;
    }

    static float[] Color(string hex)
    {
        var s = hex.TrimStart('#');
        return new[] { 0, 2, 4 }.Select(i => (float)(Convert.ToInt32(s.Substring(i, 2), 16) / 255.0)).Append(1f).ToArray();
    }

    /// <summary>反時計回りに 90 度回す（np.rot90(a, 1)）</summary>
    static FloatImage Rot90(FloatImage a)
    {
        var o = new FloatImage(a.Height, a.Width);
        for (int i = 0; i < a.Width; i++)
            for (int j = 0; j < a.Height; j++)
                Array.Copy(a.Data, (j * a.Width + (a.Width - 1 - i)) * 4, o.Data, (i * a.Height + j) * 4, 4);
        return o;
    }

    /// <summary>押し出した壁面を、続いていて向きの変化が小さい（30 度未満）並びごとにまとめる（今の smooth_groups）</summary>
    internal static List<G> SmoothGroups(List<Shapes.Face> faces)
    {
        const double maxTurn = 30.0;
        double Turn(Coordinate pa, Coordinate pb, Coordinate a, Coordinate b)
        {
            double t0 = Math.Atan2(pb.Y - pa.Y, pb.X - pa.X), t1 = Math.Atan2(b.Y - a.Y, b.X - a.X);
            double d = t1 - t0 + Math.PI;
            d = d - 2 * Math.PI * Math.Floor(d / (2 * Math.PI)) - Math.PI;
            return Math.Abs(d) * 180 / Math.PI;
        }
        var groups = new List<List<Shapes.Face>>();
        foreach (var f in faces)
        {
            if (groups.Count > 0)
            {
                var p = groups[^1][^1];
                if (p.A.Equals2D(f.A) && p.B.Equals2D(f.B) || p.B.Distance(f.A) < 1e-9 && Turn(p.A, p.B, f.A, f.B) < maxTurn) { groups[^1].Add(f); continue; }
            }
            groups.Add(new() { f });
        }
        // 輪の始まりが並びの途中にあるとき（輪は 1 つとは限らない）
        for (int i = 0; i < groups.Count; i++)
        {
            var l = groups[i][^1];
            int next = groups.FindIndex(g => l.B.Distance(g[0].A) < 1e-9 && Turn(l.A, l.B, g[0].A, g[0].B) < maxTurn);
            if (next < 0 || next == i) continue;
            groups[next] = groups[i].Concat(groups[next]).ToList();
            groups.RemoveAt(i--);
        }
        return groups.Select(g => Shapes.Union(g.Select(f => (G)f.Quad))).ToList();
    }

    // ---------------------------------------------------------------- 壁の影

    static WallShading BuildShading(Building b, RoomBuildResult r, PatternSet wallPat, string file, DiagnosticLog diags)
    {
        var list = b.Walls?.Shading ?? new();
        var layers = new List<WallShading.Layer>();
        var vo = b.Outline.NeedVertices();
        int n = vo.Vertices.Count;
        for (int k = 0; k < list.Count; k++)
        {
            var ly = list[k];
            string ptr = $"/walls/shading/{k}";
            if (wallPat.Dims.Count == 0)
            {
                diags.Add(DiagnosticCode.ShadingNoDimensions, file, ptr, new { pattern = wallPat.Name });
                continue;
            }
            var sets = new List<(int, string)>();
            foreach (var (dn, v) in ly.Set)
            {
                int di = wallPat.Dim(dn);
                if (di < 0) { diags.Add(DiagnosticCode.ShadingDimensionUnknown, file, ptr + "/set", new { pattern = wallPat.Name, dimension = dn, dimensions = string.Join(", ", wallPat.DimNames) }); continue; }
                if (!wallPat.HasValue(di, v)) { diags.Add(DiagnosticCode.ShadingValueUnknown, file, ptr + "/set", new { pattern = wallPat.Name, dimension = dn, value = v }); continue; }
                sets.Add((di, wallPat.Value(di, v)));
            }
            if (sets.Count == 0) { if (ly.Set.Count == 0) diags.Add(DiagnosticCode.ShadingSetEmpty, file, ptr); continue; }
            int fi = vo.Vertices.FindIndex(v => Names.Same(v.Id, ly.Along.From)), ti = vo.Vertices.FindIndex(v => Names.Same(v.Id, ly.Along.To));
            if (fi < 0 || ti < 0) continue;   // 参照の検査で知らせている
            Coordinate C(int i) => new(r.Vertices[i].X, r.Vertices[i].Y);
            var span = new OutlineSpan(r.Loop, C(fi), C((fi + 1) % n), C(ti), fi == ti);
            var pts = ly.Profile.Points.Count > 0 ? ly.Profile.Points.Select(p => (p[0] * 100, p[1] * 100)).ToList() : new() { (0.0, 100.0), (100.0, 100.0) };
            pts = pts.OrderBy(p => p.Item1).ThenBy(p => p.Item2).ToList();
            var interp = ly.Profile.Interpolation ?? "linear";
            if (interp is not ("linear" or "smooth")) diags.Add(DiagnosticCode.ShadingInterpolation, file, ptr + "/profile/interpolation", new { interpolation = interp });
            layers.Add(new WallShading.Layer(span, (float)ly.Blend, WallShading.Profile(pts, interp == "smooth"), sets));
        }
        return new WallShading(layers, layers.Count > 0 ? r.Loop : null);
    }

    // ---------------------------------------------------------------- マスク

    /// <summary>領域・部屋の名前 → 領域の番号の集合（マスクの regions）。領域の ID と、部屋の ID（その部屋の領域すべて）</summary>
    static Dictionary<string, HashSet<int>> BuildRegionNames(Building b, RoomBuildResult r, string buildingId)
    {
        var names = new Dictionary<string, HashSet<int>>();
        var defRoom = b.Interior?.Regions?.Default?.Room.Value;
        for (int i = 0; i < r.Regions.Count; i++)
        {
            var it = r.Regions[i].Item;
            var room = (it != null && it.Room.IsSet ? it.Room.Value : defRoom) ?? buildingId;
            var key = Names.Normalize(room);
            if (!names.TryGetValue(key, out var set)) names[key] = set = new();
            set.Add(i);
        }
        for (int i = 0; i < r.Regions.Count; i++)
            if (r.Regions[i].Item is { } it) names[Names.Normalize(it.Id)] = new() { i };   // 領域の ID は部屋の ID より先に引く
        return names;
    }

    static void LoadMasks(MapProject project, Building b, RoomBuildResult r, MaskImages masks, Dictionary<string, HashSet<int>> names, string file, DiagnosticLog diags)
    {
        var list = b.Masks ?? new();
        var vo = b.Outline.NeedVertices();
        for (int k = 0; k < list.Count; k++)
        {
            var mk = list[k];
            string ptr = $"/masks/{k}";
            if (!project.Files.Exists(mk.Image)) continue;   // 参照の検査で知らせている
            int vi = vo.Vertices.FindIndex(v => Names.Same(v.Id, mk.Anchor.Vertex));
            if (vi < 0) continue;
            double ax = r.Vertices[vi].X + mk.Anchor.Offset.X, ay = r.Vertices[vi].Y + mk.Anchor.Offset.Y;
            double mppu = mk.Ppu ?? r.Ppu;
            HashSet<string>? Targets(IEnumerable<string>? ts, string p)
            {
                var set = new HashSet<string>();
                foreach (var t in ts ?? MaskTargets.All)
                {
                    if (!MaskTargets.All.Contains(t)) { diags.Add(DiagnosticCode.MaskTargetUnknown, file, p, new { target = t, targets = string.Join(" / ", MaskTargets.All) }); return null; }
                    set.Add(t);
                }
                return set;
            }
            HashSet<int>? Areas(IEnumerable<string>? rs, string p, out bool ok)
            {
                ok = true;
                if (rs == null) return null;
                var set = new HashSet<int>();
                foreach (var a in rs)
                {
                    if (!names.TryGetValue(Names.Normalize(a), out var s)) { diags.Add(DiagnosticCode.MaskRegionUnknown, file, p, new { region = a }); ok = false; continue; }
                    set.UnionWith(s);
                }
                return set;
            }
            var targets = Targets(mk.Targets, ptr + "/targets");
            var areas = Areas(mk.Regions, ptr + "/regions", out bool areasOk);
            if (targets == null || !areasOk) continue;
            var perLayer = new Dictionary<string, (string Name, JsonObject Cfg)>();
            foreach (var (lname, cfg) in mk.Layers ?? new JsonObject())
            {
                if (cfg is not JsonObject co) continue;
                foreach (var (key, _) in co)
                    if (key is not ("targets" or "regions")) diags.Add(DiagnosticCode.MaskLayerConfig, file, ptr + "/layers", new { layer = lname, key });
                perLayer[Names.Normalize(lname)] = (lname, co);
            }
            List<(string Name, FloatImage Rgba, double Opacity)> items;
            int w, h;
            try
            {
                if (LayeredImage.IsLayered(mk.Image))
                {
                    var (lw, lh, layers) = LayeredImage.Read(project.Files, mk.Image);
                    (w, h) = (lw, lh);
                    items = layers.Select(l => (l.Name, l.Rgba, l.Opacity)).ToList();
                }
                else
                {
                    if (mk.Layer == null) { diags.Add(DiagnosticCode.MaskLayerMissing, file, ptr); continue; }
                    var im = FloatImage.FromBytes(Png.Decode(project.Files.Read(mk.Image)!));
                    (w, h) = (im.Width, im.Height);
                    items = new() { (mk.Layer, im, 1.0) };
                }
            }
            catch (Exception e) when (Faults.IsLibrary(e)) { diags.Add(DiagnosticCode.MaskReadFailed, file, ptr + "/image", new { image = mk.Image, error = e.Message }); continue; }
            double x0 = ax, y1 = ay + h / mppu;
            var found = new HashSet<string>();
            foreach (var (name, rgba, op) in items)
            {
                var nn = Names.Normalize(name);
                if (nn == "mapimage" || nn.StartsWith('#')) continue;   // 参考用のマップ画像・下書き
                if (nn.Count(c => c == '=') != 1)
                {
                    diags.Add(DiagnosticCode.MaskLayerName, file, ptr, new { mask = mk.Id, layer = name });
                    continue;
                }
                var parts = name.Split('=');
                var lt = targets; var la = areas;
                if (perLayer.TryGetValue(nn, out var pl))
                {
                    found.Add(nn);
                    string lp = $"{ptr}/layers/{pl.Name}";
                    if (pl.Cfg["targets"] is JsonArray ta) lt = Targets(ta.Select(x => x!.GetValue<string>()), lp + "/targets") ?? lt;
                    if (pl.Cfg["regions"] is JsonArray ra) la = Areas(ra.Select(x => x!.GetValue<string>()), lp + "/regions", out _) ?? la;
                }
                var (alpha, blend) = MaskImages.Channels(rgba, op);
                masks.Layers.Add(new MaskImages.Layer
                {
                    MaskIndex = k, MaskId = mk.Id, Name = name, DimName = parts[0].Trim(), ValueName = parts[1].Trim(),
                    X0 = x0, Y1 = y1, Ppu = mppu, W = w, H = h, Alpha = alpha, Blend = blend, TargetSet = lt, Areas = la,
                });
            }
            foreach (var (nn, (lname, _)) in perLayer)
                if (!found.Contains(nn)) diags.Add(DiagnosticCode.MaskLayerNotFound, file, ptr + "/layers", new { layer = lname, image = mk.Image });
        }
    }
}

/// <summary>
/// 重なるほかの部屋の建物（ワールド）: 上面までの形（Bfull）と、上面（Bfull から床・内壁面の R とドアの開口 O を除いた物）と、
/// 外壁（上端の辺と、見える所 = 四角形からその建物の Bfull・O を除いた物）
/// </summary>
public sealed record Neighbors(G Full, G Caps, IReadOnlyList<(Shapes.Face Face, G Shown)> Faces)
{
    /// <summary>ほかの建物の壁面と続く所。無ければ null</summary>
    public WallJoins? Joins { get; init; }

    /// <summary>建物 room から見た、重なるほかの建物</summary>
    public static Neighbors? Of(RoomBuildResult room, IReadOnlyList<RoomBuildResult> others) => Of(others) is { } n ? n with { Joins = WallJoins.Of(room, others) } : null;

    public static Neighbors? Of(IEnumerable<RoomBuildResult> rooms)
    {
        var list = rooms.ToList();
        return list.Count == 0 ? null : new Neighbors(Shapes.Union(list.Select(x => x.Bfull)), Shapes.Union(list.Select(x => x.Bfull.Difference(x.R).Difference(x.O))),
            list.SelectMany(x => x.ExteriorFaces.Select(f => (f, f.Quad.Difference(x.Bfull).Difference(x.O)))).Where(t => !t.Item2.IsEmpty).ToList());
    }

    /// <summary>キャッシュの鍵</summary>
    public string Key => Full.ToText() + "|" + Caps.ToText() + "|" + string.Join(";", Faces.Select(f => f.Shown.ToText())) + Joins?.Key;

    /// <summary>
    /// 外壁 f より手前にあるほかの外壁の所: 2 つの面の上端の辺（どちらも x が増える向き）が x で重なる区間のうち、
    /// ほかの辺の y が f の辺の y より小さい（下にある = 手前）区間の、ほかの面の見える所
    /// </summary>
    public static G Nearer(Shapes.Face f, IReadOnlyList<(Shapes.Face Face, G Shown)> faces)
    {
        var parts = Parts(f, faces).Select(t => t.Part).ToList();
        return parts.Count == 0 ? Shapes.Empty : Shapes.Union(parts);
    }

    /// <summary>
    /// 外壁 f の建物が、手前のほかの建物に譲る所: Nearer の区間の、ほかの建物の外壁の見える所と、
    /// その上に伸びるほかの建物の形（上面まで。body。f の外壁の高さの中だけ）と、それらの縁の線（縁から両側に線の太さの半分 half）
    /// </summary>
    public static G Yield(Shapes.Face f, IReadOnlyList<(Shapes.Face Face, G Shown)> faces, double half, G? body = null)
    {
        var parts = new List<G>();
        var quad = body == null ? null : f.Quad.Buffer(half);
        foreach (var (part, shown, strip) in Parts(f, faces))
        {
            var shape = part;
            var edge = shown.Boundary.Intersection(strip);
            if (quad != null)
            {
                // 形どうしが境界で接すると、重なりは面と線・点が混ざった物になり、Geometry.Union は受け付けない
                var near = Shapes.SolidIntersection(strip, quad);
                var b = Shapes.SolidIntersection(body!, near);
                if (!b.IsEmpty) shape = Shapes.Union(new[] { shape, b });
                edge = Shapes.Union(new[] { edge, body!.Boundary.Intersection(near) });
            }
            parts.Add(shape);
            if (!edge.IsEmpty) parts.Add(edge.Buffer(half, NetTopologySuite.Operation.Buffer.EndCapStyle.Flat));
        }
        return parts.Count == 0 ? Shapes.Empty : Shapes.Union(parts);
    }

    /// <summary>Nearer の区間ごとの所（ほかの面の見える所 ∩ 区間の帯）と、ほかの面の見える所・区間の帯</summary>
    static IEnumerable<(G Part, G Shown, G Strip)> Parts(Shapes.Face f, IReadOnlyList<(Shapes.Face Face, G Shown)> faces)
    {
        const double eps = 1e-6;
        var env = f.Quad.EnvelopeInternal;
        static double Y(Shapes.Face e, double x) => e.A.Y + (e.B.Y - e.A.Y) * (x - e.A.X) / (e.B.X - e.A.X);
        foreach (var (o, shown) in faces)
        {
            if (!shown.EnvelopeInternal.Intersects(env)) continue;
            double lo = Math.Max(f.A.X, o.A.X), hi = Math.Min(f.B.X, o.B.X);
            if (hi - lo < eps) continue;
            double dlo = Y(o, lo) - Y(f, lo), dhi = Y(o, hi) - Y(f, hi);   // 負ならほかの面が手前
            double x0 = lo, x1 = hi;
            if (dlo >= -eps && dhi >= -eps) continue;
            if (dlo >= -eps) x0 = lo + (hi - lo) * dlo / (dlo - dhi);
            else if (dhi >= -eps) x1 = lo + (hi - lo) * dlo / (dlo - dhi);
            if (x1 - x0 < eps) continue;
            var strip = Shapes.Box(x0, shown.EnvelopeInternal.MinY - 1, x1, shown.EnvelopeInternal.MaxY + 1);
            var part = shown.Intersection(strip);
            if (!part.IsEmpty) yield return (part, shown, strip);
        }
    }
}
