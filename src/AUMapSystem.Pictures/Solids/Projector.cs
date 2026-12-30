using System.Numerics;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>
/// 立体を、マップと同じ斜めの見下ろしで投影し、見えている面を取り出す。
/// 縦の長さは変えず、手前の物ほど画像の下へずらす。明るさは、面の向きと、ほかの立体の影から、3 段に分ける
/// </summary>
sealed class Projector
{
    /// <summary>1 画素を、いくつに分けて調べるか</summary>
    const int Fine = 5;
    const int MaxSize = 1024;
    /// <summary>となりの格子と、これより奥行きが離れていれば、線を引く（画素）</summary>
    const float Step = 5;
    /// <summary>影を落とす相手と、これより近ければ、影にしない（画素）</summary>
    const float Near = 1.5f;
    /// <summary>明るさの段の境目。面の向きと光の向きの近さ（-1〜1）</summary>
    const float Lit = 0.62f, Half = 0.12f;
    /// <summary>平らな面の境目。正面だけが見えるときは 2 段目、斜めに置いた箱では、左右の面の明るさが分かれる</summary>
    const float FlatHalf = 0.36f;

    /// <summary>投影する面 1 つ</summary>
    sealed record Item(int Piece, Patch Patch, SKPoint[] Screen, float[] Close);

    readonly ModelSpec spec;
    readonly Vector3 light;
    readonly float down, yaw, scale;
    readonly List<Item> items = [];
    readonly List<(Solid Solid, int Seed)> owners = [];
    readonly int wide, high;
    readonly int[] ids;
    readonly float[] close;
    readonly Vector3[] world, normal;
    /// <summary>モデルの色。色の無い所は、透明</summary>
    readonly SKColor[] paint;
    /// <summary>画像の左上へ移す量</summary>
    readonly SKPoint shift;
    readonly Posture posture;

    public int Width { get; }
    public int Height { get; }
    /// <summary>床の上の中心の、画像の中の位置</summary>
    public SKPoint Origin => Screen(Vector3.Zero);

    public Projector(ModelSpec spec)
    {
        if (spec.View.Down is < 0 or > 1.5 || spec.View.Scale <= 0) throw new DrawException("view の down は 0〜1.5、scale は 0 より大きい数です");
        if (spec.Asymmetry is < 0 or > 1) throw new DrawException("asymmetry は 0〜1 です");
        if (spec.Parts.Count == 0) throw new DrawException("parts に、立体を 1 つ以上書いてください");
        this.spec = spec;
        (down, yaw, scale) = ((float)spec.View.Down, (float)(-spec.View.Turn * Math.PI / 180), (float)spec.View.Scale);
        // 真上からの光でも、左右の面の明るさを変えるために、少し横から来る
        float aside = spec.Light.X != 0 ? (float)spec.Light.X : spec.Seed % 2 == 0 ? -0.45f : 0.45f;
        light = Vector3.Normalize(new(aside, (float)-spec.Light.Y, 0.55f));

        var turned = new List<(int Piece, Patch Patch)>();
        foreach (var (index, solid) in spec.Parts.Index())
            foreach (var copy in solid.Placed())
            {
                owners.Add((solid, ObjectPainter.SeedOf(spec, index) + owners.Count * 7));
                turned.AddRange(copy.Select(p => (owners.Count - 1, p.Moved(Turned, v => Vector3.Transform(v, Matrix4x4.CreateRotationY(yaw))))));
            }
        // 大きさは、立体の範囲と、線の太さから決まる
        posture = new(new(-1, -1, 1, 0), 0, 0, 0);
        var box = Bounds();
        posture = new(box, (float)spec.Asymmetry, 0, spec.Seed);
        box = Bounds();
        float margin = MarginOf(spec);
        box.Inflate(margin, margin);
        (Width, Height) = ((int)MathF.Ceiling(box.Width), (int)MathF.Ceiling(box.Height));
        CheckSize(Width, Height);
        shift = new(-box.Left + (Width - box.Width) / 2, -box.Top + (Height - box.Height) / 2);
        foreach (var (piece, patch) in turned) items.Add(new(piece, patch, [.. patch.Points.Select(Screen)], [.. patch.Points.Select(Closeness)]));

        (wide, high) = (Width * Fine, Height * Fine);
        paint = new SKColor[wide * high];
        (ids, close, world, normal) = (new int[wide * high], new float[wide * high], new Vector3[wide * high], new Vector3[wide * high]);
        Array.Fill(ids, -1);
        Array.Fill(close, float.MinValue);
        foreach (var (id, item) in items.Index()) Raster(id, item);

        SKRect Bounds()
        {
            var at = turned.SelectMany(t => t.Patch.Points).Select(Flat).ToList();
            var box = new SKRect(at.Min(p => p.X), at.Min(p => p.Y), at.Max(p => p.X), at.Max(p => p.Y));
            if (spec.FloorShadow == null) return box;
            foreach (var p in turned.SelectMany(t => t.Patch.Points).Select(Floor).Select(Flat)) box.Union(new SKRect(p.X, p.Y, p.X, p.Y));
            return box;
        }
    }

    /// <summary>立体のまわりに空ける幅。外側の線が入る</summary>
    public static float MarginOf(Subject subject) => ObjectPainter.LineOf(subject) / 2 + 1.5f;

    public static void CheckSize(int width, int height)
    {
        if (width > MaxSize || height > MaxSize) throw new DrawException($"画像が大きすぎます（{width}x{height}）。{MaxSize} 画素までです");
    }

    Vector3 Turned(Vector3 v) => Vector3.Transform(v * scale, Matrix4x4.CreateRotationY(yaw));
    SKPoint Flat(Vector3 v) => posture.Of(new SKPoint(v.X, -v.Y + v.Z * down));
    SKPoint Screen(Vector3 v) => Flat(v) + shift;
    /// <summary>見る人への近さ</summary>
    float Closeness(Vector3 v) => v.Z + v.Y * down;

    /// <summary>光の進む先の、床の上の位置。真上に近い光として、短く落とす</summary>
    Vector3 Floor(Vector3 v) => v.Y <= 0 ? v : new(v.X - light.X / light.Y * v.Y * 0.4f, 0, v.Z - light.Z / light.Y * v.Y * 0.2f);

    /// <summary>床に落ちる影の範囲</summary>
    public SKPath? FloorShadow()
    {
        var on = new bool[wide * high];
        foreach (var item in items)
        {
            var points = item.Patch.Points.Select(p => Screen(Floor(p))).ToArray();
            for (int t = 0; t < item.Patch.Triangles.Length; t += 3)
                Fill(points[item.Patch.Triangles[t]], points[item.Patch.Triangles[t + 1]], points[item.Patch.Triangles[t + 2]], Fine, wide, high, (at, _, _, _) => on[at] = true);
        }
        return new Tracer(wide, high, Fine, 1.5f).Around(at => on[at], new(0, 0, wide, high));
    }

    void Raster(int id, Item item)
    {
        var (points, normals) = (item.Patch.Points, item.Patch.Normals);
        for (int t = 0; t < item.Patch.Triangles.Length; t += 3)
        {
            var (i, j, k) = (item.Patch.Triangles[t], item.Patch.Triangles[t + 1], item.Patch.Triangles[t + 2]);
            int triangle = t / 3;
            // 裏を向いた面は見えない
            if (!item.Patch.Thin)
            {
                var face = Vector3.Cross(points[j] - points[i], points[k] - points[i]);
                if (face.Z + face.Y * down <= 0) continue;
            }
            Fill(item.Screen[i], item.Screen[j], item.Screen[k], Fine, wide, high, (at, a, b, c) =>
            {
                float near = a * item.Close[i] + b * item.Close[j] + c * item.Close[k];
                if (near <= close[at] + 1e-3f) return;
                (close[at], ids[at]) = (near, id);
                paint[at] = item.Patch.Paint?.Invoke(triangle, a, b, c) ?? default;
                world[at] = a * points[i] + b * points[j] + c * points[k];
                normal[at] = a * normals[i] + b * normals[j] + c * normals[k];
            });
        }
    }

    /// <summary>三角形の中の格子ごとに、3 つの角の重みを渡す</summary>
    public static void Fill(SKPoint p, SKPoint q, SKPoint r, float fine, int wide, int high, Action<int, float, float, float> each)
    {
        (p, q, r) = (new(p.X * fine - 0.5f, p.Y * fine - 0.5f), new(q.X * fine - 0.5f, q.Y * fine - 0.5f), new(r.X * fine - 0.5f, r.Y * fine - 0.5f));
        float area = (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        if (MathF.Abs(area) < 1e-6f) return;
        int left = Math.Max(0, (int)MathF.Ceiling(Math.Min(p.X, Math.Min(q.X, r.X)))), right = Math.Min(wide - 1, (int)MathF.Floor(Math.Max(p.X, Math.Max(q.X, r.X))));
        int top = Math.Max(0, (int)MathF.Ceiling(Math.Min(p.Y, Math.Min(q.Y, r.Y)))), bottom = Math.Min(high - 1, (int)MathF.Floor(Math.Max(p.Y, Math.Max(q.Y, r.Y))));
        const float Edge = -1e-4f;
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                float b = ((x - p.X) * (r.Y - p.Y) - (y - p.Y) * (r.X - p.X)) / area, c = ((q.X - p.X) * (y - p.Y) - (q.Y - p.Y) * (x - p.X)) / area, a = 1 - b - c;
                if (a >= Edge && b >= Edge && c >= Edge) each(y * wide + x, a, b, c);
            }
    }

    /// <summary>立体ごとの、見えている面と、全体の輪郭</summary>
    public (List<Piece> Pieces, SKPath Whole) Visible()
    {
        var shaded = Shaded();
        var (colorOf, coats) = Painted();
        var wobble = new Wobble((float)spec.Hand, spec.Seed);
        var tracer = new Tracer(wide, high, Fine, 0.5f + (float)spec.Hand * 0.6f);
        var boxes = new SKRectI[items.Count];
        for (int at = 0; at < ids.Length; at++)
            if (ids[at] >= 0)
            {
                var (x, y, id) = (at % wide, at / wide, ids[at]);
                boxes[id] = boxes[id].IsEmpty ? new(x, y, x + 1, y + 1) : SKRectI.Union(boxes[id], new(x, y, x + 1, y + 1));
            }
        var groups = owners.Select(o => o.Solid.Join).OfType<string>().Distinct().ToDictionary(name => name, name => (Func<int, bool>)(at => ids[at] >= 0 && owners[items[ids[at]].Piece].Solid.Join == name));
        var faces = items.Select((_, id) => id).AsParallel().AsOrdered().Select(id => boxes[id].IsEmpty ? null : FaceOf(id)).ToList();
        var pieces = owners.Select((owner, i) => new Piece(owner.Solid, owner.Seed, [.. items.Index().Where(x => x.Item.Piece == i && faces[x.Index] != null).Select(x => faces[x.Index]!)])).Where(p => p.Faces.Count > 0).ToList();
        var drawn = owners.Select(o => (o.Solid.Line ?? spec.Line) > 0).ToArray();
        var whole = tracer.Around(at => ids[at] >= 0 && drawn[items[ids[at]].Piece], new(0, 0, wide, high)) ?? new SKPath();
        return (pieces, wobble.Of(whole));

        Face? FaceOf(int id)
        {
            var (patch, solid) = (items[id].Patch, owners[items[id].Piece].Solid);
            if (tracer.Around(at => ids[at] == id, boxes[id]) is not { } shape) return null;
            var surface = ObjectPainter.MaterialOf(solid);
            // 塗る色と明るさの段の組に、番号を付ける。小さい番号を下に塗り、大きい番号を重ねる
            const int LevelCount = 3;
            var count = new SortedDictionary<int, int>();
            int Coat(int at) => coats[at] * LevelCount + shaded[at];
            for (int y = boxes[id].Top; y < boxes[id].Bottom; y++)
                for (int at = y * wide + boxes[id].Left; at < y * wide + boxes[id].Right; at++) if (ids[at] == id) count[Coat(at)] = count.GetValueOrDefault(Coat(at)) + 1;
            var usual = colorOf(id) is { Length: > 0 } own ? own : [patch.Color ?? Palette.Get(solid.Color)];
            SKColor ColorOf(int coat) => Levels(usual[Math.Min(coat / LevelCount, usual.Length - 1)], surface)[coat % LevelCount];
            int most = count.GroupBy(c => c.Key / LevelCount).MaxBy(g => g.Sum(c => c.Value))!.Key;
            // つなげた物では、となりの立体との境目ではなく、つなげた全体の縁に線を引く
            var joined = solid.Join is { } name ? groups[name] : null;
            var lines = tracer.Along(Steps(joined ?? (at => ids[at] == id), boxes[id]));
            if (joined != null && tracer.Around(joined, new(0, 0, wide, high)) is { } around) lines.Add(around);
            bool ownColor = patch.Color != null || patch.Paint != null;
            var ink = solid.Ink is { } inked && patch.Color == null ? Palette.Get(inked) : Tones.Ink(usual[Math.Min(most, usual.Length - 1)]);
            var tints = new List<(SKPath, SKColor)>();
            foreach (int coat in count.Keys.Skip(1))
                if (tracer.Around(at => ids[at] == id && Coat(at) >= coat, boxes[id]) is { } area) tints.Add((area, ColorOf(coat)));
            return new(patch.Name, wobble.Of(shape), ColorOf(count.Keys.First()), [], patch.Place is { } place ? p => Screen(place(p)) : null)
            {
                Tints = tints, Round = patch.Round, Upright = patch.Round, Finish = patch.Bare ? Surface.Plain : null, Edges = [.. lines.Select(wobble.Of)],
                Edge = joined != null ? new Edge(ink, 0, false) : ownColor ? new Edge(ink, 1, false) : null,
                Axis = patch.Axis is { } axis ? (Screen(axis.Root), Screen(axis.Tip)) : null,
                Relief = surface.Embossed && shape.TightBounds is { Width: > 20, Height: > 12 } ? patch.Relief : null,
                // 筒の光の筋は、光の側へ寄る
                Bright = shape.TightBounds is { Width: > 20, Height: > 12 } && patch.Bright != null ? patch.Bright : patch.Round && patch.Place != null ? [[light.X > 0 ? 0.64 : 0.36, 0.12], [light.X > 0 ? 0.64 : 0.36, 0.88]] : null,
            };
        }
    }

    static SKColor[] Levels(SKColor color, Surface surface) => surface.Ragged > 0 ? [color, Tones.Turned(color), surface.Shade(color)] : [color, Tones.Turned(color), Tones.Turned(Tones.Turned(color))];

    /// <summary>立体ごとに、モデルの細かい色を、少ない色にまとめる。まだらにならないように、まわりで多い色にそろえる</summary>
    /// <returns>面の番号から色の一覧を求める物と、画素ごとの色の番号</returns>
    (Func<int, SKColor[]> ColorOf, byte[] Coats) Painted()
    {
        var raw = new byte[ids.Length];
        var lists = new SKColor[owners.Count][];
        for (int piece = 0; piece < owners.Count; piece++)
        {
            lists[piece] = [];
            if (owners[piece].Solid.PaintRule is not { } rule) continue;
            int own = piece;
            int[] cells = [.. Enumerable.Range(0, ids.Length).Where(at => ids[at] >= 0 && items[ids[at]].Piece == own && paint[at].Alpha > 0)];
            if (cells.Length == 0) continue;
            var (colors, of) = rule.Choose([.. cells.Select(at => paint[at])]);
            lists[piece] = colors;
            Parallel.ForEach(cells, at => raw[at] = (byte)of(paint[at]));
        }
        if (lists.All(l => l.Length < 2)) return (id => lists[items[id].Piece], raw);
        var reaches = owners.Select(o => (int)((o.Solid.PaintRule?.Speck ?? 0) * Fine)).ToArray();
        var coats = (byte[])raw.Clone();
        Parallel.For(0, high, y =>
        {
            Span<int> votes = stackalloc int[256];
            for (int x = 0; x < wide; x++)
            {
                int at = y * wide + x;
                if (ids[at] < 0 || lists[items[ids[at]].Piece].Length < 2) continue;
                votes.Clear();
                // 広いほど、間を空けて数える
                int reach = reaches[items[ids[at]].Piece], skip = Math.Max(1, reach / 5);
                for (int j = Math.Max(0, y - reach); j <= Math.Min(high - 1, y + reach); j += skip)
                    for (int i = Math.Max(0, x - reach); i <= Math.Min(wide - 1, x + reach); i += skip)
                        if (ids[j * wide + i] == ids[at]) votes[raw[j * wide + i]]++;
                int best = raw[at];
                for (int k = 0; k < lists[items[ids[at]].Piece].Length; k++) if (votes[k] > votes[best]) best = k;
                coats[at] = (byte)best;
            }
        });
        return (id => lists[items[id].Piece], coats);
    }

    /// <summary>細かい凹凸のある面の向きを、まわりとならす</summary>
    void Calm()
    {
        const int Reach = (int)(1.6f * Fine);
        // 横と縦に分けて平均する
        foreach (int step in new[] { 1, wide })
        {
            var from = (Vector3[])normal.Clone();
            Parallel.For(0, ids.Length, at =>
            {
                if (ids[at] < 0 || !items[ids[at]].Patch.Scanned) return;
                var sum = Vector3.Zero;
                for (int k = -Reach; k <= Reach; k++)
                {
                    int to = at + k * step;
                    if (to >= 0 && to < ids.Length && ids[to] == ids[at]) sum += Patch.Unit(from[to]);
                }
                normal[at] = sum;
            });
        }
    }

    /// <summary>明るさの段（0 がいちばん明るい）</summary>
    byte[] Shaded()
    {
        if (items.Any(i => i.Patch.Scanned)) Calm();
        var dark = Shadows();
        var noise = new SmoothNoise(spec.Seed);
        var levels = new byte[ids.Length];
        Parallel.For(0, high, y =>
        {
            for (int at = y * wide; at < (y + 1) * wide; at++)
            {
                if (ids[at] < 0) continue;
                var (patch, solid) = (items[ids[at]].Patch, owners[items[ids[at]].Piece].Solid);
                float toward = Vector3.Dot(Patch.Unit(normal[at]), light);
                if (patch.Thin && normal[at].Z + normal[at].Y * down < 0) toward = -toward;
                // 布や岩は、影の境目が波打つ
                float ragged = ObjectPainter.MaterialOf(solid).Ragged;
                if (patch.Curved && ragged > 0) toward += ragged * 0.28f * noise.At(new((at % wide) / (float)Fine, y / (float)Fine), 5, 11);
                int level = toward > Lit ? 0 : toward > (patch.Curved ? Half : FlatHalf) ? 1 : 2;
                if (dark[at]) level = Math.Min(2, level + 1);
                levels[at] = (byte)level;
            }
        });
        return levels;
    }

    /// <summary>ほかの面に光をさえぎられている所</summary>
    bool[] Shadows()
    {
        // 光の来る向きから見た、いちばん手前の面までの近さ
        var (side, up) = (Vector3.Normalize(Vector3.Cross(Vector3.UnitY, light)), Vector3.Zero);
        up = Vector3.Cross(light, side);
        SKPoint Seen(Vector3 v) => new(Vector3.Dot(v, side), Vector3.Dot(v, up));
        var all = items.SelectMany(i => i.Patch.Points).Select(Seen).ToList();
        SKPoint origin = new(all.Min(p => p.X), all.Min(p => p.Y));
        const float Cells = 2;
        int w = (int)((all.Max(p => p.X) - origin.X) * Cells) + 2, h = (int)((all.Max(p => p.Y) - origin.Y) * Cells) + 2;
        var front = new float[w * h];
        Array.Fill(front, float.MinValue);
        foreach (var item in items)
        {
            if ((owners[item.Piece].Solid.Line ?? spec.Line) <= 0) continue;
            var points = item.Patch.Points;
            for (int t = 0; t < item.Patch.Triangles.Length; t += 3)
            {
                var (p, q, r) = (points[item.Patch.Triangles[t]], points[item.Patch.Triangles[t + 1]], points[item.Patch.Triangles[t + 2]]);
                var (a0, b0, c0) = (Vector3.Dot(p, light), Vector3.Dot(q, light), Vector3.Dot(r, light));
                Fill(Seen(p) - origin, Seen(q) - origin, Seen(r) - origin, Cells, w, h, (at, a, b, c) => front[at] = Math.Max(front[at], a * a0 + b * b0 + c * c0));
            }
        }
        var dark = new bool[ids.Length];
        Parallel.For(0, high, y =>
        {
            for (int at = y * wide; at < (y + 1) * wide; at++)
            {
                if (ids[at] < 0) continue;
                // 面から少し浮かせて調べる。自分の影が、まだらに付かない
                var p = world[at] + Patch.Unit(normal[at]) * Near;
                var seen = Seen(p) - origin;
                int cell = Math.Clamp((int)(seen.Y * Cells), 0, h - 1) * w + Math.Clamp((int)(seen.X * Cells), 0, w - 1);
                dark[at] = front[cell] > Vector3.Dot(p, light) + Near;
            }
        });
        return dark;
    }

    /// <summary>範囲の中で、奥行きが急に変わる所（曲がった管の重なりなど）と、1 つの立体の面の境目</summary>
    List<((int, int), (int, int))> Steps(Func<int, bool> inside, SKRectI box)
    {
        var steps = new List<((int, int), (int, int))>();
        for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++)
            {
                int at = y * wide + x;
                if (!inside(at)) continue;
                if (x + 1 < box.Right && inside(at + 1) && Parted(at, at + 1)) steps.Add(((x + 1, y), (x + 1, y + 1)));
                if (y + 1 < box.Bottom && inside(at + wide) && Parted(at, at + wide)) steps.Add(((x, y + 1), (x + 1, y + 1)));
            }
        return steps;

        bool Parted(int a, int b) => MathF.Abs(close[a] - close[b]) > Step || ids[a] != ids[b] && items[ids[a]].Piece == items[ids[b]].Piece;
    }
}
