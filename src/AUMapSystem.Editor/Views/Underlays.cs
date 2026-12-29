using AUMapSystem.Core;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>参考画像を描く。主な画面と建物エディタで同じ物を使う。出力の画像には入らない（描くのはエディタだけ）</summary>
static class Underlays
{
    static readonly Dictionary<string, (DateTime Written, Bitmap? Image)> cache = new(StringComparer.OrdinalIgnoreCase);

    static Bitmap? Image(MapProject p, UnderlaySpec u)
    {
        var file = p.Files.FullPath(u.Image);
        var written = File.GetLastWriteTimeUtc(file);
        if (cache.TryGetValue(file, out var c) && c.Written == written) return c.Image;
        Bitmap? image = null;
        try { image = new Bitmap(file); } catch (Exception e) when (Faults.IsLibrary(e)) { }
        cache[file] = (written, image);
        return image;
    }

    /// <summary>参考画像のある範囲（ワールド座標）</summary>
    public static ViewRect? RectOf(MapProject p, UnderlaySpec u)
    {
        if (Image(p, u) is not { } image) return null;
        double w = u.Width ?? UnderlaySpec.DefaultWidth;
        return new ViewRect(u.At.X, u.At.Y, u.At.X + w, u.At.Y + w * image.PixelSize.Height / image.PixelSize.Width);
    }

    /// <summary>toScreen は、ワールド座標から画面へ</summary>
    public static void Draw(DrawingContext ctx, MapProject p, Func<double, double, Point> toScreen, Func<string, bool> shown, string? moved = null, Vector move = default)
    {
        foreach (var u in p.Map.Underlays ?? [])
        {
            if (!shown(u.Id) || RectOf(p, u) is not { } r) continue;
            var d = u.Id == moved ? move : default;
            using (ctx.PushOpacity(u.Opacity ?? UnderlaySpec.DefaultOpacity))
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
                ctx.DrawImage(Image(p, u)!, new Rect(toScreen(r.X0 + d.X, r.Y1 + d.Y), toScreen(r.X1 + d.X, r.Y0 + d.Y)));
        }
    }
}
