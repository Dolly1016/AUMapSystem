using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>
/// 動かして見るマップ: 一緒に動く物ごとの画像（aumap-render image --layers）を、奥から重ねる。
/// カメラは、ビューの中央。景色の粒とパララックスの計算は、ゲームと同じ（SceneryField・ParallaxShift）
/// </summary>
public sealed class MapPlay : IDisposable
{
    /// <summary>画像と範囲とずれか、景色と色ごとの画像</summary>
    sealed record Layer(IReadOnlyList<Bitmap> Images, ViewRect Rect, ParallaxShift? Parallax, SceneryOutput? Scenery);

    readonly List<Layer> layers;
    readonly List<double[]> indoors;
    readonly List<SceneryItem> items = new();

    MapPlay(List<Layer> layers, List<double[]> indoors) => (this.layers, this.indoors) = (layers, indoors);

    /// <summary>aumap-render の結果の layers を読む（画面のスレッドの外で呼べる）</summary>
    public static MapPlay Read(JsonObject output)
    {
        static double[] List(JsonNode? n) => n!.AsArray().Select(v => v!.GetValue<double>()).ToArray();
        static Bitmap Load(JsonNode? file) { using var stream = File.OpenRead((string)file!); return new Bitmap(stream); }
        var layers = output["items"]!.AsArray().OfType<JsonObject>().Select(o =>
        {
            if (o["scenery"] is JsonObject s) return new Layer(o["files"]!.AsArray().Select(Load).ToList(), default, null, SceneryOutput.Read(s));
            var r = List(o["rect"]);
            var parallax = o["by"] == null ? null : new ParallaxShift { ByX = List(o["by"])[0], ByY = List(o["by"])[1], FromX = List(o["from"])[0], FromY = List(o["from"])[1] };
            return new Layer([Load(o["file"])], new ViewRect(r[0], r[1], r[2], r[3]), parallax, null);
        }).ToList();
        return new MapPlay(layers, (output["indoors"] as JsonArray)?.Select(List).ToList() ?? []);
    }

    public void Dispose() { foreach (var image in layers.SelectMany(l => l.Images)) image.Dispose(); }

    public void Draw(DrawingContext ctx, Func<double, double, Point> toScreen, ViewRect visible, double time)
    {
        double cx = (visible.X0 + visible.X1) / 2, cy = (visible.Y0 + visible.Y1) / 2;
        foreach (var l in layers)
        {
            if (l.Scenery is { } s) { DrawScenery(ctx, toScreen, visible, l, s, time, cx, cy); continue; }
            double dx = l.Parallax?.X(cx) ?? 0, dy = l.Parallax?.Y(cy) ?? 0;
            ctx.DrawImage(l.Images[0], new Rect(toScreen(l.Rect.X0 + dx, l.Rect.Y1 + dy), toScreen(l.Rect.X1 + dx, l.Rect.Y0 + dy)));
        }
    }

    void DrawScenery(DrawingContext ctx, Func<double, double, Point> toScreen, ViewRect v, Layer l, SceneryOutput s, double time, double cx, double cy)
    {
        if (s.HideIndoors && SceneryField.Inside(indoors, cx, cy)) return;
        s.Field.Place(time, cx, cy, v.X0, v.Y0, v.X1, v.Y1, items);
        foreach (var x in items)
        {
            var cell = s.Cells[x.Image];
            var image = l.Images[x.Color];
            var size = image.PixelSize;
            double w = cell.W * x.Size / 2, h = cell.H * x.Size / 2;
            var from = new Rect(cell.X0 * size.Width, cell.Y0 * size.Height, (cell.X1 - cell.X0) * size.Width, (cell.Y1 - cell.Y0) * size.Height);
            var to = new Rect(toScreen(x.X - w, x.Y + h), toScreen(x.X + w, x.Y - h));
            using var flip = x.FlipX ? ctx.PushTransform(Matrix.CreateTranslation(-to.Center.X, 0) * Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation(to.Center.X, 0)) : default(DrawingContext.PushedState?);
            using (ctx.PushOpacity(Math.Clamp(x.Alpha, 0, 1))) ctx.DrawImage(image, from, to);
        }
    }
}
