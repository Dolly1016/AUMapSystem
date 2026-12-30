using AUMapSystem.Imaging;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>小物（ObjectSpec）を描く。形ごとに 面 → 影 → 模様 → 内側の線、最後に、全体をまとめた外側の線。どの面も平らな 1 色で塗り、にじませない</summary>
static class ObjectPainter
{
    /// <summary>何倍で描いてから縮めるか。手本の縁のぼけは、1 画素の面積の平均と同じ</summary>
    const int Detail = 4;
    const int MaxSize = 1024;
    /// <summary>いちばん外側の線の太さ（画素）。Polus と Airship の 206 枚を測った目安: 飾りは 2.8、使える物は 3.2〜4.2</summary>
    const double Outline = 2.8, UsableOutline = 4;

    public static Rgba8Image Draw(ObjectSpec spec)
    {
        if (spec.Size is not [>= 1 and <= MaxSize and var w, >= 1 and <= MaxSize and var h]) throw new DrawException($"size は、横と縦の画素（1〜{MaxSize}）です");
        if (Math.Abs(spec.Turn) > 1 || spec.Asymmetry is < 0 or > 1 || spec.Forms.Any(f => f.Asymmetry is < 0 or > 1)) throw new DrawException("turn は -1〜1、asymmetry は 0〜1 です");
        var (width, height) = ((int)Math.Ceiling(w), (int)Math.Ceiling(h));
        var wobble = new Wobble((float)spec.Hand, spec.Seed);
        var pieces = spec.Forms.Index().Select(f => Pose(spec, f.Item, SeedOf(spec, f.Index), wobble)).ToList();
        return Paint(spec, width, height, [.. pieces.Select(p => p.Piece)], before: canvas => Fit(canvas, SKRect.Create(width, height), pieces, LineOf(spec)));
    }

    /// <summary>形や立体の種。1 つの画像の中では、どれも違う</summary>
    public static int SeedOf(Subject subject, int index) => subject.Seed * 101 + index;
    /// <summary>いちばん外側の線の太さ</summary>
    public static float LineOf(Subject subject) => (float)(subject.Outline ?? (subject.Use ? UsableOutline : Outline));

    /// <param name="whole">全体の輪郭。省略すると、面をまとめて作る</param>
    /// <param name="before">形より先にする事（全体の位置を直す・床の影を描く）</param>
    public static Rgba8Image Paint(Subject subject, int width, int height, IReadOnlyList<Piece> pieces, SKPath? whole = null, Action<SKCanvas>? before = null)
    {
        if (subject.Hand is < 0 or > 1) throw new DrawException("hand は 0〜1 です");
        using var bitmap = new SKBitmap(new SKImageInfo(width * Detail, height * Detail, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(Detail);
            var silhouette = new Silhouette(whole);
            before?.Invoke(canvas);
            foreach (var piece in pieces) Draw(canvas, subject, piece, silhouette);
            silhouette.Draw(canvas, LineOf(subject));
        }
        return Seal(Shrink(bitmap, Detail));
    }

    /// <summary>姿勢を決めた形</summary>
    /// <param name="Drawn">書いたとおりの形の範囲（姿勢を崩す前）</param>
    sealed record Posed(Piece Piece, SKRect Drawn);

    public static Surface MaterialOf(Skin skin) => Surface.Get(skin.Material ?? skin.UsualMaterial);

    static Posed Pose(ObjectSpec spec, Form form, int seed, Wobble wobble)
    {
        var posture = new Posture(SKRect.Create((float)spec.Size[0], (float)spec.Size[1]), (float)(form.Asymmetry ?? form.UsualAsymmetry(MaterialOf(form), spec.Asymmetry)), (float)spec.Turn, spec.Seed);
        var faces = form.Faces(new(spec.Light, (float)spec.Hand, new Random(seed))).ToList();
        return new(new(form, seed, [.. faces.Select(face => face with
        {
            Shape = wobble.Of(posture.Of(face.Shape)), Posture = posture, Cracks = [.. face.Cracks.Select(posture.Of)], Edges = [.. face.Edges.Select(posture.Of)],
        })]), faces.Select(f => f.Shape.TightBounds).Aggregate(SKRect.Union));
    }

    /// <summary>姿勢を崩したせいで画像からはみ出す形があれば、全体をずらし、足りなければ縮めて収める。初めから外へ出して書いた形は、そのまま切れる</summary>
    static void Fit(SKCanvas canvas, SKRect image, List<Posed> pieces, float outline)
    {
        var inside = pieces.Where(p => image.Contains(p.Drawn)).ToList();
        if (inside.Count == 0) return;
        // 線のぼけが切れないよう、端から 1 画素あける
        const float Margin = 1;
        SKRect Lined(IEnumerable<SKRect> boxes) { var all = boxes.Aggregate(SKRect.Union); all.Inflate(outline / 2 + Margin, outline / 2 + Margin); return all; }
        var (drawn, used) = (Lined(inside.Select(p => p.Drawn)), Lined(inside.SelectMany(p => p.Piece.Faces).Select(f => f.Shape.TightBounds)));
        // 書いたとおりでも線が切れる辺は、切れたままでよい（1 画素に満たない揺れでは動かさない）
        const float Slight = 0.5f;
        bool Beyond(float now, float before, float edge) => now > edge && now > before + Slight;
        if (!Beyond(-used.Left, -drawn.Left, 0) && !Beyond(-used.Top, -drawn.Top, 0) && !Beyond(used.Right, drawn.Right, image.Right) && !Beyond(used.Bottom, drawn.Bottom, image.Bottom)) return;
        float scale = Math.Min(1, Math.Min(image.Width / used.Width, image.Height / used.Height));
        used = new(used.Left * scale, used.Top * scale, used.Right * scale, used.Bottom * scale);
        canvas.Translate(Math.Max(0, -used.Left) - Math.Max(0, used.Right - image.Right), Math.Max(0, -used.Top) - Math.Max(0, used.Bottom - image.Bottom));
        canvas.Scale(scale);
    }

    static void Draw(SKCanvas canvas, Subject spec, Piece piece, Silhouette silhouette)
    {
        var (form, seed, faces) = piece;
        if (form.Detail is < 0 or > 1) throw new DrawException("detail は 0〜1 です");
        // 真上からの光でも、つやは左右のどちらかへ寄る
        var shine = spec.Light.X != 0 ? spec.Light : new Side(spec.Seed % 2 == 0 ? -0.75 : 0.75, spec.Light.Y);
        var material = MaterialOf(form);
        var brush = new Brush(canvas, seed, spec.Light, shine, (float)form.Detail);
        var weight = new SmoothNoise(seed);
        float line = (float)(form.Line ?? spec.Line);
        var ink = form.Ink is { } name ? Palette.Get(name) : Tones.Ink(Palette.Get(form.Color));
        foreach (var on in (form.Marks ?? []).Select(m => m.On).Where(on => on != null && faces.All(f => f.Name != on)))
            throw new DrawException($"面 {on} はありません（{string.Join("・", faces.Select(f => f.Name).Distinct())}）");
        foreach (var face in faces)
        {
            var surface = face.Finish ?? material;
            using var fill = new SKPaint { Color = face.Color, IsAntialias = true };
            canvas.DrawPath(face.Shape, fill);
            canvas.Save();
            canvas.ClipPath(face.Shape, SKClipOperation.Intersect, true);
            foreach (var shade in face.Shades) Shadow(canvas, face, shade, spec.Light, surface, brush);
            foreach (var tint in face.Tints) brush.Fill(tint.Area, tint.Color);
            if (form.Detail > 0) face.Relief?.Invoke(brush, face);
            surface.Paint(brush, face);
            foreach (var mark in (form.Marks ?? []).Where(m => m.On == face.Name)) mark.Draw(canvas, face, brush);
            foreach (var edge in face.Edges) brush.Outline(edge, line, face.Edge?.Color ?? ink);
            canvas.Restore();
            if (form.Layered) Outline(face);
            if (line > 0) silhouette.Add(face.Shape, spec.Ink != null ? Palette.Get(spec.Ink) : spec.Use ? SKColors.Black : face.Edge is { Under: false } own ? own.Color : ink);
        }
        if (form.Marks?.Any(m => m.On == null) == true)
        {
            canvas.Save();
            using var all = new SKPath { FillType = SKPathFillType.Winding };
            foreach (var face in faces) all.AddPath(face.Shape);
            canvas.ClipPath(all, SKClipOperation.Intersect, true);
            foreach (var mark in form.Marks.Where(m => m.On == null)) mark.Draw(canvas, faces[^1], brush);
            canvas.Restore();
        }
        // 縁の柔らかい面の線は、ほかの面の外形線の下に隠す
        if (!form.Layered) foreach (var face in faces.OrderBy(f => f.Edge?.Under != true)) Outline(face);

        void Outline(Face face)
        {
            var edge = face.Edge ?? new Edge(ink, 1, false);
            if (line * edge.Width <= 0) return;
            using var pen = new SKPaint { Color = edge.Color, IsAntialias = true };
            // 内側の線は、力の入れ方で太さが少し変わる
            using var inked = Curve.Stroke(face.Shape, at => line * edge.Width * (1 + 0.35f * (float)spec.Hand * weight.At(at, 7, 13)));
            canvas.DrawPath(inked, pen);
            foreach (var crack in face.Cracks) brush.Crease(crack, line * 1.15f, edge.Color);
        }
    }

    static void Shadow(SKCanvas canvas, Face face, Shade shade, Side light, Surface surface, Brush brush)
    {
        using var paint = new SKPaint { Color = shade.Color == null ? surface.Shade(face.Color) : Palette.Get(shade.Color), IsAntialias = true };
        if (shade.Area != null)
        {
            using var area = Curve.Of(shade.Area, true, face.Moved);
            canvas.DrawPath(area, paint);
            return;
        }
        var from = (shade.From ?? light.Opposite).Unit;
        var box = face.Shape.TightBounds;
        double depth = shade.Depth ?? 0.2 * (Math.Abs(from.X) * box.Width + Math.Abs(from.Y) * box.Height);
        using var lit = new SKPath(face.Shape);
        lit.Transform(SKMatrix.CreateTranslation((float)(-from.X * depth), (float)(-from.Y * depth)));
        using var bitten = surface.Ragged > 0 ? Scallop.Bite(lit, from, (float)depth * surface.Ragged, brush) : new SKPath(lit);
        canvas.Save();
        canvas.ClipPath(bitten, SKClipOperation.Difference, true);
        canvas.DrawPath(face.Shape, paint);
        canvas.Restore();
    }

    /// <summary>detail × detail 画素の平均。色は、不透明度で重みを付ける</summary>
    static Rgba8Image Shrink(SKBitmap from, int detail)
    {
        var image = new Rgba8Image(from.Width / detail, from.Height / detail);
        var data = from.GetPixelSpan();
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                int r = 0, g = 0, b = 0, a = 0;
                for (int j = 0; j < detail; j++)
                    for (int i = 0, at = ((y * detail + j) * from.Width + x * detail) * 4; i < detail; i++, at += 4)
                        (r, g, b, a) = (r + data[at], g + data[at + 1], b + data[at + 2], a + data[at + 3]);
                if (a == 0) continue;
                int to = (y * image.Width + x) * 4;
                (image.Data[to], image.Data[to + 1], image.Data[to + 2], image.Data[to + 3]) = ((byte)(r * 255 / a), (byte)(g * 255 / a), (byte)(b * 255 / a), (byte)(a / (detail * detail)));
            }
        return image;
    }

    /// <summary>となり合う線の間に残った、1 画素より細いすき間を埋める。背景が透けて、半透明の線に見えるため</summary>
    static Rgba8Image Seal(Rgba8Image from)
    {
        const int Solid = 250;
        var image = new Rgba8Image(from.Width, from.Height);
        from.Data.AsSpan().CopyTo(image.Data);
        int row = from.Width * 4;
        for (int y = 1; y < from.Height - 1; y++)
            for (int x = 1; x < from.Width - 1; x++)
            {
                int at = y * row + x * 4, alpha = from.Data[at + 3];
                if (alpha >= Solid) continue;
                foreach (int step in new[] { 4, row })
                {
                    if (from.Data[at - step + 3] < Solid || from.Data[at + step + 3] < Solid) continue;
                    for (int c = 0; c < 3; c++) image.Data[at + c] = (byte)((from.Data[at + c] * alpha + (from.Data[at - step + c] + from.Data[at + step + c]) / 2 * (255 - alpha)) / 255);
                    image.Data[at + 3] = 255;
                    break;
                }
            }
        return image;
    }
}
