using AUMapSystem.Imaging;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>小物（ObjectSpec）を描く。面 → 影 → 模様 → 外形線の順。どの面も平らな 1 色で塗り、にじませない</summary>
static class ObjectPainter
{
    /// <summary>何倍で描いてから縮めるか。手本の縁のぼけは、1 画素の面積の平均と同じ</summary>
    const int Detail = 4;
    const int MaxSize = 1024;

    public static Rgba8Image Draw(ObjectSpec spec, int detail = Detail)
    {
        if (spec.Size is not [>= 1 and <= MaxSize and var w, >= 1 and <= MaxSize and var h]) throw new DrawException($"size は、横と縦の画素（1〜{MaxSize}）です");
        int width = (int)Math.Ceiling(w), height = (int)Math.Ceiling(h);
        using var bitmap = new SKBitmap(new SKImageInfo(width * detail, height * detail, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(detail);
            foreach (var (i, form) in spec.Forms.Index()) Draw(canvas, spec, form, spec.Seed * 101 + i);
        }
        if (spec.Hand is < 0 or > 1) throw new DrawException("hand は 0〜1 です");
        if (spec.Hand == 0) return Shrink(bitmap, detail);
        using var shaken = Shake(bitmap, detail, (float)spec.Hand, new(spec.Seed));
        return Shrink(shaken, detail);
    }

    static void Draw(SKCanvas canvas, ObjectSpec spec, Form form, int seed)
    {
        if (form.Detail is < 0 or > 1) throw new DrawException("detail は 0〜1 です");
        // 真上からの光でも、つやは左右のどちらかへ寄る
        var shine = spec.Light.X != 0 ? spec.Light : new Side(spec.Seed % 2 == 0 ? -0.75 : 0.75, spec.Light.Y);
        var material = Surface.Get(form.Material ?? form.UsualMaterial);
        var brush = new Brush(canvas, seed, spec.Light, shine, (float)form.Detail);
        var weight = new SmoothNoise(seed);
        var faces = form.Faces(spec.Light).ToList();
        float line = (float)(form.Line ?? spec.Line);
        var ink = (form.Ink ?? spec.Ink) is { } name ? Palette.Get(name) : Tones.Ink(Palette.Get(form.Color));
        foreach (var on in (form.Marks ?? []).Select(m => m.On).Where(on => on != null && faces.All(f => f.Name != on)))
            throw new DrawException($"面 {on} はありません（{string.Join("・", faces.Select(f => f.Name))}）");
        foreach (var face in faces)
        {
            var surface = face.Finish ?? material;
            using var fill = new SKPaint { Color = face.Color, IsAntialias = true };
            canvas.DrawPath(face.Shape, fill);
            canvas.Save();
            canvas.ClipPath(face.Shape, SKClipOperation.Intersect, true);
            foreach (var shade in face.Shades) Shadow(canvas, face, shade, spec.Light, surface, brush);
            surface.Paint(brush, face);
            foreach (var mark in (form.Marks ?? []).Where(m => m.On == face.Name)) mark.Draw(canvas, face, brush);
            canvas.Restore();
            if (form.Layered) Outline(face);
        }
        if (form.Marks?.Any(m => m.On == null) == true)
        {
            canvas.Save();
            using var all = new SKPath { FillType = SKPathFillType.Winding };
            foreach (var face in faces) all.AddPath(face.Shape);
            canvas.ClipPath(all, SKClipOperation.Intersect, true);
            foreach (var mark in form.Marks.Where(m => m.On == null)) mark.Draw(canvas, faces[0], brush);
            canvas.Restore();
        }
        // 縁の柔らかい面の線は、ほかの面の外形線の下に隠す
        if (!form.Layered) foreach (var face in faces.OrderBy(f => f.Edge?.Under != true)) Outline(face);

        void Outline(Face face)
        {
            var edge = face.Edge ?? new Edge(ink, 1, false);
            if (line * edge.Width <= 0) return;
            using var pen = new SKPaint { Color = edge.Color, IsAntialias = true };
            // 力の入れ方で、線の太さが変わる
            using var inked = Curve.Stroke(face.Shape, at => line * edge.Width * (1 + 0.8f * (float)spec.Hand * (weight.At(at, 7, 13) + 0.4f * weight.At(at, 8, 4))));
            canvas.DrawPath(inked, pen);
            foreach (var crack in face.Cracks) brush.Crease(crack, line * 1.15f, edge.Color);
        }
    }

    static void Shadow(SKCanvas canvas, Face face, Shade shade, Side light, Surface surface, Brush brush)
    {
        using var paint = new SKPaint { Color = shade.Color == null ? surface.Shade(face.Color) : Palette.Get(shade.Color), IsAntialias = true };
        if (shade.Area != null)
        {
            using var area = Curve.Of(shade.Area, true);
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

    /// <summary>画像全体を、なめらかに揺らす。面・影・線が同じだけ動くので、離れない</summary>
    static SKBitmap Shake(SKBitmap from, int detail, float hand, SmoothNoise noise)
    {
        // 揺れの大きさと、うねりの長さ（画素）。大きなうねりに、小さなうねりを重ねる
        const float Shift = 0.9f, Wave = 17, Fine = 6, FineShare = 0.35f;
        var to = new SKBitmap(from.Info);
        var source = from.GetPixelSpan();
        var target = to.GetPixelSpan();
        for (int y = 0; y < from.Height; y++)
            for (int x = 0; x < from.Width; x++)
            {
                var at = new SKPoint((float)x / detail, (float)y / detail);
                float Move(int channel) => (noise.At(at, channel, Wave) + noise.At(at, channel + 2, Fine) * FineShare) * Shift * hand * detail;
                int u = Math.Clamp((int)MathF.Round(x + Move(0)), 0, from.Width - 1), v = Math.Clamp((int)MathF.Round(y + Move(1)), 0, from.Height - 1);
                source.Slice((v * from.Width + u) * 4, 4).CopyTo(target.Slice((y * from.Width + x) * 4, 4));
            }
        return to;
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
}
