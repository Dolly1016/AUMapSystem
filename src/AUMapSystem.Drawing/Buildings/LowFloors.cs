using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>低い床と床なしの所（FloorLevels）を描く。奥の内壁の続き → 上の床の影 → 側面。柵は、別のレイヤーに出す（RailingLayers）</summary>
static class LowFloors
{
    public static void Paint(Canvas cv, RoomBuildResult r, PatternSet wallPat, SurfaceScripts scripts, G cap, float[] capColor, byte[] line, int linePx)
    {
        var levels = r.Levels;
        if (levels.Areas.Count == 0) return;
        var along = FacePainter.AlongStarts(r.InnerFaces);
        var inner = r.F.Buffer(-0.01);
        foreach (var area in levels.Areas)
        {
            foreach (var (f, touch, band, d) in area.Walls)
            {
                double h = r.EdgeHeight(f.A, f.B);
                if (area.Drop == null && wallPat.Script == null)
                {
                    // 床なし: 上の壁面のパターンを、同じ大きさのまま下へ繰り返す（隣の壁面と模様がそろう）。上の壁の足元の線は消す
                    double lineWidth = linePx / cv.S;
                    var all = Shapes.SolidDifference(Shapes.Union([band, Shapes.SolidIntersection(Shapes.SweepUp(band, lineWidth).V, f.Quad)]), Shapes.Union([r.O, cap]));
                    for (int j = 0; (j - 1) * h < d; j++)
                    {
                        Coordinate At(Coordinate c, double y) => new(c.X, c.Y + y);
                        var tile = cv.Mask(Shapes.SolidIntersection(all, Shapes.Quad(At(f.A, -j * h), At(f.B, -j * h), At(f.B, (1 - j) * h), At(f.A, (1 - j) * h)).Buffer(1e-6)));
                        if (tile.Count > 0) cv.Paint(tile, FacePainter.Face(cv, tile, wallPat, At(f.A, -j * h), At(f.B, -j * h), h, false, (_, _, _) => new(), along?[(f.A, f.B)], 0));
                    }
                    cv.Lines(band.Boundary.Difference(f.Quad.Buffer(1e-3)), line, linePx);
                    continue;
                }
                // 床までの帯と、その真上の内壁を、足元まで続く 1 枚の壁として塗り直す
                var wall = Shapes.SolidDifference(Shapes.SolidDifference(Shapes.SolidIntersection(Shapes.SweepUp(band, h).V, Shapes.Union([f.Quad, band])), r.O), cap);
                if (wall.IsEmpty) continue;
                Coordinate Low(Coordinate c) => new(c.X, c.Y - d);
                if (wallPat.Script != null)   // 割り付けが切れないように、接している区間を 1 枚の壁として描く
                    foreach (var l in FloorLevels.Lines(touch).Where(l => l.Length > 1e-3))
                    {
                        var (p, q) = (l.StartPoint.Coordinate, l.EndPoint.Coordinate);
                        var part = cv.Mask(Shapes.SolidIntersection(wall, Shapes.Box(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y) - d, Math.Max(p.X, q.X), Math.Max(p.Y, q.Y) + h)));
                        cv.Paint(part, scripts.Single(part, wallPat, Low(p), Low(q), h + d)!);
                    }
                else
                {
                    var m = cv.Mask(wall);
                    cv.Paint(m, FacePainter.Face(cv, m, wallPat, Low(f.A), Low(f.B), h + d, false, (_, _, _) => new(), along?[(f.A, f.B)], 0));
                }
                // 隣の領域の内壁と続く所（元の壁面の中を通る縁）には、線を引かない
                cv.Lines(wall.Boundary.Difference(f.Quad.Buffer(-1e-3)), line, linePx);
            }
            if (!area.Shade.IsEmpty)
            {
                var m = cv.Mask(area.Shade);
                var dark = new float[m.Count * 4];
                for (int k = 0; k < m.Count; k++)
                    for (int i = 0; i < 4; i++) dark[k * 4 + i] = cv.Rgba[m.Index[k] * 4 + i] * (i == 3 ? 1 : 0.62f);
                cv.Paint(m, dark);
            }
            float[] SideColor(FloorSide? side, float k) => MapColor.TryParse(side?.Color, out var own) ? Scale(own, k) : Scale(capColor, 0.8f * k);
            foreach (var (shape, side) in area.Sides)
            {
                cv.PaintColor(cv.Mask(shape), SideColor(side, 1));
                cv.Outline(shape, line, linePx);
            }
        }
        foreach (var area in levels.Areas) cv.Lines(area.Shape.Boundary.Intersection(inner), line, linePx);
    }

    static float[] Scale(float[] c, float k) => [Math.Min(1, c[0] * k), Math.Min(1, c[1] * k), Math.Min(1, c[2] * k), 1];
}
