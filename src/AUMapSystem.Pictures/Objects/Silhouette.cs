using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>いちばん外側の輪郭。すべての形を 1 つにまとめ、外側の線だけを、同じ太さで描く</summary>
/// <param name="shape">全体の輪郭。省略すると、加えた形をまとめて作る</param>
sealed class Silhouette(SKPath? shape = null)
{
    readonly List<(SKPath Shape, SKColor Ink)> parts = [];

    public void Add(SKPath shape, SKColor ink) => parts.Add((shape, ink));

    public void Draw(SKCanvas canvas, float width)
    {
        if (parts.Count == 0 || width <= 0) return;
        var whole = shape ?? parts[0].Shape;
        if (shape == null) foreach (var (part, _) in parts.Skip(1)) whole = whole.Op(part, SKPathOp.Union) ?? throw new DrawException("形を 1 つにまとめられません。輪郭の点が交わっていないか確かめてください");
        var edges = parts.Select(p => Curve.Lines(p.Shape).SelectMany(l => l.Points).ToArray()).ToArray();
        foreach (var (points, _) in Curve.Lines(whole))
        {
            // 線の色は、そこに見えている形（同じ所なら、いちばん手前）の線の色
            var owners = points.Select(p => Array.FindLastIndex(edges, e => e.Any(q => MathF.Abs(q.X - p.X) + MathF.Abs(q.Y - p.Y) < 1.2f))).ToArray();
            for (int from = 0; from < points.Length;)
            {
                int to = from;
                while (to + 1 < points.Length && Ink(owners[to + 1]) == Ink(owners[from])) to++;
                using var pen = new SKPaint { Color = Ink(owners[from]), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round };
                using var run = new SKPath();
                run.AddPoly(points[from..Math.Min(to + 2, points.Length)], from == 0 && to == points.Length - 1);
                canvas.DrawPath(run, pen);
                from = to + 1;
            }
        }
    }

    SKColor Ink(int owner) => parts[Math.Max(owner, 0)].Ink;
}
