using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>
/// ドアの絵の置き方。プラグインの DoorPlacer と同じ計算で、出力のドアに、ゲームのドアの部品（GameDoor）の絵を置く範囲（ワールド）を決める:
///   横のドア（front）  絵の左右を開口の両端（±EdgeOverlap）に、上下を壁の厚み + 高さに合わせる（開いた絵と閉じた絵を合わせた範囲で）。
///                   南の壁なら床の縁 y0 〜 外壁の下端 y0 − T − H、北の壁なら y0 〜 y0 + H + T
///   縦のドア（side）   閉じた絵の上端を開口の上端 + H に、下端を開口の下端 − SideBottomOverlap に合わせる。横は壁の厚みの中央、
///                   横の縮尺は出力の scaleX（無ければ部品の縮尺）。開いた絵は同じ縮尺・位置
///   機能的でないドア   閉まらないので、いつも開いた絵
/// </summary>
public static class DoorSprites
{
    /// <summary>DoorPlacer.EdgeOverlap・SideBottomOverlap</summary>
    public const double EdgeOverlap = 0.01, SideBottomOverlap = 0.05;

    /// <summary>置いた絵: 絵と、その範囲（ワールド。左・下・右・上）。FlipX・FlipY なら絵を反転して描く</summary>
    public sealed record Placed(GameSprite Sprite, double Left, double Bottom, double Right, double Top, bool FlipX, bool FlipY);

    /// <summary>出力のドア index の絵（closed なら閉じた絵）。ドアが無いか、その部品の絵を取り込んでいなければ null</summary>
    public static Placed? Place(JsonObject output, int index, GameData game, bool closed)
    {
        if (output["doors"] is not JsonArray doors || index < 0 || index >= doors.Count || doors[index] is not JsonObject d) return null;
        var kind = d["kind"]?.GetValue<string>();
        if (game.Door(d["template"]?.GetValue<string>(), kind) is not { } door) return null;
        if (d["functional"]?.GetValue<bool>() == false) closed = false;
        double h = (d["height"] ?? output["wallHeight"])?.GetValue<double>() ?? 0, t = (d["thickness"] ?? output["wallThickness"])?.GetValue<double>() ?? 0;
        double cx = d["center"]![0]!.GetValue<double>(), cy = d["center"]![1]!.GetValue<double>();
        double o0 = d["opening"]![0]!.GetValue<double>(), o1 = d["opening"]![1]!.GetValue<double>();
        var open = Local(door.Open, door);
        var shut = Local(door.Closed, door);

        double sx, sy, px, py;
        if (kind == "front")
        {
            var both = (X0: Math.Min(open.X0, shut.X0), Y0: Math.Min(open.Y0, shut.Y0), X1: Math.Max(open.X1, shut.X1), Y1: Math.Max(open.Y1, shut.Y1));
            double bottom = d["side"]?.GetValue<string>() == "south" ? cy - t - h : cy;
            sx = (o1 - o0 + 2 * EdgeOverlap) / (both.X1 - both.X0);
            sy = (t + h) / (both.Y1 - both.Y0);
            px = o0 - EdgeOverlap - both.X0 * sx;
            py = bottom - both.Y0 * sy;
        }
        else
        {
            double top = o1 + h, bottom = o0 - SideBottomOverlap;
            sx = d["scaleX"]?.GetValue<double>() ?? door.ScaleX;
            sy = (top - bottom) / (shut.Y1 - shut.Y0);
            double xc = d["side"]?.GetValue<string>() == "east" ? cx + t / 2 : cx - t / 2;
            px = xc - (shut.X0 + shut.X1) / 2 * sx;
            py = top - shut.Y1 * sy;
        }
        var r = closed ? shut : open;
        double l = px + r.X0 * sx, rr = px + r.X1 * sx, b = py + r.Y0 * sy, tp = py + r.Y1 * sy;
        return new Placed(closed ? door.Closed : door.Open, Math.Min(l, rr), Math.Min(b, tp), Math.Max(l, rr), Math.Max(b, tp), door.FlipX, door.FlipY);
    }

    /// <summary>絵の範囲を、ドアの座標系（縮尺 1、反転を考慮）で（DoorPlacer.LocalRect）</summary>
    static (double X0, double Y0, double X1, double Y1) Local(GameSprite s, GameDoor door)
    {
        var (x0, y0, x1, y1) = s.Bounds;
        if (door.FlipX) (x0, x1) = (-x1, -x0);
        if (door.FlipY) (y0, y1) = (-y1, -y0);
        return (x0, y0, x1, y1);
    }
}
