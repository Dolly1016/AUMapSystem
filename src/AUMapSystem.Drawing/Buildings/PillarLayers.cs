using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>別のレイヤーにする柱 1 本（スクリプトの柱と、壁の外側の柱。ワールド）</summary>
/// <param name="Index">interior.pillars の番号</param>
/// <param name="At">足元の中心（床の上の位置）</param>
/// <param name="Foot">足元の形</param>
/// <param name="Side">付いている壁（north・south・east・west）。独立した柱は null</param>
/// <param name="Blocked">通れない所（足元から頭まで）</param>
/// <param name="Top">影を作る頭の形</param>
public sealed record PillarStand(int Index, Pillar Pillar, Coordinate At, G Foot, double Height, string? Side, bool Collider, G Blocked, G Top)
{
    public string Pointer => $"/interior/pillars/{Index}";
    /// <summary>壁の向き（左から右。長さ 1）</summary>
    public Coordinate Along { get; init; } = new(1, 0);
    /// <summary>壁面の見えている壁の、内側の柱か。壁が傾いていても、付いている壁には隠れない</summary>
    public bool Facing { get; init; }
    /// <summary>足元のうち、壁に埋まらずに見える所。体は、この形を上へ伸ばした物</summary>
    public required G Seen { get; init; }
    /// <summary>頭の形（壁に入る所も含む）</summary>
    public required G Head { get; init; }
    /// <summary>頭が、付いている壁の上面と同じ高さか</summary>
    public bool Joined { get; init; }
}

/// <summary>
/// スクリプトの柱と壁の外側の柱を、部屋の画像とは別のレイヤーにする。スクリプトが無ければ、標準の描き方（ScriptPillar.draw）にする。柵と同じく、前後は床の上の位置（足元）で決まる。
/// 壁の外側の柱も、足元が外壁より手前なら外壁の手前に、奥なら外壁の後ろに描かれる
/// </summary>
public static class PillarLayers
{
    const int SuperSample = 2;
    const double Tie = 1e-3;

    /// <param name="others">近くのほかの建物の、壁と柱</param>
    internal static IEnumerable<BuiltObject> Build(MapProject project, LoadedBuilding lb, RoomBuildResult r, bool images, DiagnosticLog diags, IEnumerable<WallSolid>? others = null)
    {
        if (r.Stands.Count == 0) yield break;
        var line = MapColor.Hex(MapColor.Parse(AssetThemes.LineColor(project), "#000000"));
        double lineWidth = project.Map.Style?.LineWidth ?? 0.03;
        var cap = MapColor.Hex(MapColor.Parse(lb.Building.Walls?.Color ?? AssetThemes.CapColor(project), "#000000"));
        var mine = r.Solids().Where(s => !r.Stands.Any(p => ReferenceEquals(p.Foot, s.Foot))).ToList();
        var solids = mine.Concat(others ?? []).ToList();
        double half = RoomRenderer.HalfLine(project, r.Ppu);
        // 壁の輪郭線と同じ太さ（部屋の画像の画素にそろえた太さ）
        lineWidth = 2 * half;
        var walls = new Dictionary<string, ScriptAssets>();
        int number = 0;
        foreach (var p in r.Stands)
        {
            number++;
            if (project.Asset("pillars", p.Pillar.Type) is not { } type) continue;
            var script = DrawingScript.Of(type.Pack, type.Item.Def, $"{type.Pack.Id}/{type.Item.Name}");
            var wall = WallOf(project, lb.Building, r, p);
            if (!walls.TryGetValue(wall, out var assets)) walls[wall] = assets = new ScriptAssets(project, wall);
            var def = type.Item.Def;
            var color = ScriptProperties.LineColor(def) ?? line;
            double margin = type.Item.Def["margin"].Number() ?? 0.5;
            var e = Shapes.Translate(p.Head, 0, -p.Height).EnvelopeInternal;
            // 部屋の画像の画素の格子にそろえる（壁の線とつながる所を、にじませない）
            double Snap(double x, double origin, Func<double, double> round) => origin + round((x - origin) * r.Ppu) / r.Ppu;
            double x0 = Snap(e.MinX - margin, r.Canvas.Bounds[0], Math.Floor), y1 = Snap(e.MaxY + p.Height + margin, r.Canvas.Bounds[3], Math.Ceiling);
            int w = (int)Math.Ceiling((e.MaxX + margin - x0) * r.Ppu), h = (int)Math.Ceiling((y1 - (e.MinY - margin)) * r.Ppu);
            double x1 = x0 + w / r.Ppu, y0 = y1 - h / r.Ppu;
            Rgba8Image? image = null;
            if (images)
                try
                {
                    var input = Input(p, mine, r.Stands, r.R, cap, Shapes.Box(x0, y0, x1, y1));
                    var standard = new ScriptPillar(p.Seen, p.Head, p.Height, input["wall"] as ScriptPath, cap, color, lineWidth, (g, width, at) => g.Material(k => assets.Pattern(def["pattern"]?.GetValue<string>(), type.Pack, width, p.Height, k, color, lineWidth, at)));
                    input["pillar"] = standard;
                    Rgba8Image big;
                    if (script != null) big = script.Draw(x0, y0, x1, y1, r.Ppu * SuperSample, input, p.Pillar.Values, line, lineWidth, assets, g => standard.Canvas = g);
                    else
                        using (var g = new ScriptCanvas(x0, y0, x1, y1, r.Ppu * SuperSample, type.Pack.Read, color, lineWidth))
                        {
                            standard.Canvas = g;
                            standard.draw();
                            big = g.Image();
                        }
                    Hide(big, x0, y0, r.Ppu * SuperSample, p, p.Facing ? solids.Where(s => s.Foot.Distance(p.Foot) > Tie).ToList() : solids, half);
                    if (p.Side != null)
                    {
                        // 壁に埋まる所は、頭だけを描く。体は、壁の輪郭線の手前まで。頭は、壁の反対側の線の手前まで
                        var head = p.Head.Buffer(half);
                        if (!p.Joined) head = head.Union(Shapes.SweepUp(Shapes.Orient(p.Seen), p.Height).V.Buffer(half));
                        if (p.Pillar.Outside) Clip(big, x0, y0, r.Ppu * SuperSample, r.Bfull.Buffer(half).Difference(head).Union(r.R.Buffer(half)), true);
                        else Clip(big, x0, y0, r.Ppu * SuperSample, p.Joined ? r.R.Buffer(-half).Union(head).Intersection(r.Bfull.Buffer(-half)) : r.R.Buffer(-half).Union(head));
                    }
                    image = Bleed(Halve(big, w, h));
                }
                catch (DiagnosticException x) { diags.Add(x, lb.Placement.File, p.Pointer); }
            yield return RailingLayers.Overlay($"{r.Id}_pillar{number}", "pillar", number.ToString(), x0, y0, w, h, r.Ppu, p.Foot.EnvelopeInternal.MinY / 1000, image);
        }
    }

    /// <summary>柱の付く壁のパターン（WallFace.Pattern と同じ書き方）。壁面の見えない壁と独立した柱は、その所の領域の壁</summary>
    static string WallOf(MapProject project, Building b, RoomBuildResult r, PillarStand p)
    {
        bool south = p.Side == "south" && p.Pillar.Outside;
        if (south || p.Side == "north" && !p.Pillar.Outside)
            if (r.WallFaces.Where(w => w.South == south).MinBy(w => w.Shape.Quad.Distance(p.Foot)) is { } face) return face.Pattern;
        return WallFace.PatternOf(project, b, r.RegionNear(p.At.X, p.At.Y), p.Pillar.Outside);
    }

    /// <summary>スクリプトに渡す物。at = 足元の中心（dx・dy は壁の向き）、width・depth = 左右・前後の大きさ、foot・top = 足元と頭の形、wall = 同じ高さでつながる壁の上面（無ければ null）、pillar = 標準の描き方（ScriptPillar）、room = 部屋の床と壁面の見えている所、cap = 壁の上面の色</summary>
    static Dictionary<string, object?> Input(PillarStand p, List<WallSolid> own, IReadOnlyList<PillarStand> stands, G room, string cap, G near)
    {
        var e = p.Foot.EnvelopeInternal;
        var tops = p.Side == null ? [] : own.Where(s => Math.Abs(s.Height - p.Height) < Tie && s.Foot.Distance(p.Foot) < Tie).Select(s => Shapes.Translate(s.Foot, 0, s.Height).Intersection(near)).Select(g => Shapes.Union(Shapes.Polys(g))).Where(g => !g.IsEmpty).ToList();
        // 角などで頭が重なる柱とも、つなぐ
        if (tops.Count > 0) tops.AddRange(stands.Where(s => s != p && s.Side != null && Math.Abs(s.Height - p.Height) < Tie && s.Head.Intersects(p.Head)).Select(s => s.Head));
        return new()
        {
            ["at"] = new ScriptPoint(0, p.At.X, p.At.Y, p.Along.X, p.Along.Y), ["width"] = e.Width, ["depth"] = e.Height, ["height"] = p.Height,
            ["side"] = p.Side, ["outside"] = p.Pillar.Outside, ["foot"] = ScriptPath.Of(p.Foot), ["top"] = ScriptPath.Of(p.Head),
            ["wall"] = tops.Count == 0 ? null : ScriptPath.Of(Shapes.Union(tops)), ["room"] = ScriptPath.Of(room.Intersection(near)), ["cap"] = cap,
        };
    }

    /// <summary>1 / 2 に縮める。透明な画素の色は混ぜない（壁の上面と同じ色の頭の縁に、暗い線を出さない）</summary>
    static Rgba8Image Halve(Rgba8Image big, int w, int h)
    {
        var o = new Rgba8Image(w, h);
        int down = h * SuperSample - big.Height;
        Span<int> sum = stackalloc int[4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                sum.Clear();
                for (int k = 0; k < SuperSample * SuperSample; k++)
                {
                    int bx = x * SuperSample + k % SuperSample, by = y * SuperSample + k / SuperSample - down;
                    if (bx >= big.Width || by < 0 || by >= big.Height) continue;
                    int s = (by * big.Width + bx) * 4, a = big.Data[s + 3];
                    for (int c = 0; c < 3; c++) sum[c] += big.Data[s + c] * a;
                    sum[3] += a;
                }
                if (sum[3] == 0) continue;
                int d = (y * w + x) * 4;
                for (int c = 0; c < 3; c++) o.Data[d + c] = (byte)((sum[c] + sum[3] / 2) / sum[3]);
                o.Data[d + 3] = (byte)((sum[3] + SuperSample * SuperSample / 2) / (SuperSample * SuperSample));
            }
        return o;
    }

    /// <summary>縁の外の透明な画素に、隣の色を入れておく（拡大したとき、縁に暗い線を出さない）</summary>
    static Rgba8Image Bleed(Rgba8Image image)
    {
        var known = new bool[image.Width * image.Height];
        for (int i = 0; i < known.Length; i++) known[i] = image.Data[i * 4 + 3] > 0;
        for (int pass = 0; pass < 2; pass++)
        {
            var before = (bool[])known.Clone();
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                {
                    int i = y * image.Width + x, r = 0, g = 0, b = 0, n = 0;
                    if (before[i]) continue;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (x + dx < 0 || x + dx >= image.Width || y + dy < 0 || y + dy >= image.Height || !before[i + dy * image.Width + dx]) continue;
                            int k = (i + dy * image.Width + dx) * 4;
                            (r, g, b, n) = (r + image.Data[k], g + image.Data[k + 1], b + image.Data[k + 2], n + 1);
                        }
                    if (n == 0) continue;
                    (image.Data[i * 4], image.Data[i * 4 + 1], image.Data[i * 4 + 2], known[i]) = ((byte)(r / n), (byte)(g / n), (byte)(b / n), true);
                }
        }
        return image;
    }

    /// <summary>形の外（inside なら中）の画素を消す</summary>
    static void Clip(Rgba8Image image, double x0, double y0, double ppu, G keep, bool inside = false)
    {
        for (int px = 0; px < image.Width; px++)
        {
            var spans = RailingDepth.Column(keep, x0 + (px + 0.5) / ppu).ToList();
            for (int py = 0; py < image.Height; py++)
                if (y0 + (image.Height - py - 0.5) / ppu is var y && spans.Any(s => y >= s.From && y <= s.To) == inside) image.Data[(py * image.Width + px) * 4 + 3] = 0;
        }
    }

    /// <summary>
    /// 柱より手前に立っている物に隠れる画素を消す。壁と柱の頭が同じ高さでつながる所（両方の上面）は、どちらも見えるので残す
    /// </summary>
    static void Hide(Rgba8Image image, double x0, double y0, double ppu, PillarStand p, List<WallSolid> solids, double half)
    {
        double x1 = x0 + image.Width / ppu, y1 = y0 + image.Height / ppu, front = p.Foot.EnvelopeInternal.MinY;
        var near = solids.Where(s => s.Foot.EnvelopeInternal is var e && e.MinY < front && e.MaxX > x0 && e.MinX < x1 && e.MaxY + s.Height > y0 && e.MinY < y1)
            .Select(s => (Foot: Shapes.BufferMitre(s.Foot, half), s.Height)).ToList();
        if (near.Count == 0) return;
        double line = 1.5 * half;
        var head = Shapes.Translate(p.Head, 0, -p.Height).Buffer(line);   // 頭の縁の線の分だけ広い
        for (int px = 0; px < image.Width; px++)
        {
            double x = x0 + (px + 0.5) / ppu;
            var spans = near.SelectMany(s => RailingDepth.Column(s.Foot, x).Select(c => (From: c.From + half, To: c.To - half, s.Height))).Where(s => s.From < front - Tie).ToList();
            if (spans.Count == 0) continue;
            var tops = RailingDepth.Column(head, x).ToList();
            for (int py = 0; py < image.Height; py++)
            {
                int i = (py * image.Width + px) * 4 + 3;
                if (image.Data[i] == 0) continue;
                double y = y0 + (image.Height - py - 0.5) / ppu;
                foreach (var s in spans)
                {
                    if (y < s.From - half || y > s.To + s.Height + half) continue;
                    if (p.Height >= s.Height - Tie && y - s.Height >= s.From - half && tops.Any(t => y - p.Height >= t.From + line && y - p.Height <= t.To)) continue;
                    image.Data[i] = 0;
                    break;
                }
            }
        }
    }
}
