using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>手描きの筆跡。太さも間隔もそろわない線・走り書き・点を描く。1 つの形に 1 つ作り、同じ種なら同じ筆跡になる</summary>
sealed class Brush(SKCanvas canvas, int seed, Side light, Side shine, float amount)
{
    readonly Random random = new(seed);

    public Side Light => light;
    /// <summary>つやの付く側。1 つの画像の中では、どの形も同じ</summary>
    public Side Shine => shine;
    /// <summary>描き込みの量（0〜1）</summary>
    public float Amount => amount;

    public float Any(float from, float to) => from + (to - from) * random.NextSingle();
    public bool Chance(float share) => random.NextSingle() < share;
    /// <summary>量に合わせた個数。usual は、量が 0.5 のときの数</summary>
    public int Count(float usual) => (int)MathF.Round(usual * 2 * amount * Any(0.75f, 1.25f));

    public void Fill(SKPath path, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawPath(path, paint);
    }

    /// <summary>部品の縁の線。太さは変わらない</summary>
    public void Outline(SKPath path, float width, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round };
        canvas.DrawPath(path, paint);
    }

    /// <summary>角のある小さな点</summary>
    public void Blot(SKPoint at, float size, SKColor color)
    {
        using var ink = new SKPath();
        Nib(ink, [at, new(at.X + size * Any(-0.15f, 0.15f), at.Y + size * Any(-0.15f, 0.15f))], size);
        Fill(ink, color);
    }

    /// <summary>縫い目</summary>
    public void Stitch(SKPath along, float width, SKColor color)
    {
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var way in Way.Of(along))
            for (float at = width; at < way.Length - width; at += width * Any(2.8f, 4))
                Nib(ink, [way.At(at, width * Any(-0.4f, 0.4f)), way.At(at + width * Any(1.1f, 1.9f), width * Any(-0.4f, 0.4f))], width);
        Fill(ink, color);
    }

    /// <summary>光の筆跡。細いペンを左右に振りながら進め、途中で離す。大きな塊・点・短い線が、不ぞろいに並ぶ</summary>
    public void Scribble(SKPath along, float width, SKColor color)
    {
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var way in Way.Of(along))
        {
            float at = 0, pen = Math.Max(1.1f, width * 0.5f);
            for (int i = 0; at < way.Length; i++)
            {
                float left = way.Length - at;
                // 最初の塊がいちばん大きく、後ろほど小さい
                float length = i == 0 ? way.Length * Any(0.24f, 0.38f) : Chance(0.4f) ? pen * Any(0.5f, 1) : way.Length * Any(0.1f, 0.26f);
                length = Math.Min(length, left);
                float tip = pen * Any(0.7f, 1.2f), sway = Math.Max(0, width - tip) / 2 * (i == 0 ? 1.25f : Any(0.6f, 1.1f));
                Zigzag(ink, way, at, at + length, sway, tip);
                at += length + Math.Max(pen * 1.3f, way.Length * Any(0.04f, 0.11f));
            }
        }
        Fill(ink, color);
    }

    void Zigzag(SKPath ink, Way way, float from, float to, float sway, float pen)
    {
        var points = new List<SKPoint>();
        float side = Chance(0.5f) ? 1 : -1;
        for (float at = from; at <= to; at += pen * Any(0.55f, 1.25f))
        {
            points.Add(way.At(at, side * sway * Any(0.35f, 1)));
            if (Chance(0.75f)) side = -side;
        }
        Nib(ink, points, pen);
    }

    /// <summary>長い光の筋。太さが途中で変わり、先で切れて短い線と点になる（金属の筒・つるつるの面）</summary>
    public void Streak(SKPath along, float width, SKColor color)
    {
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var way in Way.Of(along))
        {
            float[] shares = [Any(0.34f, 0.5f), Any(0.16f, 0.26f), Any(0.03f, 0.06f), Any(0.04f, 0.09f)];
            float at = 0;
            foreach (float share in shares)
            {
                if (share < 0.1f)
                {
                    Nib(ink, [way.At(at, Any(-0.2f, 0.2f) * width), way.At(at + way.Length * share, Any(-0.2f, 0.2f) * width)], width * Any(0.6f, 0.85f));
                    at += way.Length * (share + Any(0.04f, 0.08f));
                    continue;
                }
                float to = Math.Min(way.Length, at + way.Length * share);
                if (to <= at) break;
                Rough(ink, way, at, to, width * Any(0.75f, 1.05f));
                at = to + way.Length * Any(0.04f, 0.1f);
            }
        }
        Fill(ink, color);
    }

    /// <summary>擦れた跡。短い線が、とぎれながら 1〜2 列に並ぶ</summary>
    public void Scuff(SKPath along, float width, SKColor color)
    {
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var way in Way.Of(along))
            for (float at = 0; at < way.Length;)
            {
                float to = Math.Min(way.Length, at + Any(1.5f, 6) * width), shift = Any(-1.4f, 1.4f) * width;
                Nib(ink, [way.At(at, shift), way.At((at + to) / 2, shift + Any(-0.7f, 0.7f) * width), way.At(to, shift + Any(-0.5f, 0.5f) * width)], width * Any(0.8f, 1.15f));
                if (Chance(0.35f)) Nib(ink, [way.At(at, shift + 2.2f * width), way.At(at + Any(1, 2.5f) * width, shift + 2.4f * width)], width * 0.9f);
                at = to + Any(0.8f, 3) * width;
            }
        Fill(ink, color);
    }

    /// <summary>雪や氷のきらめき。白い粒が、2〜4 つずつ固まる</summary>
    public void Sparkle(SKPath along, float size, SKColor color)
    {
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var way in Way.Of(along))
            for (float at = 0; at < way.Length; at += size * Any(3.5f, 7))
                for (int i = random.Next(1, 4); i > 0; i--, at += size * Any(0.8f, 1.5f))
                {
                    var p = way.At(at, size * Any(-1.4f, 1.4f));
                    Nib(ink, [p, new(p.X + size * Any(-0.2f, 0.5f), p.Y + size * Any(0, 0.6f))], size * Any(0.8f, 1.1f));
                }
        Fill(ink, color);
    }

    /// <summary>細く入って細く抜ける線（しわ・木目・割れ目）</summary>
    public void Crease(SKPath along, float width, SKColor color)
    {
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var way in Way.Of(along)) Taper(ink, way, 0, way.Length, width);
        Fill(ink, color);
    }

    /// <summary>くぼみや傷。同じ向きの短い筆跡が、いくつかずつ固まる</summary>
    public void Nicks(SKRect area, int count, float size, SKColor color)
    {
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        float lean = Any(0.35f, 0.7f) * (Chance(0.5f) ? 1 : -1);
        while (count > 0)
        {
            SKPoint at = new(Any(area.Left, area.Right), Any(area.Top, area.Bottom));
            for (int i = Math.Min(count, Chance(0.4f) ? 2 : 1); i > 0; i--, count--)
            {
                float length = Chance(0.45f) ? size * 0.4f : size * Any(1, 2.4f);
                Nib(ink, [at, new(at.X + lean * length, at.Y + length)], size * Any(0.7f, 1));
                at = new(at.X + size * Any(2, 5), at.Y + size * Any(-2, 3.5f));
            }
        }
        Fill(ink, color);
    }

    /// <summary>横に広いペンで引いた筋。端は斜めに切れ、縁に段がある</summary>
    void Rough(SKPath ink, Way way, float from, float to, float width)
    {
        List<SKPoint> left = [], right = [];
        float a = width * Any(0.25f, 0.4f), b = width * Any(0.4f, 0.55f);
        left.Add(way.At(from + width * Any(0.2f, 0.9f), -a));
        right.Add(way.At(from, b));
        for (float at = from + width; at < to - width; at += width * Any(0.5f, 1.8f))
        {
            // 片方の縁だけが、段になって出入りする
            if (Chance(0.4f)) { left.Add(way.At(at, -a)); a = width * Any(0.15f, 0.5f); }
            else if (Chance(0.4f)) { right.Add(way.At(at, b)); b = width * Any(0.2f, 0.5f); }
            left.Add(way.At(at + 0.5f, -a));
            right.Add(way.At(at + 0.5f, b));
        }
        left.Add(way.At(to, -a * 0.5f));
        right.Add(way.At(to - width * Any(0.2f, 0.9f), b * 0.6f));
        ink.AddPoly([.. left, .. Enumerable.Reverse(right)], true);
    }

    /// <summary>1 つずつ置いた点。丸ではなく、短く斜めに引いた跡</summary>
    public void Specks(IEnumerable<SKPoint> points, float size, SKColor color)
    {
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        float lean = Any(0.3f, 0.7f);
        foreach (var at in points)
        {
            float length = size * Any(0.3f, 1.3f);
            Nib(ink, [new(at.X - lean * length / 2, at.Y - length / 2), new(at.X + lean * length / 2, at.Y + length / 2)], size * Any(0.75f, 1));
        }
        Fill(ink, color);
    }

    /// <summary>書いたとおりの線を、角ばったペン先でなぞる</summary>
    public void Trace(SKPath along, float width, SKColor color)
    {
        using var ink = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var (points, _) in Curve.Lines(along)) Nib(ink, points, width);
        Fill(ink, color);
    }

    /// <summary>先が細くなる筆。太さは、途中でも揺れる</summary>
    void Taper(SKPath ink, Way way, float from, float to, float width)
    {
        int n = Math.Max(4, (int)((to - from) / 1.2f));
        float full = Any(0.3f, 0.6f);
        SKPoint[] left = new SKPoint[n + 1], right = new SKPoint[n + 1];
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n, near = t < full ? t / full : (1 - t) / (1 - full);
            float half = width / 2 * (0.3f + 0.7f * MathF.Sqrt(near)) * Any(0.82f, 1.12f);
            (left[i], right[i]) = (way.At(from + (to - from) * t, -half), way.At(from + (to - from) * t, half));
        }
        ink.AddPoly([.. left, .. right.Reverse()], true);
    }

    /// <summary>角ばったペン先でなぞる。丸いペンと違い、縁と端に角が残る</summary>
    static void Nib(SKPath ink, IReadOnlyList<SKPoint> points, float width)
    {
        float r = width / 2;
        SKPoint[] tip = [new(-r, -0.55f * r), new(0.45f * r, -r), new(r, 0.5f * r), new(-0.5f * r, r)];
        for (int i = 0; i < points.Count; i++)
        {
            var (a, b) = (points[Math.Max(i - 1, 0)], points[i]);
            ink.AddPoly(Hull([.. tip.Select(t => a + t), .. tip.Select(t => b + t)]), true);
        }
    }

    static SKPoint[] Hull(SKPoint[] points)
    {
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        SKPoint[] Half(IEnumerable<SKPoint> from)
        {
            var chain = new List<SKPoint>();
            foreach (var p in from)
            {
                while (chain.Count > 1 && Cross(chain[^2], chain[^1], p) <= 0) chain.RemoveAt(chain.Count - 1);
                chain.Add(p);
            }
            return [.. chain.SkipLast(1)];
        }
        return [.. Half(sorted), .. Half(sorted.Reverse())];
        static float Cross(SKPoint o, SKPoint a, SKPoint b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
    }
}

/// <summary>線の上の位置を、始まりからの長さと、横へのずれで求める</summary>
sealed class Way
{
    readonly SKPoint[] points;
    readonly float step;
    public float Length { get; }

    Way(SKPoint[] points)
    {
        this.points = points;
        Length = points.Zip(points.Skip(1), SKPoint.Distance).Sum();
        step = Length / (points.Length - 1);
    }

    public static IEnumerable<Way> Of(SKPath path) => Curve.Lines(path).Select(line => new Way(line.Points));

    public SKPoint At(float along, float aside)
    {
        float at = Math.Clamp(along / step, 0, points.Length - 1.001f);
        int i = (int)at;
        var (a, b) = (points[i], points[i + 1]);
        float l = Math.Max(SKPoint.Distance(a, b), 1e-5f), t = at - i;
        return new(a.X + (b.X - a.X) * t - (b.Y - a.Y) / l * aside, a.Y + (b.Y - a.Y) * t + (b.X - a.X) / l * aside);
    }
}
