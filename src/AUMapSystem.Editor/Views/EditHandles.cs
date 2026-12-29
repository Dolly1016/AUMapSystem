using AUMapSystem.Core;
using Avalonia.Media;
using Avalonia;

namespace AUMapSystem.Editor;

/// <summary>
/// 点を編集する画面で共通のつまみ（メッシュエディタ、建物エディタの概形・領域）:
///   頂点     白い四角（選んだ物は緑で塗る）。ドラッグで動かす
///   中点 ○   辺（まっすぐな物だけ）の真ん中の丸。ドラッグすると、そこに頂点を足して、その頂点を動かす
/// 中点は、押しただけ（DragStart 画素動かすまで）では足さない（辺のクリックとして扱える）
/// </summary>
public static class EditHandles
{
    /// <summary>頂点の四角の大きさ（画素）</summary>
    public const double VertexSize = 9;
    /// <summary>つまみを掴める距離（画素）</summary>
    public const double HitRadius = 8;
    /// <summary>中点を押してから、頂点を足すまでに動かす距離（画素）</summary>
    public const double DragStart = 4;

    public static void Vertex(DrawingContext ctx, Point p, bool selected) =>
        ctx.DrawRectangle(selected ? AppTheme.Handle : Brushes.White, new Pen(selected ? Brushes.White : AppTheme.Handle, 1.5),
            new Rect(p.X - VertexSize / 2, p.Y - VertexSize / 2, VertexSize, VertexSize));

    /// <summary>柱の印</summary>
    public static void Square(DrawingContext ctx, Point p, double half, IBrush fill, IBrush line) =>
        ctx.DrawRectangle(fill, new Pen(line, 1.5), new Rect(p.X - half, p.Y - half, half * 2, half * 2));

    public static void Midpoint(DrawingContext ctx, Point p) =>
        ctx.DrawEllipse(Brushes.Transparent, new Pen(AppTheme.Handle, 1.5), p, 4, 4);

    public static double Dist(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>p に一番近い（HitRadius 以内の）点の番号。無ければ -1</summary>
    public static int Nearest(IReadOnlyList<Point> points, Point p)
    {
        int best = -1; double bd = HitRadius;
        for (int i = 0; i < points.Count; i++)
        {
            double d = Dist(points[i], p);
            if (d <= bd) { bd = d; best = i; }
        }
        return best;
    }
}
