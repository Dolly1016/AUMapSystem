using AUMapSystem.Imaging;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>立体（ModelSpec）を描く。投影して見えている面を、小物と同じ線・材質・部品で描く</summary>
static class ModelPainter
{
    /// <summary>画像と、床の上の中心の位置（画像の画素）</summary>
    public static (Rgba8Image Image, SKPoint Origin) Draw(ModelSpec spec)
    {
        var projector = new Projector(spec);
        var (pieces, whole) = projector.Visible();
        return (ObjectPainter.Paint(spec, projector.Width, projector.Height, pieces, whole, canvas => Shadow(canvas, spec, projector)), projector.Origin);
    }

    static void Shadow(SKCanvas canvas, ModelSpec spec, Projector projector)
    {
        if (spec.FloorShadow == null || projector.FloorShadow() is not { } shape) return;
        using var paint = new SKPaint { Color = Palette.Get(spec.FloorShadow), IsAntialias = true };
        canvas.DrawPath(shape, paint);
    }
}
