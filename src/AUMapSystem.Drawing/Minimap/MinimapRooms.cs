using System.Text.Json.Nodes;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 部屋ごとのミニマップ。ミニマップの画像を、ゲームの部屋ごとの絵と「部屋の外」の絵に分ける。
/// アドミンで見られない部屋を暗くするなど、部屋ごとに見た目を変えるために使う。
/// 分け方: 部屋を割り当てる領域（建物の領域・通路の床。MapRooms.Pieces）を起点に、ミニマップの画素を近い領域に割り振る。
///   - 部屋の塗り（赤）は建物の領域が、廊下の塗り（薄い赤）は通路が、どこまでも割り振る（建物の上の壁の帯など、床の外の塗りも、近い領域の部屋になる）。
///     通路の床が建物の中に入っていても、部屋の塗りは通路の物にしない。塗りは、その画素に描いた建物（ミニマップで一番上に塗った建物）の領域だけが取る
///   - 線の画素（白の線とそのぼかし）は、塗りから Reach 画素まで（屋外の壁の線のように、塗りから離れた線は部屋の外）
///   - 屋外の塗りは割り振らない（部屋の外）
/// 種類のある部屋の領域の画素がその部屋の絵、残り（通路・部屋の無い領域・種類の無い部屋・屋外）が部屋の外の絵。
/// 分けた絵は重ならず、全部を重ねると元のミニマップと同じになる。絵は、見える画素の範囲に切り詰め、ミニマップの画像の中の位置（左上が原点の画素）を持つ
/// </summary>
public static class MinimapRooms
{
    /// <summary>塗りから、線の画素を割り振る距離（画素）の、線の太さへの足し分</summary>
    const int ReachMargin = 2;

    /// <summary>分けた画像 1 枚。Rect は元のミニマップの画像の中の位置と大きさ（x, y, w, h）。見える画素が無ければ Image は null</summary>
    public sealed record Piece(string Key, string File, Rgba8Image? Image, int[] Rect);

    public sealed record Result(List<Piece> Rooms, Piece Outside)
    {
        /// <summary>画像のある物（部屋ごと → 部屋の外）</summary>
        public IEnumerable<Piece> WithImage() => Rooms.Append(Outside).Where(p => p.Image != null);
    }

    public static string FileName(MinimapBuilder.Result mm, string key) => $"{mm.Name}.{key}.png";
    public const string OutsideKey = "outside";

    const int Unknown = -1, Other = -2;

    /// <summary>
    /// 分ける。rooms は出力する部屋（Rooms.json の順）、pieces は部屋を割り当てる領域のすべて。
    /// drawn はミニマップに塗った建物（建物の UID と出力。塗った順）。linePx はミニマップの線の太さ（画素）
    /// </summary>
    public static Result Split(MinimapBuilder.Result mm, IReadOnlyList<RoomShape> rooms, IEnumerable<RoomPiece> pieces,
        IReadOnlyList<(string Id, JsonObject Output)> drawn, double linePx)
    {
        var im = mm.Image;
        int W = im.Width, H = im.Height;
        double k = mm.PixelsPerUnit;
        var (ox, oy) = mm.Origin;
        (double, double) P(Coordinate c) => (c.X * k + ox, oy - c.Y * k);

        var owner = new int[W * H];
        Array.Fill(owner, Unknown);
        var origin = new int[W * H];   // 割り振った起点の建物（building の番号）
        var color = new PixelKind[W * H];   // 割り振った起点の塗り（Room / Hall）。同じ塗りだけをたどる
        // 画素ごとの、塗った建物（drawn の番号。後に塗った建物が上）
        var building = new int[W * H];
        Array.Fill(building, -1);
        for (int b = 0; b < drawn.Count; b++)
        {
            var mmo = drawn[b].Output["minimap"]?.AsObject();
            if (mmo?["fill"] is not JsonArray fill) continue;
            var holes = mmo["fillHoles"] as JsonArray;
            for (int r = 0; r < fill.Count; r++)
            {
                bool hole = holes != null && r < holes.Count && holes[r]!.GetValue<bool>();
                int v = hole ? -1 : b;
                var ring = fill[r]!.AsArray().Select(q => P(new Coordinate(q![0]!.GetValue<double>(), q[1]!.GetValue<double>()))).ToList();
                Raster.FillPolygon(ring, H, (x0, y, x1) => { if (y < 0 || y >= H) return; for (int x = Math.Max(x0, 0); x <= Math.Min(x1, W - 1); x++) building[y * W + x] = v; });
            }
        }
        var buildingIndex = drawn.Select((d, i) => (d.Id, i)).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Last().i);
        // 起点: 領域の形の中の画素。通路を先に、部屋の建物の領域を後に（重なれば領域）
        foreach (var pc in pieces.OrderBy(x => x.Corridor ? 0 : 1))
        {
            int bi = buildingIndex.GetValueOrDefault(pc.BuildingId, -1);
            int idx = pc.RoomId == null ? -1 : rooms.ToList().FindIndex(r => Names.Same(r.Room.Id, pc.RoomId));
            int id = idx >= 0 ? idx : Other;
            foreach (var poly in Polys(pc.Shape))
            {
                var inside = new List<int>();
                Fill(poly.Shell, (x0, y, x1) => { for (int x = Math.Max(x0, 0); x <= Math.Min(x1, W - 1); x++) inside.Add(y * W + x); });
                var holes = new HashSet<int>();
                foreach (var h in poly.Holes)
                    Fill(h, (x0, y, x1) => { for (int x = Math.Max(x0, 0); x <= Math.Min(x1, W - 1); x++) holes.Add(y * W + x); });
                foreach (var p in inside)
                {
                    if (holes.Contains(p)) continue;
                    var kind = Classify(im.Data, p);
                    if (kind == PixelKind.None || kind == (pc.Corridor ? PixelKind.Room : PixelKind.Hall)) continue;   // 通路は赤を、領域は薄い赤を取らない
                    if (kind != PixelKind.Line && building[p] != bi) continue;   // ほかの建物の塗りは取らない
                    owner[p] = id;
                    origin[p] = bi;
                    color[p] = kind == PixelKind.Line ? (pc.Corridor ? PixelKind.Hall : PixelKind.Room) : kind;
                }
            }
        }
        void Fill(LineString ring, Raster.HLine hl) =>
            Raster.FillPolygon(ring.Coordinates.Select(P).ToList(), H, (x0, y, x1) => { if (y >= 0 && y < H) hl(x0, y, x1); });

        // 近い領域へ割り振る。起点の画素の位置を伝えながら広げ、まっすぐな距離で一番近い起点の領域にする
        // （8 近傍でたどり、より近い起点が届いたら付け替える）。線は、塗りから続けて reach 画素まで
        int reach = (int)Math.Ceiling(linePx) + ReachMargin;
        var run = new int[W * H];
        var seedAt = new int[W * H];
        var d2 = new long[W * H];
        var fixedSeed = new bool[W * H];
        var queue = new Queue<int>();
        for (int p = 0; p < owner.Length; p++)
            if (owner[p] != Unknown) { seedAt[p] = p; fixedSeed[p] = true; queue.Enqueue(p); }
        while (queue.Count > 0)
        {
            int p = queue.Dequeue(), px = p % W, py = p / W;
            int sx = seedAt[p] % W, sy = seedAt[p] / W;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = px + dx, ny = py + dy;
                    if ((dx == 0 && dy == 0) || nx < 0 || ny < 0 || nx >= W || ny >= H) continue;
                    int q = ny * W + nx;
                    if (fixedSeed[q]) continue;
                    var kind = Classify(im.Data, q);
                    if (kind == PixelKind.None) continue;
                    if (kind != PixelKind.Line && (kind != color[p] || building[q] != origin[p])) continue;
                    int r = kind == PixelKind.Line ? run[p] + 1 : 0;
                    if (r > reach) continue;
                    long d = (long)(nx - sx) * (nx - sx) + (long)(ny - sy) * (ny - sy);
                    if (owner[q] != Unknown && d >= d2[q]) continue;
                    owner[q] = owner[p];
                    color[q] = color[p];
                    origin[q] = origin[p];
                    seedAt[q] = seedAt[p];
                    d2[q] = d;
                    run[q] = r;
                    queue.Enqueue(q);
                }
        }

        var outp = rooms.Select((s, i) => Cut(mm, im, owner, p => owner[p] == i, s.Room.Id)).ToList();
        return new Result(outp, Cut(mm, im, owner, p => owner[p] < 0, OutsideKey));
    }

    enum PixelKind { None, Room, Hall, Line }

    /// <summary>部屋の塗りの色そのもの（Room）、廊下の塗りの色そのもの（Hall）、それ以外の見える画素（Line: 線とそのぼかし）、割り振らない画素（透明・屋外の塗り）</summary>
    static PixelKind Classify(byte[] d, int p)
    {
        int o = p * 4;
        byte r = d[o], g = d[o + 1], b = d[o + 2], a = d[o + 3];
        if (a == 0) return PixelKind.None;
        bool Is(byte[] c) => r == c[0] && g == c[1] && b == c[2] && a == c[3];
        if (Is(MinimapBuilder.OutdoorColor)) return PixelKind.None;
        if (Is(MinimapBuilder.RoomColor)) return PixelKind.Room;
        if (Is(MinimapBuilder.HallColor)) return PixelKind.Hall;
        return PixelKind.Line;
    }

    static Piece Cut(MinimapBuilder.Result mm, Rgba8Image im, int[] owner, Func<int, bool> mine, string key)
    {
        int W = im.Width, H = im.Height;
        int minx = W, miny = H, maxx = -1, maxy = -1;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int p = y * W + x;
                if (!mine(p) || im.Data[p * 4 + 3] == 0) continue;
                if (x < minx) minx = x; if (x > maxx) maxx = x;
                if (y < miny) miny = y; if (y > maxy) maxy = y;
            }
        var file = FileName(mm, key);
        if (maxx < 0) return new Piece(key, file, null, new[] { 0, 0, 0, 0 });
        int w = maxx - minx + 1, h = maxy - miny + 1;
        var outp = new Rgba8Image(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int p = (y + miny) * W + (x + minx);
                if (mine(p)) Buffer.BlockCopy(im.Data, p * 4, outp.Data, (y * w + x) * 4, 4);
            }
        return new Piece(key, file, outp, new[] { minx, miny, w, h });
    }

    static IEnumerable<Polygon> Polys(G g) => g switch
    {
        Polygon p => new[] { p },
        GeometryCollection gc => gc.Geometries.SelectMany(Polys),
        _ => Enumerable.Empty<Polygon>(),
    };

    /// <summary>Rooms.json の部屋・部屋の外に書く minimap（画像のファイルと位置。画素が無ければ null）</summary>
    public static JsonNode? Output(Piece p) => p.Image == null ? null : new JsonObject
    {
        ["image"] = p.File, ["rect"] = new JsonArray(p.Rect.Select(v => (JsonNode)v).ToArray()),
    };
}
