using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Densify;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;

namespace AUMapSystem.Drawing;

/// <summary>描いた線を、描く板の座標にする方法</summary>
/// <param name="Place">割合 → 置いた所の座標</param>
/// <param name="ToBoard">置いた所の座標 → 板の座標（null なら同じ）</param>
/// <param name="Area">置いた所での、板の範囲</param>
sealed record CurveBoard(Func<RoomPoint, RoomPoint> Place, Func<double, double, (double X, double Y)>? ToBoard, Envelope Area)
{
    /// <summary>板の全体に対する割合</summary>
    public static CurveBoard Of(double x0, double y0, double x1, double y1) => new(p => new(x0 + p.X * (x1 - x0), y0 + p.Y * (y1 - y0)), null, new(x0, x1, y0, y1));

    internal (double X, double Y) At(double x, double y) => ToBoard?.Invoke(x, y) ?? (x, y);
}

/// <summary>描いた点 1 つ</summary>
public sealed record ScriptSpot(double x, double y);

/// <summary>スクリプトに渡す、描いた線（プロパティの type: "curve"）。座標は、描く板と同じ</summary>
public sealed class ScriptCurve
{
    const double Tolerance = 0.004, Step = 0.02, Margin = 1;

    readonly PlacedCurve placed;
    readonly CurveBoard board;
    ScriptPath? made, area;

    ScriptCurve(DrawnCurve curve, CurveBoard board) => (placed, this.board) = (new(curve, board.Place, p => p, Tolerance), board);

    /// <summary>値の線。点が無ければ null</summary>
    internal static ScriptCurve? Of(JsonNode? value, CurveBoard board) => DrawnCurve.Read(value) is { Points.Count: > 1 } c ? new(c, board) : null;
    internal static ScriptSpot[] Spots(JsonNode? value, CurveBoard board) =>
        (DrawnCurve.Read(value, dots: true)?.Points ?? []).Select(p => board.Place(p.At)).Select(p => board.At(p.X, p.Y)).Select(p => new ScriptSpot(p.X, p.Y)).ToArray();

    /// <summary>閉じた線か</summary>
    public bool closed => placed.Curve.Closed == true;
    /// <summary>点</summary>
    public ScriptSpot[] points => placed.Curve.Points.Select((_, i) => placed.At(i)).Select(p => board.At(p.X, p.Y)).Select(p => new ScriptSpot(p.X, p.Y)).ToArray();

    /// <summary>線（stroke で太さを付けて塗る）</summary>
    public ScriptPath path
    {
        get
        {
            if (made != null) return made;
            made = new ScriptPath();
            var line = Densifier.Densify(Shapes.F.CreateLineString(placed.Line().Select(p => new Coordinate(p.X, p.Y)).ToArray()), Step).Coordinates;
            for (int i = 0; i < line.Length; i++) { var (x, y) = board.At(line[i].X, line[i].Y); if (i == 0) made.move(x, y); else made.line(x, y); }
            if (closed) made.close();
            return made;
        }
    }

    /// <summary>塗り分ける所: 閉じた線では内側、開いた線では進む向きの右側（左から右へ描いた線では下）。開いた線の両端の先は、まっすぐ延ばす</summary>
    public ScriptPath region
    {
        get
        {
            if (area != null) return area;
            var line = placed.Line().Select(p => new Coordinate(p.X, p.Y)).ToList();
            if (!closed)
            {
                const double Far = 1000;
                var center = board.Area.Centre;
                Coordinate Out(Coordinate end, Coordinate before)
                {
                    double dx = end.X - before.X, dy = end.Y - before.Y, l = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy));
                    return new(end.X + dx / l * Far, end.Y + dy / l * Far);
                }
                var (from, to) = (Out(line[^1], line[^2]), Out(line[0], line[1]));
                double Angle(Coordinate c) => Math.Atan2(c.Y - center.Y, c.X - center.X);
                // 終点の先から始点の先まで、遠くを右回りに戻る
                double start = Angle(from), sweep = (start - Angle(to)) % (2 * Math.PI);
                if (sweep <= 0) sweep += 2 * Math.PI;
                line.Add(from);
                for (int i = 1; i < 32; i++) line.Add(new(center.X + 2 * Far * Math.Cos(start - sweep * i / 32), center.Y + 2 * Far * Math.Sin(start - sweep * i / 32)));
                line.Add(to);
            }
            line.Add(line[0].Copy());
            var box = board.Area.Copy();
            box.ExpandBy(Margin);
            var shape = Shapes.SolidIntersection(GeometryFixer.Fix(Shapes.F.CreatePolygon(line.ToArray())), Shapes.F.ToGeometry(box));
            var mapped = Densifier.Densify(shape, Step).Copy();
            mapped.Apply(new Mapped(board));
            mapped.GeometryChanged();
            return area = mapped.IsEmpty ? new ScriptPath() : ScriptPath.Of(mapped);
        }
    }

    sealed class Mapped(CurveBoard board) : ICoordinateFilter
    {
        public void Filter(Coordinate c) => (c.X, c.Y) = board.At(c.X, c.Y);
    }
}
