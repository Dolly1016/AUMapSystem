using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Geometry;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// ミニマップ。部屋・通路の出力の minimap（塗り・線・部屋名）から、ゲームのミニマップと同じ
/// 「着色用のマスク」形式の画像を作る。部屋 = 純赤、廊下 = 薄赤、屋外 = 半透明の薄赤、線 = 白。4 倍で描いて LANCZOS で縮める
/// </summary>
public static class MinimapBuilder
{
    const double Ppu = 100.0;
    const int SS = 4;
    static readonly (double W, double H) Target = (9.8, 5.6);   // ミニマップの座標系での大きさの目安（Skeld）
    static readonly Dictionary<string, byte[]> Colors = new()
    {
        ["room"] = new byte[] { 255, 0, 0, 255 },
        ["hall"] = new byte[] { 255, 182, 182, 255 },
        ["outdoor"] = new byte[] { 255, 146, 146, 178 },
    };
    static readonly byte[] White = { 255, 255, 255, 255 };
    /// <summary>部屋・廊下・屋外の塗りの色。部屋ごとのミニマップで、塗りと線を見分ける（MinimapRooms）</summary>
    public static byte[] RoomColor => Colors["room"];
    public static byte[] HallColor => Colors["hall"];
    public static byte[] OutdoorColor => Colors["outdoor"];

    /// <param name="Scale">ゲームのミニマップの縮尺（出力の mapScale）</param>
    /// <param name="Origin">ワールドの原点の、画像の中の位置（画素）</param>
    public sealed record Result(string Name, JsonObject Output, Rgba8Image Image, double Scale, (double X, double Y) Origin)
    {
        /// <summary>ワールドの 1 単位の画素</summary>
        public double PixelsPerUnit => Ppu / Scale;
    }

    static List<double[]> Pts(JsonNode? n) => n!.AsArray().Select(p => new[] { p![0]!.GetValue<double>(), p[1]!.GetValue<double>() }).ToList();
    static LineString Line(IEnumerable<double[]> pts) => Shapes.F.CreateLineString(pts.Select(p => new Coordinate(p[0], p[1])).ToArray());

    /// <summary>
    /// minimap.extendEnds の部屋・通路の線の端を、ほかの部屋・通路の塗りの縁や線（と walls）まで延ばし、継ぎ目を塗る。
    /// mms は部屋・通路の minimap（中の fill / lines を書き換える）
    /// </summary>
    static void ExtendEnds(List<(List<List<double[]>> Fill, List<bool> Holes, List<List<double[]>> Lines, JsonNode? Ext)> mms, List<List<double[]>> walls)
    {
        for (int i = 0; i < mms.Count; i++)
        {
            var mm = mms[i];
            double maxLen;
            if (mm.Ext is JsonValue ev && ev.TryGetValue<bool>(out var eb)) { if (!eb) continue; maxLen = 2.0; }
            else if (mm.Ext is JsonValue nv && nv.TryGetValue<double>(out var en)) { if (en == 0) continue; maxLen = en; }
            else continue;
            var gs = new List<G>();
            for (int j = 0; j < mms.Count; j++)
            {
                if (j == i) continue;
                foreach (var ring in mms[j].Fill) if (ring.Count >= 2) gs.Add(Line(ring.Append(ring[0])));
                foreach (var l in mms[j].Lines) if (l.Count >= 2) gs.Add(Line(l));
            }
            foreach (var w in walls) if (w.Count >= 2) gs.Add(Line(w));
            var tg = Shapes.Union(gs);
            var moved = new List<(double[] E, double[] Ne)>();
            foreach (var line in mm.Lines)
                foreach (var (ie, ip) in new[] { (0, 1), (-1, -2) })
                {
                    int a = ie < 0 ? line.Count + ie : ie, bq = ip < 0 ? line.Count + ip : ip;
                    var e = line[a]; var q = line[bq];
                    double L = Math.Sqrt((e[0] - q[0]) * (e[0] - q[0]) + (e[1] - q[1]) * (e[1] - q[1]));
                    if (L < 1e-9) continue;
                    double dx = (e[0] - q[0]) / L, dy = (e[1] - q[1]) / L;
                    var ray = Line(new[] { new[] { e[0] + dx * 1e-4, e[1] + dy * 1e-4 }, new[] { e[0] + dx * maxLen, e[1] + dy * maxLen } });
                    var cand = new List<Coordinate>();
                    void Collect(G g)
                    {
                        if (g.IsEmpty) return;
                        if (g is Point or LineString) cand.AddRange(g.Coordinates);
                        else if (g is GeometryCollection gc) foreach (var x in gc.Geometries) Collect(x);
                    }
                    Collect(ray.Intersection(tg));
                    if (cand.Count == 0) continue;
                    var ne = cand.MinBy(c => (c.X - e[0]) * dx + (c.Y - e[1]) * dy)!;
                    line[a] = new[] { ne.X, ne.Y };
                    moved.Add((e, new[] { ne.X, ne.Y }));
                }
            // 継ぎ目の塗り: 元の端どうしが近い組ごとに、元の端と延ばした端を囲む形
            var used = new bool[moved.Count];
            for (int a = 0; a < moved.Count; a++)
            {
                if (used[a]) continue;
                var grp = new List<int> { a };
                for (int b = a + 1; b < moved.Count; b++)
                {
                    double d = Math.Sqrt(Math.Pow(moved[a].E[0] - moved[b].E[0], 2) + Math.Pow(moved[a].E[1] - moved[b].E[1], 2));
                    if (!used[b] && d <= maxLen) grp.Add(b);
                }
                foreach (var g in grp) used[g] = true;
                if (grp.Count < 2) continue;
                var hull = Shapes.F.CreateMultiPointFromCoords(grp.SelectMany(g => new[] { moved[g].E, moved[g].Ne }).Select(p => new Coordinate(p[0], p[1])).ToArray()).ConvexHull();
                if (hull is Polygon hp && hp.Area > 1e-6)
                {
                    mm.Fill.Add(hp.Shell.Coordinates.SkipLast(1).Select(c => new[] { c.X, c.Y }).ToList());
                    mm.Holes.Add(false);
                }
            }
        }
    }

    /// <summary>
    /// ミニマップを作る。objects は塗る順（通路が先、部屋が後。部屋が上）の部屋・通路の出力。
    /// spec はマップの minimap（padding、lineWidthPx、任意の name / mapScale / areas / walls）。
    /// outdoor は屋外の背景の面（屋外の色で塗る）、outdoorWalls はその壁（線を引く）。書かなければ屋外も外周の線も描かない
    /// （前は地面 ground の四角を屋外で塗り、その外に線を引いていた）。ground は、描く物が何も無いときの範囲にだけ使う
    /// </summary>
    public static Result Build(List<JsonObject> objects, MinimapSpec? spec, double[] ground, IReadOnlyList<G>? outdoor = null, List<List<double[]>>? outdoorWalls = null)
    {
        var extra = spec?.Extra ?? new Dictionary<string, JsonElement>();
        JsonNode? X(string k) => extra.TryGetValue(k, out var e) ? JsonNode.Parse(e.GetRawText()) : null;
        string name = X("name")?.GetValue<string>() ?? "Minimap";
        double pad = spec?.Padding ?? 0.6, linePx = spec?.LineWidthPx ?? 3;
        var g = ground;
        var areas = X("areas") is JsonArray aa
            ? aa.Select(a => (Kind: a!["kind"]?.GetValue<string>() ?? "outdoor", Poly: Pts(a["polygon"]))).ToList()
            : new();
        var walls = X("walls") is JsonArray wa ? wa.Select(w => Pts(w)).ToList() : new();
        walls.AddRange(outdoorWalls ?? new());
        // 屋外の面（重なりは合わせる。くり抜きは塗らない。大きい面から塗るので、くり抜きの中の面も残る）
        var outdoorPolys = outdoor is { Count: > 0 }
            ? Shapes.Polys(Shapes.Union(outdoor)).Where(q => !q.IsEmpty).OrderByDescending(q => q.Area).ToList()
            : new List<Polygon>();
        static List<double[]> Ring(LineString r) => r.Coordinates.SkipLast(1).Select(c => new[] { c.X, c.Y }).ToList();

        var mms = objects.Select(o =>
        {
            var mm = o["minimap"]!.AsObject();
            var fill = mm["fill"]!.AsArray().Select(r => Pts(r)).ToList();
            var holes = mm["fillHoles"] is JsonArray fh ? fh.Select(x => x!.GetValue<bool>()).ToList() : fill.Select(_ => false).ToList();
            return (Fill: fill, Holes: holes, Lines: mm["lines"]!.AsArray().Select(l => Pts(l)).ToList(), Ext: mm["extendEnds"]);
        }).ToList();
        ExtendEnds(mms, walls);

        // 全体の範囲
        var all = areas.SelectMany(a => a.Poly).Concat(walls.SelectMany(w => w)).Concat(mms.SelectMany(m => m.Fill.SelectMany(r => r)))
            .Concat(outdoorPolys.SelectMany(q => Ring(q.Shell))).ToList();
        if (all.Count == 0) all = new() { new[] { g[0], g[1] }, new[] { g[2], g[3] } };   // 何も無い: 地面の範囲
        double minx = all.Min(p => p[0]) - pad, maxx = all.Max(p => p[0]) + pad, miny = all.Min(p => p[1]) - pad, maxy = all.Max(p => p[1]) + pad;
        double scale = X("mapScale")?.GetValue<double>() is { } ms && ms != 0 ? ms : Math.Max((maxx - minx) / Target.W, (maxy - miny) / Target.H);
        double k = Ppu / scale;
        int W = (int)Math.Ceiling((maxx - minx) * k), H = (int)Math.Ceiling((maxy - miny) * k);
        double ox = -minx * k, oy = maxy * k;
        (double, double) P(double[] p) => ((p[0] * k + ox) * SS, (oy - p[1] * k) * SS);

        var im = new Rgba8Image(W * SS, H * SS);
        int IW = W * SS, IH = H * SS;
        void Set(int x, int y, byte[] c) { if (x >= 0 && x < IW && y >= 0 && y < IH) Buffer.BlockCopy(c, 0, im.Data, (y * IW + x) * 4, 4); }
        Raster.HLine HL(byte[] c) => (x0, y, x1) => { for (int x = x0; x <= x1; x++) Set(x, y, c); };
        void FillPoly(List<double[]> ring, byte[] c) => Raster.FillPolygon(ring.Select(P).ToList(), IH, HL(c));

        // 塗り: 屋外・廊下 → 部屋（部屋が上）
        foreach (var q in outdoorPolys)
        {
            FillPoly(Ring(q.Shell), Colors["outdoor"]);
            foreach (var h in q.Holes) FillPoly(Ring(h), new byte[4]);
        }
        foreach (var (kind, poly) in areas) FillPoly(poly, Colors.GetValueOrDefault(kind) ?? Colors["outdoor"]);
        for (int i = 0; i < objects.Count; i++)
        {
            var kind = objects[i]["minimap"]!["kind"]?.GetValue<string>() ?? "room";
            for (int r = 0; r < mms[i].Fill.Count; r++)
                FillPoly(mms[i].Fill[r], mms[i].Holes.ElementAtOrDefault(r) ? new byte[4] : Colors.GetValueOrDefault(kind) ?? Colors["room"]);
        }
        // 線: 部屋の壁の中心線と、部屋以外の壁。端は丸める
        int width = (int)Math.Round(linePx * SS);
        foreach (var line in mms.SelectMany(m => m.Lines).Concat(walls))
        {
            var q = line.Select(P).ToList();
            Raster.WideLine(q, width, IH, HL(White), (x, y) => Set(x, y, White));
            foreach (var (x, y) in new[] { q[0], q[^1] })
                Raster.Ellipse(x - width / 2.0, y - width / 2.0, x + width / 2.0, y + width / 2.0, HL(White));
        }
        var img = Raster.ResizeLanczos(im, W, H);

        var labels = new JsonArray();   // 部屋名は、マップの部屋から（SetLabels）
        scale = Math.Round(scale, 5);
        var origin = (X: Math.Round(ox, 3), Y: Math.Round(oy, 3));
        var output = new JsonObject
        {
            ["minimap"] = true, ["image"] = name + ".png", ["mapScale"] = scale, ["ppu"] = Ppu,
            ["size"] = new JsonArray(W, H), ["origin"] = new JsonArray(origin.X, origin.Y), ["labels"] = labels,
        };
        return new Result(name, output, img, scale, origin);
    }

    /// <summary>ミニマップの部屋名（マップの部屋の、部屋名の位置。ワールド座標）を出力に書く</summary>
    public static void SetLabels(Result minimap, IEnumerable<RoomShape> rooms, IReadOnlySet<string>? doorRooms = null)
    {
        static double R4(double v) => Math.Round(v, 4);
        // ドアのサボタージュのボタン: 機能的なドアのある部屋（種類）ごとに 1 つ
        if (doorRooms != null)
            minimap.Output["doorButtons"] = new JsonArray(rooms.Where(r => r.Room.SystemType is { } st && doorRooms.Contains(st)).Select(r =>
                (JsonNode)new JsonObject { ["systemType"] = r.Room.SystemType, ["world"] = new JsonArray(R4(r.DoorAt.X), R4(r.DoorAt.Y)) }).ToArray());
        minimap.Output["labels"] = new JsonArray(rooms.Select(r =>
        {
            var lo = new JsonObject { ["text"] = r.Room.DisplayName, ["world"] = new JsonArray(R4(r.LabelAt.X), R4(r.LabelAt.Y)) };
            if (r.Room.SystemType != null) lo["systemType"] = r.Room.SystemType;
            return (JsonNode)lo;
        }).ToArray());
    }

}
