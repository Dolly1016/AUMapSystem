using AUMapSystem.Core;
using AUMapSystem.Draw;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using SkiaSharp;

namespace AUMapSystem.Drawing;

/// <summary>塗り方（色・色の移り変わり・シェーダ）</summary>
public sealed class ScriptPaint(SKShader shader) { internal SKShader Shader { get; } = shader; }

/// <summary>スクリプトの描く道具（draw(g, input) の g）。座標はマップの単位で、上が +y</summary>
public sealed class ScriptCanvas : IDisposable
{
    readonly SKSurface surface;
    SKCanvas cv;   // 立つ部品を描く間だけ、別の面に替わる
    readonly double x0, y0, scale;
    readonly int width, height;
    readonly Func<string, byte[]?> read;
    readonly string lineColor;
    readonly double lineWidth;
    readonly Func<string?, double, double, double, Rgba8Image>? patterns;
    readonly Dictionary<string, SKImage> images = new();
    ScriptDepth? depth;

    /// <param name="lineColor">壁の輪郭線の色（outline の既定）</param>
    /// <param name="patterns">パターンの画像（名前・長さ・高さ・1 単位の画素から）</param>
    internal ScriptCanvas(double x0, double y0, double x1, double y1, double scale, Func<string, byte[]?> read, string lineColor = "#000000", double lineWidth = 0.03, Func<string?, double, double, double, Rgba8Image>? patterns = null)
    {
        (this.x0, this.y0, this.scale, this.read, this.lineColor, this.lineWidth, this.patterns) = (x0, y0, scale, read, lineColor, lineWidth, patterns);
        (width, height) = (Math.Max(1, (int)Math.Ceiling((x1 - x0) * scale - 1e-6)), Math.Max(1, (int)Math.Ceiling((y1 - y0) * scale - 1e-6)));
        surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul)) ?? throw new InvalidOperationException($"{width}×{height}");
        cv = surface.Canvas;
        cv.Clear();
        cv.SetMatrix(new SKMatrix((float)scale, 0, (float)(-x0 * scale), 0, (float)-scale, (float)(height + y0 * scale), 0, 0, 1));
    }

    public void Dispose() { depth?.Dispose(); foreach (var i in images.Values) i.Dispose(); surface.Dispose(); }

    internal Rgba8Image Image()
    {
        Flush();
        var im = new Rgba8Image(width, height);
        using var shot = surface.Snapshot();
        unsafe { fixed (byte* p = im.Data) shot.ReadPixels(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul), (IntPtr)p, width * 4, 0, 0); }
        return im;
    }

    // ---------------------------------------------------------------- 前後

    /// <summary>
    /// 地面の点 at に立つ部品（支柱など）を描く。thickness は部品の太さ。
    /// stand と along で描いた部品どうしは、描いた順ではなく、立つ場所が手前の物が前になる。同じ場所（太さの範囲）なら、後に描いた物が前。
    /// options で変えられる: order（大きい物が、場所に関係なく前。書かなければ 0）、shift（この長さだけ手前に立つとみなす。負なら奥）。
    /// stand も along も使わなければ、描いた順のまま
    /// </summary>
    public void stand(ScriptPoint at, double thickness, Action body, ObjectInstance? options = null) => Piece(body, thickness, options, (_, _) => at.y);

    /// <summary>線に沿う部品（手すり・板など）を描く。地面からの高さ low〜high にある。前後は stand と同じ決まりで、場所ごとに決まる</summary>
    public void along(ScriptLine line, double low, double high, Action body, ObjectInstance? options = null)
    {
        int n = Math.Clamp((int)Math.Ceiling(line.length / ScriptDepth.Step), 1, 5000);
        var p = Enumerable.Range(0, n + 1).Select(i => line.At(line.length * i / n)).Select(q => (q.X, q.Y)).ToArray();
        Piece(body, 0, options, (x, y) =>
        {
            double best = double.MaxValue, ground = 0;
            foreach (var (qx, qy) in p)
            {
                double dx = x - qx, lift = y - qy, dy = lift - Math.Clamp(lift, low, high), d = dx * dx + dy * dy;
                if (d < best - 1e-9 || d < best + 1e-9 && qy < ground) (best, ground) = (d, qy);
            }
            return ground;
        });
    }

    void Piece(Action body, double thickness, ObjectInstance? options, Func<double, double, double> ground)
    {
        if (depth is { Drawing: true }) throw new InvalidOperationException("stand / along");
        double Option(string name)
        {
            var v = options?.Get(name) ?? JsValue.Undefined;
            return v.IsUndefined() ? 0 : v.IsNumber() && double.IsFinite(v.AsNumber()) ? v.AsNumber() : throw new ArgumentException($"{name}: {v}");
        }
        foreach (var key in options?.GetOwnPropertyKeys() ?? [])
            if (key.ToString() is not ("order" or "shift")) throw new ArgumentException($"options: {key}");
        double order = Option("order"), shift = Option("shift");
        depth ??= new ScriptDepth(width, height);
        var main = cv;
        cv = depth.Begin(main.TotalMatrix);
        try { body(); }
        finally { cv = main; }
        depth.End(thickness, order, (px, py) => ground(x0 + (px + 0.5) / scale, y0 + (height - py - 0.5) / scale) - shift);
    }

    /// <summary>ここまでの部品を、前後を決めた 1 枚として重ねる（部品でない物を描く前と、最後）</summary>
    void Flush()
    {
        if (depth is not { Drawing: false, Any: true }) return;
        cv.Save(); cv.ResetMatrix();
        depth.DrawTo(cv);
        cv.Restore();
    }

    // ---------------------------------------------------------------- 形

    /// <summary>空の形。move・line・quad・close を続けて呼んで作る</summary>
    public ScriptPath path() => new();
    /// <summary>左下が (x, y) の四角。radius は角の丸み</summary>
    public ScriptPath rect(double x, double y, double w, double h, double radius = 0)
    {
        var p = new SKPath();
        if (w > 0 && h > 0) p.AddRoundRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)), (float)Math.Min(radius, Math.Min(w, h) / 2), (float)Math.Min(radius, Math.Min(w, h) / 2));
        return new(p);
    }
    /// <summary>(x, y) を中心とする楕円。rx・ry は半径</summary>
    public ScriptPath ellipse(double x, double y, double rx, double ry) { var p = new SKPath(); p.AddOval(new SKRect((float)(x - rx), (float)(y - ry), (float)(x + rx), (float)(y + ry))); return new(p); }

    /// <summary>長さを、size に一番近い大きさで等しく分ける。{count, size}</summary>
    public ScriptFit fit(double length, double size) => ScriptFit.Of(length, size);

    // ---------------------------------------------------------------- 色

    internal static SKColor Color(string s) => MapColor.TryParse(s, out var c) ? new SKColor(Byte(c[0]), Byte(c[1]), Byte(c[2]), Byte(c[3])) : throw new ArgumentException($"color: {s}");
    static byte Byte(float v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);
    static string Hex(SKColor c) => c.Alpha == 255 ? $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}" : $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}{c.Alpha:X2}";

    /// <summary>2 つの色を混ぜる（t = 0 なら a、1 なら b）</summary>
    public string mix(string a, string b, double t)
    {
        var (p, q) = (Color(a), Color(b));
        byte M(byte x, byte y) => (byte)Math.Round(x + (y - x) * Math.Clamp(t, 0, 1));
        return Hex(new SKColor(M(p.Red, q.Red), M(p.Green, q.Green), M(p.Blue, q.Blue), M(p.Alpha, q.Alpha)));
    }
    /// <summary>色 c に不透明度 a（0〜1）を付けた色</summary>
    public string alpha(string c, double a) => Hex(Color(c).WithAlpha((byte)Math.Round(Math.Clamp(a, 0, 1) * 255)));

    /// <summary>(x0, y0) から (x1, y1) へ、色が等しい間隔で移り変わる塗り</summary>
    public ScriptPaint gradient(double ax, double ay, double bx, double by, string[] colors) =>
        new(SKShader.CreateLinearGradient(new((float)ax, (float)ay), new((float)bx, (float)by), colors.Select(Color).ToArray(), SKShaderTileMode.Clamp));

    /// <summary>シェーダ（SkSL。half4 main(float2 p)）。p はマップの単位（strip の中では、x = 線に沿う長さ、y = 線の中心からの幅）。uniforms の色は half4 / float4、数は float、配列は float2〜4 になる</summary>
    public ScriptPaint shader(string source, ObjectInstance? uniforms = null)
    {
        var effect = SKRuntimeEffect.CreateShader(source, out var errors) ?? throw new JavaScriptException($"SkSL: {errors.Trim()}");
        var u = new SKRuntimeEffectUniforms(effect);
        foreach (var name in effect.Uniforms)
        {
            var v = uniforms?.Get(name) ?? JsValue.Undefined;
            if (v.IsNumber()) u[name] = (float)v.AsNumber();
            else if (v.IsString()) { var c = Color(v.AsString()); u[name] = new[] { c.Red / 255f, c.Green / 255f, c.Blue / 255f, c.Alpha / 255f }; }
            else if (v.IsArray()) u[name] = v.AsArray().Select(x => (float)x.AsNumber()).ToArray();
            else throw new JavaScriptException($"SkSL: uniform {name}");
        }
        return new(effect.ToShader(u));
    }

    static SKPaint Paint(JsValue v)
    {
        var p = new SKPaint { IsAntialias = true };
        if (v.ToObject() is ScriptPaint s) p.Shader = s.Shader; else p.Color = Color(v.AsString());
        return p;
    }

    // ---------------------------------------------------------------- 描く

    /// <summary>形を塗る。paint は、色か、gradient・shader・texture・pattern の塗り</summary>
    public void fill(ScriptPath path, JsValue paint) { Flush(); using var p = Paint(paint); cv.DrawPath(path.P, p); }

    /// <summary>形の中を、塗ってある色と置き替える（透き通る色でも、下の色と混ざらない）</summary>
    public void replace(ScriptPath path, JsValue paint) { Flush(); using var p = Paint(paint); p.BlendMode = SKBlendMode.Src; cv.DrawPath(path.P, p); }

    internal void Fill(ScriptPath path, ScriptPaint paint) { Flush(); using var p = new SKPaint { IsAntialias = true, Shader = paint.Shader }; cv.DrawPath(path.P, p); }

    /// <summary>(x, y) を中心に、左回りに 90 度回して描く</summary>
    internal void Turned(double x, double y, Action body) { Flush(); cv.Save(); cv.RotateDegrees(90, (float)x, (float)y); try { body(); } finally { cv.Restore(); } }

    /// <summary>形（配列なら、合わせて 1 つの形）を塗り、その外側だけに縁の線を付ける。重なる部品の間に、余計な線が入らない</summary>
    public ScriptPath draw(JsValue shapes, JsValue paint, string? outline = null, double lineWidth = 0)
    {
        Flush();
        ScriptPath all;
        if (shapes.IsArray())
        {
            using var b = new SKPath.OpBuilder();
            foreach (var x in shapes.AsArray()) b.Add(((ScriptPath)x.ToObject()!).P, SKPathOp.Union);
            var r = new SKPath(); b.Resolve(r); all = new(r);
        }
        else all = (ScriptPath)shapes.ToObject()!;
        if (outline != null && lineWidth > 0)
        {
            using var l = new SKPaint { IsAntialias = true, Color = Color(outline), Style = SKPaintStyle.StrokeAndFill, StrokeWidth = (float)lineWidth * 2, StrokeJoin = SKStrokeJoin.Round };
            cv.DrawPath(all.P, l);
        }
        fill(all, paint);
        return all;
    }

    /// <summary>
    /// 輪郭線を引く。書かなければ、壁の輪郭線と同じ色と太さ（線は形の縁の真ん中を通るので、壁の線とずれずにつながる）。
    /// options: color（色）、width（太さ）、hide（この形の中には引かない）
    /// </summary>
    public void outline(ScriptPath path, ObjectInstance? options = null)
    {
        Options(options, "color", "width", "hide");
        Outline(path, Text(options, "color"), Number(options, "width"), options?.Get("hide").ToObject() as ScriptPath);
    }

    // 線と形の引き算は、パスの演算ではなく切り抜きでする（パスの演算は、曲線が接する所で失敗することがある）
    internal void Outline(ScriptPath path, string? color, double? width, ScriptPath? hide, ScriptPath? within = null)
    {
        Flush();
        cv.Save();
        if (hide != null) cv.ClipPath(hide.P, SKClipOperation.Difference, true);
        if (within != null) cv.ClipPath(within.P, SKClipOperation.Intersect, true);
        using var p = Line(width ?? lineWidth, Color(color ?? lineColor));
        cv.DrawPath(path.P, p);
        cv.Restore();
    }

    static SKPaint Line(double width, SKColor color) =>
        new() { IsAntialias = true, Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = (float)width, StrokeCap = SKStrokeCap.Butt, StrokeJoin = SKStrokeJoin.Miter, StrokeMiter = 8 };

    static void Options(ObjectInstance? options, params string[] known)
    {
        foreach (var key in options?.GetOwnPropertyKeys() ?? [])
            if (!known.Contains(key.ToString())) throw new ArgumentException($"options: {key}");
    }
    static double? Number(ObjectInstance? o, string key) => o?.Get(key) is { } v && !v.IsUndefined() && !v.IsNull() ? v.IsNumber() ? v.AsNumber() : throw new ArgumentException($"{key}: {v}") : null;
    static string? Text(ObjectInstance? o, string key) => o?.Get(key) is { } v && !v.IsUndefined() && !v.IsNull() ? v.IsString() ? v.AsString() : throw new ArgumentException($"{key}: {v}") : null;

    /// <summary>壁の上面とつながる形（柱の頭など）を塗る。壁とつながる所の線は消し、残りの縁に線を引く。wall が無ければ、縁のすべてに引く</summary>
    public void join(ScriptPath shape, ScriptPath? wall, JsValue paint, string? outline = null, double? lineWidth = null) { using var p = Paint(paint); Join(shape, wall, p, outline ?? lineColor, lineWidth ?? this.lineWidth); }

    internal void Join(ScriptPath shape, ScriptPath? wall, string color, string outline, double lineWidth) { using var p = new SKPaint { IsAntialias = true, Color = Color(color) }; Join(shape, wall, p, outline, lineWidth); }

    void Join(ScriptPath shape, ScriptPath? wall, SKPaint paint, string outline, double lineWidth)
    {
        Flush();
        cv.DrawPath(shape.P, paint);
        if (wall != null)
        {
            // 柱の体の縁が、壁の上面に残らないように、壁の縁の線を除いた上面を塗り直す
            cv.Save();
            cv.ClipPath(wall.P, SKClipOperation.Intersect, true);
            using var border = wall.stroke(lineWidth, "butt", "miter").P;
            cv.ClipPath(border, SKClipOperation.Difference, true);
            using var over = paint.Clone();
            (over.Style, over.StrokeWidth, over.StrokeJoin) = (SKPaintStyle.Stroke, (float)(lineWidth * 1.5), SKStrokeJoin.Miter);
            cv.DrawPath(shape.P, over);
            cv.Restore();
        }
        Outline(shape, outline, lineWidth, wall);
    }

    /// <summary>形の中だけに描く</summary>
    public void clip(ScriptPath path, Action body) { Flush(); cv.Save(); cv.ClipPath(path.P, SKClipOperation.Intersect, true); try { body(); } finally { cv.Restore(); } }

    /// <summary>線に沿った帯。塗りの座標は x = 線に沿う長さ、y = 帯の中心からの幅（上が +）になるので、模様が線に沿って曲がる</summary>
    public void strip(ScriptLine line, double lift, double width, JsValue paint, double? from = null, double? to = null, double radius = 0)
    {
        Flush();
        var pts = line.Points(from ?? 0, to ?? line.length, radius);
        var pos = new List<SKPoint>(); var uv = new List<SKPoint>();
        double s = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            (double X, double Y) Dir(int k) { double dx = pts[k + 1].X - pts[k].X, dy = pts[k + 1].Y - pts[k].Y, l = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy)); return (dx / l, dy / l); }
            var a = Dir(Math.Max(0, i - 1)); var b = Dir(Math.Min(pts.Count - 2, i));
            double nx = -(a.Y + b.Y), ny = a.X + b.X, nl = Math.Max(1e-6, Math.Sqrt(nx * nx + ny * ny)), h = width / 2 / Math.Max(0.4, (nx * -b.Y + ny * b.X) / nl);
            if (i > 0) s += Math.Sqrt(Math.Pow(pts[i].X - pts[i - 1].X, 2) + Math.Pow(pts[i].Y - pts[i - 1].Y, 2));
            pos.Add(new((float)(pts[i].X + nx / nl * h), (float)(pts[i].Y + lift + ny / nl * h))); uv.Add(new((float)s, (float)(width / 2)));
            pos.Add(new((float)(pts[i].X - nx / nl * h), (float)(pts[i].Y + lift - ny / nl * h))); uv.Add(new((float)s, (float)(-width / 2)));
        }
        using var p = Paint(paint);
        using var mesh = SKVertices.CreateCopy(SKVertexMode.TriangleStrip, pos.ToArray(), uv.ToArray(), null);
        cv.DrawVertices(mesh, SKBlendMode.Modulate, p);
    }

    // ---------------------------------------------------------------- 画像とパターン

    SKImage Picture(string file) => images.TryGetValue(file, out var im) ? im : images[file] = SKImage.FromEncodedData(read(file) ?? throw new ArgumentException($"image: {file}")) ?? throw new ArgumentException($"image: {file}");

    /// <summary>画像の大きさ（画素）</summary>
    public ScriptSize size(string file) => new(Picture(file).Width, Picture(file).Height);

    /// <summary>画像を、幅 width（マップの単位）で、左下の (x, y) から横にも縦にも繰り返す塗り。height を書かなければ、縦横の比のまま。strip・panel に使えば、画像が線に沿って曲がる</summary>
    public ScriptPaint texture(string file, double width, double? height = null, double x = 0, double y = 0)
    {
        var im = Picture(file);
        return Texture(im, width, height ?? width * im.Height / im.Width, x, y);
    }

    static ScriptPaint Texture(SKImage im, double w, double h, double x, double y)
    {
        if (!(w > 0) || !(h > 0)) throw new ArgumentException($"texture: {w} × {h}");
        var to = new SKMatrix((float)(w / im.Width), 0, (float)x, 0, (float)(-h / im.Height), (float)(y + h), 0, 0, 1);
        return new(im.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), to));
    }

    /// <summary>
    /// 壁のパターンの塗り。reference は、パターンのプロパティの値（null なら、この部品が付く壁のパターン）。
    /// 長さ length・高さ height の壁面 1 枚として、左下の (x, y) から並べる（panel に使うなら 0, 0 のまま）
    /// </summary>
    public ScriptPaint pattern(string? reference, double length, double height, double x = 0, double y = 0)
    {
        if (patterns == null) throw new ArgumentException("pattern");
        if (!(length > 0) || !(height > 0) || length * height * scale * scale > 4e7) throw new ArgumentException($"pattern: {length} × {height}");
        var key = $"pattern|{reference}|{length:R}|{height:R}";
        if (!images.TryGetValue(key, out var im)) images[key] = im = Image(patterns(reference, length, height, scale));
        return Texture(im, im.Width / scale, im.Height / scale, x, y);
    }

    /// <summary>パターンの画像（1 単位の画素から作る）を、左下をそろえた塗りにする</summary>
    internal ScriptPaint Material(Func<double, Rgba8Image> draw)
    {
        if (!images.TryGetValue("material", out var im)) images["material"] = im = Image(draw(scale));
        return Texture(im, im.Width / scale, im.Height / scale, 0, 0);
    }

    static SKImage Image(Rgba8Image i) => SKImage.FromPixelCopy(new SKImageInfo(i.Width, i.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul), i.Data, i.Width * 4);

    /// <summary>
    /// 縁を伸ばさずに、画像を x・y・w・h いっぱいに描く。edges は、伸ばさない縁の幅（画像の画素。[左, 下, 右, 上]）。
    /// ppu は、縁を描くときの、1 単位の画素
    /// </summary>
    public void slice(string file, double x, double y, double w, double h, double[] edges, double ppu = 100)
    {
        if (edges is not [var l, var b, var r, var t]) throw new ArgumentException("slice: [left, bottom, right, top]");
        Flush();
        var im = Picture(file);
        double fit = Math.Min(1, Math.Min(w * ppu / Math.Max(l + r, 1e-6), h * ppu / Math.Max(b + t, 1e-6)));   // 縁だけで大きさを超えるなら、縁を縮める
        double[] sx = [0, l, im.Width - r, im.Width], sy = [0, t, im.Height - b, im.Height];
        double[] dx = [x, x + l * fit / ppu, x + w - r * fit / ppu, x + w], dy = [y + h, y + h - t * fit / ppu, y + b * fit / ppu, y];
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                if (sx[i + 1] <= sx[i] || sy[j + 1] <= sy[j] || dx[i + 1] <= dx[i] || dy[j] <= dy[j + 1]) continue;
                cv.Save();
                cv.Translate((float)dx[i], (float)dy[j]); cv.Scale(1, -1);
                cv.DrawImage(im, new SKRect((float)sx[i], (float)sy[j], (float)sx[i + 1], (float)sy[j + 1]), new SKRect(0, 0, (float)(dx[i + 1] - dx[i]), (float)(dy[j] - dy[j + 1])), sampling);
                cv.Restore();
            }
    }

    /// <summary>線に沿って立つ板の、高さ low〜high を塗る。塗りの座標は x = 線に沿う長さ、y = 地面からの高さなので、画像とパターンが線に沿って曲がる（柱の丸い面など）</summary>
    public void panel(ScriptLine line, double low, double high, JsValue paint) { using var p = Paint(paint); Panel(line, low, high, p); }

    internal void Panel(ScriptLine line, double low, double high, ScriptPaint paint) { using var p = new SKPaint { IsAntialias = true, Shader = paint.Shader }; Panel(line, low, high, p); }

    void Panel(ScriptLine line, double low, double high, SKPaint p)
    {
        Flush();
        var pos = new List<SKPoint>(); var uv = new List<SKPoint>();
        foreach (var (x, y, s) in line.Vertices())
        {
            pos.Add(new((float)x, (float)(y + low))); uv.Add(new((float)s, (float)low));
            pos.Add(new((float)x, (float)(y + high))); uv.Add(new((float)s, (float)high));
        }
        using var mesh = SKVertices.CreateCopy(SKVertexMode.TriangleStrip, pos.ToArray(), uv.ToArray(), null);
        cv.DrawVertices(mesh, SKBlendMode.Modulate, p);
    }

    /// <summary>
    /// Among Us の画像に合わせた描き方（aumap-draw と同じ物）で、形を塗る。縁の影・傷・線の揺らぎが付き、parts に、ねじ・画面・通気口などの部品を置ける。
    /// spec は、aumap-draw の画像の指定と同じ書き方（size は書かない。形の大きさになる）。文字列なら、部品 1 つだけを描く。
    /// color が "none" なら、面と外形線は描かず、部品だけを描く。line は外形線の太さ（画素。100 画素で 1 単位）
    /// </summary>
    public void sketch(ScriptPath shape, JsValue spec)
    {
        const double Ppu = 100;
        const int Zoom = 2;
        var b = shape.P.TightBounds;
        double w = Math.Max(b.Width * Ppu, 6), h = Math.Max(b.Height * Ppu, 6);
        try
        {
            PictureSpec s;
            if (spec.IsString()) s = new PictureSpec { Size = [w, h], Color = "none", Parts = [PictureSpec.Short(spec.AsString())] };
            else
            {
                var o = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Plain(spec)))!.AsObject();
                if (o.ContainsKey("size")) throw new ArgumentException("sketch: size");
                o["size"] = new System.Text.Json.Nodes.JsonArray(w, h);
                s = PictureSpec.Read(o.ToJsonString());
                if (s.Shape == null && s.Points == null && s.Path == null)
                {
                    using var unit = new SKPath(shape.P);
                    unit.Transform(new SKMatrix(1 / b.Width, 0, -b.Left / b.Width, 0, -1 / b.Height, b.Bottom / b.Height, 0, 0, 1));
                    s = s with { Path = unit.ToSvgPathData() };
                }
            }
            Flush();
            using var im = Image(Painter.Draw(s with { LineColor = s.LineColor ?? lineColor }, Zoom, out var corner));
            cv.Save();
            cv.Translate((float)(b.Left + corner.X / Ppu), (float)(b.Bottom - corner.Y / Ppu)); cv.Scale(1, -1);
            cv.DrawImage(im, new SKRect(0, 0, (float)(im.Width / Ppu / Zoom), (float)(im.Height / Ppu / Zoom)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            cv.Restore();
        }
        catch (Exception e) when (e is DrawException or System.Text.Json.JsonException) { throw new ArgumentException($"sketch: {e.Message}"); }
    }

    static object? Plain(JsValue v) => v.IsArray() ? v.AsArray().Select(Plain).ToArray()
        : v.IsObject() ? v.AsObject().GetOwnProperties().Where(p => !p.Value.Value.IsUndefined()).ToDictionary(p => p.Key.ToString(), p => Plain(p.Value.Value)) : v.ToObject();

    /// <summary>パックの画像を、左下 (x, y)・大きさ w × h に描く</summary>
    public void image(string file, double x, double y, double w, double h)
    {
        Flush();
        var im = Picture(file);
        cv.Save();
        cv.Translate((float)x, (float)(y + h)); cv.Scale(1, -1);
        cv.DrawImage(im, new SKRect(0, 0, (float)w, (float)h), new SKSamplingOptions(SKCubicResampler.Mitchell));
        cv.Restore();
    }

    /// <summary>いつも同じ並びになる乱数（0〜1）。x・y・seed が同じなら同じ値</summary>
    public double random(double x, double y = 0, double seed = 0)
    {
        ulong h = 14695981039346656037;
        foreach (var v in new[] { x, y, seed }) h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(Math.Round(v, 5) + 0.0)) * 1099511628211;
        h ^= h >> 33; h *= 0xff51afd7ed558ccd; h ^= h >> 33;
        return (h >> 11) * (1.0 / (1UL << 53));
    }
}

/// <summary>画像の大きさ（画素）</summary>
/// <param name="width">幅</param>
/// <param name="height">高さ</param>
public sealed record ScriptSize(int width, int height);

/// <summary>等しく分けた数と、1 つの大きさ</summary>
/// <param name="count">数</param>
/// <param name="size">1 つの大きさ</param>
public sealed record ScriptFit(int count, double size)
{
    const int Most = 5000;   // 間違えて 0 に近い大きさを渡しても、止まらなくならないように

    internal static ScriptFit Of(double length, double size)
    {
        if (!(size > 0) || !double.IsFinite(length) || length / size > Most) throw new ArgumentException($"fit({length}, {size})");
        int n = Math.Max(1, (int)Math.Round(length / size));
        return new(n, length / n);
    }
}
