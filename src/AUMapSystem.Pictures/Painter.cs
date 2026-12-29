using AUMapSystem.Imaging;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>指定（PictureSpec）を、ペンの線と面に直して描く</summary>
sealed class Painter
{
    /// <summary>外形線の太さ（画素）。手本のゲームの画像は、画像の大きさによらず 3 前後</summary>
    public const double UsualLine = 3;
    /// <summary>省略したときの揺らぎ。手本の小さいパネルと同じ、ほぼまっすぐな線</summary>
    const double UsualHand = 0.12;
    /// <summary>省略したときの、線 1 本ごとのずれ</summary>
    const double UsualSlip = 0.6;
    /// <summary>省略したときの、細部の量</summary>
    const double UsualDetail = 0.5;
    /// <summary>外形線をなぞり直して見せる揺らぎの下限（これより小さければ、まっすぐな 1 本のまま）</summary>
    const float RetraceHand = 0.25f;
    const int MaxSize = 1024, MaxDepth = 8;

    readonly PictureSpec spec;
    int depth;
    public Pen Pen { get; }

    Painter(PictureSpec spec, Pen pen) => (this.spec, Pen) = (spec, pen);

    /// <summary>描く。まわりの何も無い所は切り落とし、1 画素だけ空ける</summary>
    public static Rgba8Image Draw(PictureSpec spec) => Draw(spec, 1, out _);

    /// <param name="zoom">指定の 1 画素を、何画素で描くか</param>
    /// <param name="corner">画像の左上の、外形の左上からの位置（指定の画素）</param>
    public static Rgba8Image Draw(PictureSpec spec, int zoom, out SKPoint corner)
    {
        if (spec.Size is not [>= 6 and <= MaxSize and var w, >= 6 and <= MaxSize and var h]) throw new DrawException($"size は、横と縦の画素（6〜{MaxSize}）です");
        double tilt = spec.Tilt ?? 0.75, side = spec.Depth ?? 2, squash = spec.Squash ?? 0.6;
        Func<SKPoint, SKPoint> place = spec.View switch
        {
            null or "front" => p => p,
            // 右の壁は、右ほど手前（下）。左の壁は逆
            "right" => p => new((float)(squash * p.X), p.Y + (float)(tilt * squash * p.X)),
            "left" => p => new((float)(squash * p.X), p.Y + (float)(tilt * squash * (w - p.X))),
            var other => throw new DrawException($"view は front・left・right のどれかです: {other}"),
        };
        if (tilt is < 0 or > 3 || side is < 0 or > 40 || squash is < 0.1 or > 1) throw new DrawException("tilt は 0〜3、depth は 0〜40、squash は 0.1〜1 です");
        bool wall = spec.View is "left" or "right";
        using var pen = new Pen((int)Math.Ceiling(w), (int)Math.Ceiling(h + (wall ? tilt * squash * w : 0)), spec.Seed, place);
        var painter = new Painter(spec, pen);
        var body = new SKRect(0.25f, 0.25f, (float)w - 0.25f, (float)h - 0.25f);
        if (spec.Color == "none") painter.Bare(spec, body);
        else painter.Box(spec with { Type = "box" }, body, null, wall ? (spec.View == "right" ? side : -side) / squash : 0);
        using var bitmap = pen.Finish(Grade.Of(spec), zoom);
        return Crop(bitmap, zoom, out corner);
    }

    static Rgba8Image Crop(SKBitmap b, int zoom, out SKPoint corner)
    {
        int x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1;
        for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++)
                if (b.GetPixel(x, y).Alpha > 0) (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
        if (x1 < 0) { corner = default; return new(1, 1); }
        if (x0 == 0 || y0 == 0 || x1 == b.Width - 1 || y1 == b.Height - 1) throw new DrawException($"部品が、外形から {Pen.Margin} 画素より外にはみ出しています");
        corner = new((x0 - 1f) / zoom - Pen.Margin, (y0 - 1f) / zoom - Pen.Margin);
        var image = new Rgba8Image(x1 - x0 + 3, y1 - y0 + 3);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var c = b.GetPixel(x, y);
                int at = ((y - y0 + 1) * image.Width + x - x0 + 1) * 4;
                (image.Data[at], image.Data[at + 1], image.Data[at + 2], image.Data[at + 3]) = (c.Red, c.Green, c.Blue, c.Alpha);
            }
        return image;
    }

    // ---------------------------------------------------------------- 部品から使う

    public SKColor Color(string? name, SKColor usual) => name == null ? usual : Palette.Get(name);

    static (double X, double Y) Pair(double[]? value, double x, double y, string name) =>
        value switch { null => (x, y), [var a, var b] when double.IsFinite(a) && double.IsFinite(b) => (a, b), _ => throw new DrawException($"{name} は 2 つの数です") };

    public SKPoint Center(PartSpec s, Area a, double x, double y) { var (cx, cy) = Pair(s.At, x, y, "at"); return a.At(cx, cy); }

    /// <summary>部品の四角。位置も大きさも書いていなければ、空いている所いっぱい（gap は、まわりに空ける割合）</summary>
    public SKRect Place(PartSpec s, Area a, double x, double y, double w, double h, double gap = 0)
    {
        if (a.Slots.TryGetValue(s, out var slot))
        {
            float by = (float)Math.Clamp(Math.Min(slot.Width, slot.Height) * gap, 0.7, 3.5);
            return slot.Width > 3 * by && slot.Height > 3 * by ? new(slot.Left + by, slot.Top + by, slot.Right - by, slot.Bottom - by) : slot;
        }
        var c = Center(s, a, x, y);
        var (sw, sh) = Pair(s.Size, w, h, "size");
        if (sw <= 0 || sh <= 0) throw new DrawException("size は 0 より大きくしてください");
        float rx = (float)(sw * a.Rect.Width / 2), ry = (float)(sh * a.Rect.Height / 2);
        return new(c.X - rx, c.Y - ry, c.X + rx, c.Y + ry);
    }

    /// <summary>points か path を、area の割合から部品の座標にする</summary>
    public static SKPath PathOf(PartSpec s, Area a, bool closed) => PathOf(s, a.Rect, closed);

    static SKPath PathOf(PartSpec s, SKRect r, bool closed)
    {
        var path = new SKPath();
        if (s.Path != null)
        {
            using var parsed = SKPath.ParseSvgPathData(s.Path) ?? throw new DrawException($"SVG のパスとして読めません: {s.Path}");
            path.AddPath(parsed);
            path.Transform(SKMatrix.CreateScale(r.Width, r.Height).PostConcat(SKMatrix.CreateTranslation(r.Left, r.Top)));
            return path;
        }
        if (s.Points is not { Count: >= 2 } list || list.Any(p => p is not [_, _])) throw new DrawException("points（2 点以上の [x, y]）か path を書いてください");
        var at = list.Select(p => new SKPoint((float)(r.Left + p[0] * r.Width), (float)(r.Top + p[1] * r.Height))).ToArray();
        if (s.Smooth != true || at.Length < 3) { path.AddPoly(at, closed); return path; }
        // すべての点を通る曲線（Catmull-Rom）
        int n = at.Length;
        SKPoint P(int i) => closed ? at[(i % n + n) % n] : at[Math.Clamp(i, 0, n - 1)];
        path.MoveTo(at[0]);
        for (int i = 0; i < (closed ? n : n - 1); i++)
        {
            var (p0, p1, p2, p3) = (P(i - 1), P(i), P(i + 1), P(i + 2));
            path.CubicTo(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6, p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6, p2.X, p2.Y);
        }
        if (closed) path.Close();
        return path;
    }

    static SKPath ShapeOf(PartSpec s, SKRect r)
    {
        var path = new SKPath();
        float small = Math.Min(r.Width, r.Height);
        switch (s.Shape ?? (s.Points != null || s.Path != null ? "polygon" : "box"))
        {
            case "box": path.AddRoundRect(r, Math.Min(1.8f, small * 0.2f), Math.Min(1.8f, small * 0.2f)); break;
            case "rounded": path.AddRoundRect(r, small * 0.24f, small * 0.24f); break;
            case "oval": path.AddOval(r); break;
            case "polygon": path.Dispose(); return PathOf(s, r, true);
            case var other: throw new DrawException($"shape は box・rounded・oval・polygon のどれかです: {other}");
        }
        return path;
    }

    /// <summary>箱: 地の色 → 上の外形線の下にできる影 → 外形線 → 中の部品。thick は、手前の側面の厚み（横の壁。負なら左）</summary>
    public void Box(PartSpec s, SKRect r, Area? parent, double thick = 0)
    {
        using var shape = ShapeOf(s, r);
        var color = Color(s.Color, parent?.Base ?? Palette.Get("gray"));
        var ink = Color(s.LineColor, SKColors.Black);
        float line = (float)(s.Line ?? (parent == null ? UsualLine : Math.Clamp(Math.Min(r.Width, r.Height) * 0.12, 1.2, UsualLine)));
        using var edge = new SKPath();
        using (var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 2 * line, StrokeJoin = SKStrokeJoin.Miter }) if (line > 0) pen.GetFillPath(shape, edge);
        using var inner = line > 0 ? shape.Op(edge, SKPathOp.Difference) : new SKPath(shape);
        if (inner.IsEmpty) throw new DrawException("外形線が太すぎて、中が残りません");
        var area = Layout(s, new Area(inner, color, color.Tone(0.76)));
        WithHand(s, () =>
        {
            Children(s, area, behind: true);
            for (double d = 0.5; d <= Math.Abs(thick) + 0.25; d += 0.5)
            {
                using var side = new SKPath(shape);
                side.Transform(SKMatrix.CreateTranslation((float)(Math.Sign(thick) * d), 0));
                Pen.Fill(side, ink);
            }
            Pen.Fill(shape, line > 0 ? ink : color);
            if (line > 0 && Pen.Hand >= RetraceHand) Pen.Retrace(shape, ink, line * 0.3f);
            using var lit = new SKPath(inner);
            lit.Transform(SKMatrix.CreateTranslation(0, 1));
            Pen.Fill(inner, line > 0 ? color.Tone(0.5) : color);
            Pen.Inside(inner, () => Pen.Fill(lit, color));
            if (line > 0) Details.Face(Pen, inner);
            if (line > 0 && Pen.Hand >= RetraceHand) Pen.Retrace(inner, ink, line * 0.25f);
            Children(s, area, behind: false);
        });
    }

    /// <summary>外形を描かず、中の部品だけを描く（color が none）</summary>
    void Bare(PictureSpec s, SKRect r)
    {
        using var shape = ShapeOf(s, r);
        var area = Layout(s, new Area(shape, Palette.Get("gray"), Palette.Get("gray").Tone(0.76)));
        WithHand(s, () => { Children(s, area, true); Children(s, area, false); });
    }

    public void Symbol(PartSpec s, Area a)
    {
        var name = s.Symbol ?? throw new DrawException("symbol に、記号の名前を書いてください");
        IReadOnlyList<SymbolMark> marks = spec.Symbols?.GetValueOrDefault(name) is { } own ? own : Symbols.All.TryGetValue(name, out var found) ? found
            : throw new DrawException($"知らない部品か記号です: {name}（部品: {string.Join("・", Parts.All.Keys)}、記号: {string.Join("・", Symbols.All.Keys)}）");
        var r = Place(s, a, 0.5, 0.5, 0.8, 0.8, 0.09);
        // 図案のまわりの空きを除いて、置く所いっぱいに広げる
        var box = Bounds(marks);
        float scale = Math.Min(r.Width / box.Width, r.Height / box.Height);
        var to = SKMatrix.CreateScale(scale, scale).PostConcat(SKMatrix.CreateTranslation(r.MidX - box.MidX * scale, r.MidY - box.MidY * scale));
        var color = Color(s.Color, a.Mark);
        foreach (var m in marks)
        {
            using var path = SKPath.ParseSvgPathData(m.Path) ?? throw new DrawException($"SVG のパスとして読めません: {m.Path}");
            path.Transform(to);
            var tone = (m.Color == null ? color : Palette.Get(m.Color)).Tone(m.Tone ?? 1);
            // 小さい記号でも、線が 1 画素より細くなって消えないようにする
            if (m.Width is { } width) Pen.Stroke(path, tone, (float)(s.Width ?? Math.Max(width * scale, 1.25)), (float)(s.Taper ?? 0));
            else { Pen.Loosen(path); Pen.Fill(path, tone); }
        }
    }

    /// <summary>線の太さも含めた、図案の大きさ</summary>
    static SKRect Bounds(IReadOnlyList<SymbolMark> marks)
    {
        var all = SKRect.Empty;
        foreach (var m in marks)
        {
            using var path = SKPath.ParseSvgPathData(m.Path) ?? throw new DrawException($"SVG のパスとして読めません: {m.Path}");
            var b = path.TightBounds;
            b.Inflate((float)(m.Width ?? 0) / 2, (float)(m.Width ?? 0) / 2);
            all = all.IsEmpty ? b : SKRect.Union(all, b);
        }
        return all.Width > 0 && all.Height > 0 ? all : throw new DrawException("記号に、大きさのある線か面がありません");
    }

    /// <summary>
    /// 位置も大きさも書いていない部品を、空いている所いっぱいに並べる。
    /// 帯・ランプ・取っ手の分を除いた残りを、部品の広さ（PartKind.Weight）で分ける。横長なら左右に、縦長なら上下に
    /// </summary>
    static Area Layout(PartSpec s, Area a)
    {
        var free = (s.Parts ?? []).Where(p => p is { At: null, Size: null } && p.Behind != true).Select(p => (Part: p, Type: TypeOf(p))).ToList();
        var r = a.Rect;
        foreach (var (p, _) in free.Where(f => f.Type == "band"))
            if (p.Side == "bottom") r.Bottom -= (float)(p.Amount ?? Parts.UsualBand) * a.Rect.Height; else r.Top += (float)(p.Amount ?? Parts.UsualBand) * a.Rect.Height;
        var main = free.Where(f => Parts.All.TryGetValue(f.Type, out var k) && k.Weight > 0).ToList();
        if (free.Any(f => f.Type == "lamps") && main.Any(m => m.Type != "symbol")) r.Bottom -= Parts.LampSize(a.Rect) * 0.7f;
        if (free.Any(f => f.Type == "handle")) r.Right -= a.Rect.Width * 0.13f;
        if (free.Any(f => f.Type == "screws") && main.Any(m => m.Type != "symbol")) { float side = Math.Clamp(Math.Min(a.Rect.Width, a.Rect.Height) * 0.1f, 1.8f, 4) + 1; r.Left += side; r.Right -= side; }
        var slots = new Dictionary<PartSpec, SKRect>(ReferenceEqualityComparer.Instance);
        if (r.Width <= 1 || r.Height <= 1) return a;
        double all = main.Sum(m => Parts.All[m.Type].Weight), at = 0;
        foreach (var (p, type) in main)
        {
            float from = (float)(at / all), to = (float)((at += Parts.All[type].Weight) / all);
            slots[p] = r.Width >= r.Height ? new(r.Left + from * r.Width, r.Top, r.Left + to * r.Width, r.Bottom) : new(r.Left, r.Top + from * r.Height, r.Right, r.Top + to * r.Height);
        }
        return a with { Slots = slots };
    }

    static string TypeOf(PartSpec p) => p.Type ?? (p.Symbol != null ? "symbol" : "box");

    public void Children(PartSpec s, Area area)
    {
        area = Layout(s, area);
        Children(s, area, true);
        Children(s, area, false);
    }

    void Children(PartSpec s, Area area, bool behind)
    {
        if (depth >= MaxDepth) throw new DrawException($"部品の入れ子は {MaxDepth} 段までです");
        depth++;
        foreach (var p in s.Parts ?? [])
        {
            if ((p.Behind ?? false) != behind) continue;
            var type = TypeOf(p);
            var kind = Parts.All.TryGetValue(type, out var k) ? k : throw new DrawException($"知らない部品です: {type}（{string.Join("・", Parts.All.Keys)}）");
            WithHand(p, () => kind.Draw(this, p, area));
        }
        depth--;
    }

    /// <summary>部品の揺らぎ・ずれ・細部の量で描く（書いていなければ、親と同じ）</summary>
    void WithHand(PartSpec s, Action draw)
    {
        var (before, slip, fine) = (Pen.Hand, Pen.Slip, Pen.Fine);
        if (s.Hand is < 0 or > 1 || s.Slip is < 0 or > 1 || s.Detail is < 0 or > 1) throw new DrawException("hand・slip・detail は 0〜1 です");
        Pen.Fine = (float)(s.Detail ?? (s is PictureSpec ? UsualDetail : fine));
        Pen.Slip = (float)(s.Slip ?? (s is PictureSpec ? UsualSlip : slip));
        Pen.Hand = (float)(s.Hand ?? (s is PictureSpec ? UsualHand : before));
        draw();
        (Pen.Hand, Pen.Slip, Pen.Fine) = (before, slip, fine);
    }
}
