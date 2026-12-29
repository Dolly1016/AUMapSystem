using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>部品を描く場所: 親の内側の形と、地の色、記号の色</summary>
sealed record Area(SKPath Shape, SKColor Base, SKColor Mark)
{
    /// <summary>位置も大きさも書いていない部品の置き場所（Painter.Layout）</summary>
    public IReadOnlyDictionary<PartSpec, SKRect> Slots { get; init; } = new Dictionary<PartSpec, SKRect>();
    public SKRect Rect { get; } = Shape.TightBounds;
    public SKPoint At(double x, double y) => new((float)(Rect.Left + x * Rect.Width), (float)(Rect.Top + y * Rect.Height));
}

/// <summary>部品。どれも、何も書かなければ手本（ゲームのコンソール）と同じ割合になる</summary>
/// <param name="Description">一覧に出す説明</param>
/// <param name="Weight">空いている所を分けるときの広さ（0 なら、分け合わずに決まった所に置く）</param>
sealed record PartKind(string Description, Action<Painter, PartSpec, Area> Draw, double Weight = 0);

static class Parts
{
    public static readonly IReadOnlyDictionary<string, PartKind> All = new Dictionary<string, PartKind>
    {
        ["box"] = new("外形線のある箱（shape・color・line・parts）。中に部品を入れられる", (p, s, a) => p.Box(s, p.Place(s, a, 0.5, 0.5, 0.5, 0.5, 0.04), a), 1),
        ["screen"] = new("画面（symbol か parts）", Screen, 1.3),
        ["glass"] = new("斜めに光が映るガラス", Glass, 1),
        ["symbol"] = new("記号（symbol）。記号の名前だけでも書ける", (p, s, a) => p.Symbol(s, a), 1),
        ["screws"] = new("四隅のねじ", Screws),
        ["lamps"] = new("小さい明かりの並び（colors・side）", Lamps),
        ["buttons"] = new("丸いボタンの並び（colors）", Buttons, 0.6),
        ["keypad"] = new("小さいキーの並び（count: 横, 縦）", Keypad, 1),
        ["slats"] = new("通気口の横の板（count: 枚数）", Slats, 1),
        ["lines"] = new("文字に見える短い線（count: 行数）", TextLines, 1),
        ["handle"] = new("取っ手", Handle),
        ["hinges"] = new("左の端の蝶番", Hinges),
        ["gauge"] = new("針の付いた丸い計器（amount: 針の向き 0〜1）", Gauge, 1),
        ["lever"] = new("溝とレバー（amount: 0 が上、1 が下）", Lever, 0.5),
        ["band"] = new("端の帯（side: top・bottom、amount: 高さ）", Band),
        ["frame"] = new("内側の枠（parts）", Frame, 1),
        ["seam"] = new("継ぎ目の線（points の 2 点。書かなければ、at の高さの横線）", (p, s, a) =>
        {
            var y = p.Center(s, a, 0.5, 0.5).Y;
            var (from, to) = s.Points is [[var x0, var y0], [var x1, var y1]] ? (a.At(x0, y0), a.At(x1, y1)) : (new SKPoint(a.Rect.Left, y), new SKPoint(a.Rect.Right, y));
            p.Pen.Inside(a.Shape, () => Details.Seam(p.Pen, from, to, p.Color(s.Color, a.Base.Tone(0.45)), (float)(s.Width ?? 1.1)));
        }),
        ["scratches"] = new("傷（count: 数）", (p, s, a) => p.Pen.Inside(a.Shape, () => Details.Scratches(p.Pen, a.Rect, s.Count is [> 0 and var n, ..] ? n : 4, s.Color is { } c ? Palette.Get(c) : null))),
        ["shade"] = new("端の影（side・amount）", (p, s, a) => Edge(p, s, a, new SKColor(0, 0, 0, 62), "bottom", 0.22)),
        ["shine"] = new("端の光（side・amount）", (p, s, a) => Edge(p, s, a, new SKColor(255, 255, 255, 80), "top", 0.12)),
        ["stroke"] = new("線（points か path、width・taper・smooth）", (p, s, a) =>
        {
            using var path = Painter.PathOf(s, a, false);
            p.Pen.Stroke(path, p.Color(s.Color, SKColors.Black), (float)(s.Width ?? 2), (float)(s.Taper ?? 0.25));
        }),
        ["fill"] = new("面（points か path、line・smooth）", (p, s, a) =>
        {
            using var path = Painter.PathOf(s, a, true);
            p.Pen.Fill(path, p.Color(s.Color, a.Mark));
            if (s.Line is > 0 and var line) p.Pen.Stroke(path, p.Color(s.LineColor, SKColors.Black), (float)line);
        }),
    };

    static SKPath RectPath(SKRect r, float radius = 0) { var p = new SKPath(); p.AddRoundRect(r, radius, radius); return p; }
    static SKPath Circle(SKPoint c, float r) { var p = new SKPath(); p.AddCircle(c.X, c.Y, r); return p; }
    static SKPath Segment(SKPoint a, SKPoint b) { var p = new SKPath(); p.MoveTo(a); p.LineTo(b); return p; }
    static SKRect Inset(SKRect r, float by) => new(r.Left + by, r.Top + by, r.Right - by, r.Bottom - by);

    /// <summary>画面: 暗い枠（小さい画像で約 1 画素）と、紫がかった黒</summary>
    static void Screen(Painter p, PartSpec s, Area a)
    {
        var r = p.Place(s, a, 0.5, 0.47, 0.76, 0.76, 0.05);
        float bezel = Math.Clamp(r.Height * 0.075f, 1, 3);
        using var outer = RectPath(r, bezel);
        using var inner = RectPath(Inset(r, bezel), bezel * 0.5f);
        Details.Bezel(p.Pen, outer, bezel);
        p.Pen.Fill(outer, new SKColor(0x31, 0x34, 0x33));
        p.Pen.Fill(inner, p.Color(s.Color, Palette.Get("screen")));
        var area = new Area(inner, p.Color(s.Color, Palette.Get("screen")), Palette.Get("lavender"));
        if (s.Symbol != null) p.Children(new() { Parts = [new() { Type = "symbol", Symbol = s.Symbol }, .. s.Parts ?? []] }, area);
        else p.Children(s, area);
        Details.Glare(p.Pen, inner);
    }

    static void Glass(Painter p, PartSpec s, Area a)
    {
        var r = p.Place(s, a, 0.5, 0.5, 0.8, 0.78, 0.05);
        var color = p.Color(s.Color, Palette.Get("glass"));
        using var path = RectPath(r, 1);
        p.Pen.Fill(path, color);
        p.Pen.Inside(path, () =>
        {
            foreach (var (from, to) in new[] { (0.24f, 0.5f), (0.58f, 0.66f) })
            {
                using var stripe = new SKPath();
                float slant = r.Width * 0.24f, x0 = r.Left + r.Width * from, x1 = r.Left + r.Width * to;
                stripe.AddPoly([new(x0 + slant, r.Top), new(x1 + slant, r.Top), new(x1 - slant, r.Bottom), new(x0 - slant, r.Bottom)], true);
                p.Pen.Fill(stripe, color.Tone(1.55));
            }
        });
        using var edge = RectPath(r, 1);
        p.Pen.Stroke(edge, SKColors.Black, 1.2f);
        p.Children(s, new Area(path, color, color.Tone(1.7)));
    }

    static void Screws(Painter p, PartSpec s, Area a)
    {
        float size = (float)Math.Clamp(Math.Min(a.Rect.Width, a.Rect.Height) * 0.1, 1.8, 4), away = size * 0.5f + 0.9f;
        var color = p.Color(s.Color, a.Base.Tone(0.62));
        foreach (var x in new[] { a.Rect.Left + away, a.Rect.Right - away })
            foreach (var y in new[] { a.Rect.Top + away, a.Rect.Bottom - away })
            {
                using var dot = RectPath(new SKRect(x - size / 2, y - size / 2, x + size / 2, y + size / 2), size * 0.3f);
                p.Pen.Fill(dot, color);
                if (p.Pen.Fine > 0) Details.Rim(p.Pen, dot, 0, -size * 0.3f, new SKColor(0, 0, 0, (byte)(150 * p.Pen.Fine)));
            }
    }

    /// <summary>ランプの大きさ。位置を書かないときは、下の細い帯にちょうど入る</summary>
    public static float LampSize(SKRect r) => Math.Clamp(r.Height * 0.075f, 2, 5);

    static void Lamps(Painter p, PartSpec s, Area a)
    {
        var colors = s.Colors ?? [s.Color ?? "red"];
        float d = s.Size is { } z ? (float)z[0] * a.Rect.Width : LampSize(a.Rect), pitch = d * 1.55f;
        var c = p.Center(s, a, 0, 0);
        float x = c.X - (colors.Count - 1) / 2f * pitch, y = c.Y;
        if (s.At == null)
        {
            float edge = d * 0.95f + 0.8f;
            x = s.Side == "left" ? a.Rect.Left + edge : a.Rect.Right - edge - (colors.Count - 1) * pitch;
            y = a.Rect.Bottom - d * 0.5f - 0.6f;
        }
        foreach (var color in colors.Select(Palette.Get))
        {
            // 横に平たい丸。大きさも高さも、少しずつ違う
            float loose = p.Pen.Slip, rx = d * 0.62f * (1 + (p.Pen.Random.NextSingle() - 0.4f) * 0.5f * loose), ry = d * 0.5f * (1 + (p.Pen.Random.NextSingle() - 0.5f) * 0.3f * loose), up = p.Pen.Random.NextSingle() * 0.5f * loose;
            using var dim = new SKPath();
            using var core = new SKPath();
            dim.AddOval(new SKRect(x - rx - 0.35f, y - ry - up - 0.35f, x + rx + 0.35f, y + ry - up + 0.35f));
            core.AddOval(new SKRect(x - rx, y - ry - up, x + rx, y + ry - up));
            p.Pen.Fill(dim, color.Tone(0.55).WithAlpha(150));
            p.Pen.Fill(core, color);
            x += pitch;
        }
    }

    static void Buttons(Painter p, PartSpec s, Area a)
    {
        var colors = s.Colors ?? [s.Color ?? "red"];
        var r = p.Place(s, a, 0.5, 0.75, 0.9, 0.3, 0.04);
        // 余らないように、縦か横のどちらかいっぱいの大きさにする
        float d = s.Size is { } z ? (float)z[0] * a.Rect.Width : Math.Min(r.Height, r.Width / (1 + (colors.Count - 1) * 1.15f));
        var c = s.At == null ? new SKPoint(r.MidX, r.MidY) : p.Center(s, a, 0, 0);
        foreach (var (at, color) in colors.Select((x, i) => (new SKPoint(c.X + (i - (colors.Count - 1) / 2f) * d * 1.15f, c.Y), Palette.Get(x))))
        {
            using var rim = Circle(at, d / 2);
            using var face = Circle(at, d / 2 - Line(d));
            using var light = Circle(new(at.X - d * 0.12f, at.Y - d * 0.14f), d * 0.1f);
            p.Pen.Fill(rim, SKColors.Black);
            p.Pen.Fill(face, color.Tone(0.85));
            if (p.Pen.Fine > 0) Details.Rim(p.Pen, face, -d * 0.05f, -d * 0.16f, new SKColor(0, 0, 0, (byte)(130 * p.Pen.Fine)));
            p.Pen.Fill(light, color.Tone(1.5));
        }
    }

    /// <summary>小さい部品の外形線の太さ</summary>
    static float Line(float size) => Math.Clamp(size * 0.13f, 1, 2.6f);

    static void Keypad(Painter p, PartSpec s, Area a)
    {
        var (nx, ny) = s.Count is [var x, ..] ? (x, s.Count.ElementAtOrDefault(1) is > 0 and var y ? y : x) : (3, 3);
        var r = p.Place(s, a, 0.5, 0.56, 0.74, 0.72, 0.035);
        float w = r.Width / nx, h = r.Height / ny, cell = Math.Min(w, h) * 0.7f;
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                float cx = r.Left + (i + 0.5f) * w, cy = r.Top + (j + 0.5f) * h;
                using var key = Key(p.Pen, new(cx, cy), cell);
                var color = s.Colors is { Count: > 0 } c ? Palette.Get(c[(j * nx + i) % c.Count]) : p.Color(s.Color, a.Mark.Tone(0.76));
                p.Pen.Fill(key, color.Tone(1 + (p.Pen.Random.NextSingle() * 2 - 1) * 0.16 * p.Pen.Slip));
                if (cell >= 5 && p.Pen.Fine > 0) Details.Rim(p.Pen, key, 0, -cell * 0.18f, new SKColor(0, 0, 0, (byte)(110 * p.Pen.Fine)));
            }
    }

    /// <summary>キー 1 つ。ずれ（slip）があれば、位置・大きさ・角の位置と丸みが 1 つずつ違う</summary>
    static SKPath Key(Pen pen, SKPoint at, float cell)
    {
        float slip = pen.Slip, half = cell / 2;
        if (slip == 0) return RectPath(new SKRect(at.X - half, at.Y - half, at.X + half, at.Y + half), cell * 0.25f);
        float Any() => (pen.Random.NextSingle() * 2 - 1) * slip;
        // 小さいキーでも見分けられるように、少なくとも 0.6 画素はずらす
        float move = Math.Max(cell * 0.13f, 0.6f), corner = Math.Max(cell * 0.2f, 0.7f);
        at.Offset(Any() * move, Any() * move);
        float w = half * (1 + Any() * 0.18f), h = half * (1 + Any() * 0.18f);
        SKPoint[] c = [new(at.X - w, at.Y - h), new(at.X + w, at.Y - h), new(at.X + w, at.Y + h), new(at.X - w, at.Y + h)];
        for (int i = 0; i < 4; i++) c[i].Offset(Any() * corner, Any() * corner);
        var path = new SKPath();
        for (int i = 0; i < 4; i++)
        {
            // 角ごとに、違う大きさで切り落とす
            float cut = 0.22f + 0.16f * Any();
            SKPoint now = c[i], before = c[(i + 3) % 4], after = c[(i + 1) % 4];
            SKPoint On(SKPoint to) => new(now.X + (to.X - now.X) * cut, now.Y + (to.Y - now.Y) * cut);
            if (i == 0) path.MoveTo(On(before)); else path.LineTo(On(before));
            path.QuadTo(now, On(after));
        }
        path.Close();
        return path;
    }

    static void Slats(Painter p, PartSpec s, Area a)
    {
        var r = p.Place(s, a, 0.5, 0.5, 0.86, 0.86, 0.045);
        int n = s.Count is [> 0 and var c, ..] ? c : Math.Max(2, (int)Math.Round(r.Height / 4));
        for (int i = 0; i < n; i++)
        {
            float y = r.Top + (i + 0.5f) * r.Height / n, width = r.Height / n * 0.52f;
            using var slat = Segment(new(r.Left + width / 2, y), new(r.Right - width / 2, y));
            if (p.Pen.Fine > 0)
            {
                using var lit = Segment(new(r.Left + width, y + width * 0.6f), new(r.Right - width, y + width * 0.6f));
                p.Pen.Stroke(lit, a.Base.Tone(1 + 0.5 * p.Pen.Fine), 0.9f, 0.1f);
            }
            p.Pen.Stroke(slat, p.Color(s.Color, a.Base.Tone(0.6)), width, (float)(s.Taper ?? 0.06));
        }
    }

    /// <summary>文字に見える線。行の始まりも終わりもそろえず、線ごとに高さと太さを変える</summary>
    static void TextLines(Painter p, PartSpec s, Area a)
    {
        var r = p.Place(s, a, 0.5, 0.5, 0.7, 0.6, 0.06);
        int n = s.Count is [> 0 and var c, ..] ? c : Math.Max(2, (int)Math.Round(r.Height / 4));
        float pitch = r.Height / n, width = (float)(s.Width ?? Math.Clamp(pitch * 0.62, 1.2, 4)), slip = p.Pen.Slip;
        float Next(float from, float to) => from + (to - from) * p.Pen.Random.NextSingle();
        for (int i = 0; i < n; i++)
        {
            float y = r.Top + (i + 0.5f) * pitch, end = r.Right - Next(0, r.Width * 0.18f * slip), x = r.Left + Next(0, r.Width * 0.3f * slip);
            for (bool wide = p.Pen.Random.Next(2) == 0; x < end - width * 0.6f; wide = !wide)
            {
                float to = Math.Min(x + r.Width * (wide ? Next(0.4f, 0.62f) : Next(0.14f, 0.28f)), end), high = y + Next(-0.25f, 0.25f) * pitch * slip;
                if (end - to < width) to = end;   // 行の終わりに、点のような余りを作らない
                using var word = Segment(new(x, high), new(to, high));
                p.Pen.Stroke(word, p.Color(s.Color, a.Mark), width * (1 + Next(-0.2f, 0.2f) * slip));
                x = to + width * 0.75f;
            }
        }
    }

    static void Handle(Painter p, PartSpec s, Area a)
    {
        var r = p.Place(s, a, 0.93, 0.55, 0.11, 0.27);
        using var outer = RectPath(r, 1.2f);
        float line = Line(Math.Min(r.Width, r.Height) * 2);
        using var inner = RectPath(Inset(r, line), 0.6f);
        p.Pen.Fill(outer, new SKColor(0x18, 0x1B, 0x1E));
        p.Pen.Fill(inner, p.Color(s.Color, new SKColor(0x3C, 0x43, 0x45)));
        if (p.Pen.Fine <= 0) return;
        using var groove = Segment(new(r.MidX + r.Width * 0.08f, r.Top + r.Height * 0.22f), new(r.MidX + r.Width * 0.08f, r.Bottom - r.Height * 0.22f));
        p.Pen.Stroke(groove, new SKColor(0x10, 0x12, 0x14), Math.Max(r.Width * 0.2f, 1));
    }

    static void Hinges(Painter p, PartSpec s, Area a)
    {
        float h = Math.Max(a.Rect.Height * 0.06f, 2);
        foreach (var y in new[] { 0.14, 0.88 })
        {
            var at = a.At(0, y);
            using var hinge = RectPath(new SKRect(at.X - 0.5f, at.Y - h / 2, at.X + h * 0.7f, at.Y + h / 2), 0.4f);
            p.Pen.Fill(hinge, p.Color(s.Color, a.Base.Tone(0.28)));
        }
    }

    static void Gauge(Painter p, PartSpec s, Area a)
    {
        var box = p.Place(s, a, 0.5, 0.5, 0.6, 0.6, 0.04);
        float r = Math.Min(box.Width, box.Height) / 2;
        var c = new SKPoint(box.MidX, box.MidY);
        using var rim = Circle(c, r);
        using var face = Circle(c, r - Line(2 * r));
        p.Pen.Fill(rim, SKColors.Black);
        p.Pen.Fill(face, p.Color(s.Color, new SKColor(0xD6, 0xDA, 0xD6)));
        if (p.Pen.Fine > 0)
        {
            // ガラスの下の文字盤: 上に枠の影、右下に薄い影
            Details.Rim(p.Pen, face, r * 0.04f, r * 0.13f, new SKColor(0, 0, 0, (byte)(120 * p.Pen.Fine)));
            Details.Rim(p.Pen, face, -r * 0.08f, -r * 0.1f, new SKColor(0, 0, 0, (byte)(60 * p.Pen.Fine)));
        }
        SKPoint On(double t, float k) { double angle = Math.PI * (1.17 - 1.34 * t); return new(c.X + (float)Math.Cos(angle) * r * k, c.Y - (float)Math.Sin(angle) * r * k); }
        foreach (var t in new[] { 0, 0.25, 0.5, 0.75, 1 })
        {
            using var tick = Segment(On(t, 0.56f), On(t, 0.7f));
            p.Pen.Stroke(tick, new SKColor(0x60, 0x66, 0x68), Math.Max(r * 0.08f, 0.8f));
        }
        using var needle = Segment(c, On(Math.Clamp(s.Amount ?? 0.7, 0, 1), 0.62f));
        p.Pen.Stroke(needle, Palette.Get(s.Colors is [var first, ..] ? first : "red").Tone(0.85), Math.Max(r * 0.16f, 1.1f));
    }

    static void Lever(Painter p, PartSpec s, Area a)
    {
        var r = p.Place(s, a, 0.5, 0.5, 0.2, 0.7, 0.05);
        if (r.Width > r.Height * 0.34f) r = new(r.MidX - r.Height * 0.17f, r.Top, r.MidX + r.Height * 0.17f, r.Bottom);
        using var slot = RectPath(r, r.Width * 0.4f);
        p.Pen.Fill(slot, new SKColor(0x1A, 0x1C, 0x20));
        float y = r.Top + r.Width / 2 + (float)Math.Clamp(s.Amount ?? 0.2, 0, 1) * (r.Height - r.Width), half = r.Width * 1.05f, tall = r.Width * 0.62f;
        using var arm = Segment(new(r.MidX, r.MidY), new(r.MidX, y));
        p.Pen.Stroke(arm, Palette.Get("steel"), r.Width * 0.45f);
        using var grip = RectPath(new SKRect(r.MidX - half, y - tall, r.MidX + half, y + tall), tall * 0.6f);
        using var face = RectPath(Inset(new SKRect(r.MidX - half, y - tall, r.MidX + half, y + tall), Line(half * 2)), tall * 0.4f);
        p.Pen.Fill(grip, SKColors.Black);
        p.Pen.Fill(face, p.Color(s.Color, Palette.Get("red").Tone(0.8)));
    }

    /// <summary>帯の高さの既定（親の高さに対する割合）</summary>
    public const double UsualBand = 0.2;

    static void Band(Painter p, PartSpec s, Area a)
    {
        float h = (float)(s.Amount ?? UsualBand) * a.Rect.Height;
        bool bottom = s.Side == "bottom";
        var r = bottom ? new SKRect(a.Rect.Left, a.Rect.Bottom - h, a.Rect.Right, a.Rect.Bottom) : new SKRect(a.Rect.Left, a.Rect.Top, a.Rect.Right, a.Rect.Top + h);
        float y = bottom ? r.Top : r.Bottom;
        p.Pen.Inside(a.Shape, () =>
        {
            using var band = RectPath(r);
            using var line = Segment(new(r.Left - 2, y), new(r.Right + 2, y));
            p.Pen.Fill(band, p.Color(s.Color, a.Base.Tone(0.68)));
            p.Pen.Stroke(line, p.Color(s.LineColor, a.Base.Tone(0.22)), (float)(s.Line ?? Math.Clamp(a.Rect.Height * 0.045, 1, 2.4)));
        });
    }

    static void Frame(Painter p, PartSpec s, Area a)
    {
        var r = p.Place(s, a, 0.5, 0.5, 0.9, 0.86, 0.06);
        using var path = RectPath(r, 0.8f);
        p.Pen.Fill(path, p.Color(s.Color, a.Base.Tone(1.04)));
        p.Pen.Stroke(path, p.Color(s.LineColor, a.Base.Tone(0.62)), (float)(s.Line ?? 1.2));
        if (p.Pen.Fine > 0) Details.Scratches(p.Pen, r, (int)(r.Width * r.Height * p.Pen.Fine / 500));
        p.Children(s, new Area(path, p.Color(s.Color, a.Base.Tone(1.04)), a.Mark));
    }

    /// <summary>端の影・光: 親の形から、同じ形をずらした物を引いた残り（曲がった形でも、縁に沿う）</summary>
    static void Edge(Painter p, PartSpec s, Area a, SKColor color, string side, double amount)
    {
        double k = s.Amount ?? amount;
        var (dx, dy) = (s.Side ?? side) switch
        {
            "top" => (0d, k * a.Rect.Height), "bottom" => (0, -k * a.Rect.Height), "left" => (k * a.Rect.Width, 0), "right" => (-k * a.Rect.Width, 0),
            var other => throw new DrawException($"side は top・bottom・left・right のどれかです: {other}"),
        };
        using var moved = new SKPath(a.Shape);
        moved.Transform(SKMatrix.CreateTranslation((float)dx, (float)dy));
        using var rest = a.Shape.Op(moved, SKPathOp.Difference);
        p.Pen.Fill(rest, s.Color is { } c ? Palette.Get(c).WithAlpha(color.Alpha) : color);
    }
}
