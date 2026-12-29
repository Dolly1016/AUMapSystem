using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>
/// 窓の標準の描き方（スクリプトの input.window）。枠・ガラス・反射・輪郭線。座標は窓の左下が (0, 0)。
/// スクリプトの無い窓は draw() だけで描く。スクリプトは、部分ごとに呼んで、間に自分の画像や形を足せる
/// </summary>
public sealed class ScriptWindow
{
    readonly double length, height;
    readonly JsonObject look;
    readonly string lineColor;
    readonly double lineWidth;
    readonly ScriptPath? shape;
    readonly ScriptLine? top;
    internal ScriptCanvas? Canvas;
    /// <summary>壁の全体に広げた窓の、壁の上面。ガラスだけを、全体に塗る</summary>
    internal bool Flat { get; init; }
    /// <summary>壁の全体に広げた窓が、左と右で同じ窓へ続くか。続く所には、縁の線を引かない</summary>
    internal (bool Left, bool Right) Joined { get; init; }
    /// <summary>壁の全体に広げた窓で、壁の上面との境目の線を引くか</summary>
    internal bool InnerLines { get; init; } = true;

    /// <summary>色 2 で塗る所（標準の描き方の、塗り分けの線）</summary>
    internal ScriptCurve? Tone { get; init; }

    /// <param name="look">標準の描き方のプロパティの値（WindowStyle.Standard）</param>
    /// <param name="shape">四角でない窓の形</param>
    /// <param name="top">曲線の天井に載せる面の、天井の線。枠は、この線に沿う所だけに付く</param>
    internal ScriptWindow(double length, double height, JsonObject look, string lineColor, double lineWidth, ScriptPath? shape = null, ScriptLine? top = null) =>
        (this.length, this.height, this.look, this.lineColor, this.lineWidth, this.shape, this.top) = (length, height, look, lineColor, lineWidth, shape, top);

    double Number(string key) => look[key].Number()!.Value;
    string Color(string key) => (string)look[key]!;

    /// <summary>窓の外側の形</summary>
    internal ScriptPath Rectangle() => shape ?? new ScriptPath().move(0, 0).line(length, 0).line(length, height).line(0, height).close();

    /// <summary>ガラスの形（左から）。count・border・bar を書かなければ、標準の値</summary>
    public ScriptPath[] panes(double? count = null, double? border = null, double? bar = null)
    {
        if (Flat) return [Canvas!.rect(-1, -1, length + 2, height + 2)];
        double b = Math.Min(border ?? Number("border"), Math.Min(length, height) / 2 - 0.01), gap = bar ?? Number("bar");
        int n = Math.Clamp((int)Math.Round(count ?? Number("panes")), 1, 200);
        double inner = length - 2 * b;
        if (n > 1) gap = Math.Min(gap, inner / (n - 1) * 0.9);
        double w = (inner - (n - 1) * gap) / n;
        if (shape != null)
        {
            // 四角でない窓: 枠の太さだけ内側の形を、縦の仕切りで分ける。曲線の天井に載せる面は、左右と下に枠が無い
            double start = n > 1 && Joined.Left ? gap / 2 : 0, end = n > 1 && Joined.Right ? gap / 2 : 0, left = n == 1 && Joined.Left ? 1 : 0, right = n == 1 && Joined.Right ? 1 : 0;
            if (top != null) (b, w) = (start, (length - start - end - (n - 1) * gap) / n);
            double rim = border ?? Number("border");
            var inside = rim > 0 ? shape.subtract((top != null ? top.path() : shape).stroke(2 * rim, "butt", "miter")) : shape;
            return Enumerable.Range(0, n).Select(i => Canvas!.rect(b + i * (w + gap) - left, -1, w + left + right, height + 2).intersect(inside)).ToArray();
        }
        return Enumerable.Range(0, n).Select(i => Canvas!.rect(b + i * (w + gap), b, w, height - 2 * b)).ToArray();
    }

    ScriptPath Glass(ScriptPath[]? shapes)
    {
        var all = Canvas!.path();
        foreach (var p in shapes ?? panes()) all = shape == null ? all.add(p) : all.union(p);
        return all;
    }

    /// <summary>ガラスを塗る。透き通る色なら、壁の後ろが見える。枠との間にすき間を残さないように、枠の下へ少し入れる（枠は、この後に塗る。透き通る枠では、重なりが見えるので入れない）</summary>
    public void glass(ScriptPath[]? shapes = null, string? color = null, double? opacity = null)
    {
        var all = Glass(shapes);
        if (Number("frameOpacity") >= 1) all = all.union(all.stroke(0.02));
        Canvas!.fill(all, Canvas.alpha(color ?? Color("glass"), opacity ?? Number("opacity")));
        if (Tone != null && color == null && opacity == null) Canvas.replace(all.intersect(Tone.region), Canvas.alpha(Color("glass2"), Number("opacity2")));
    }

    /// <summary>ガラスの反射（斜めの 2 本の筋）</summary>
    public void shine(ScriptPath[]? shapes = null, double? count = null, string? color = null)
    {
        int n = Math.Clamp((int)Math.Round(count ?? Number("shines")), 0, 100);
        if (n == 0 || Flat) return;
        double each = length / n, h = height;
        Canvas!.clip(Glass(shapes), () =>
        {
            for (int i = 0; i < n; i++)
                foreach (var (at, wide) in new[] { (-0.28, 0.4), (0.32, 0.12) })
                {
                    double x = each * (i + 0.5) + at * h - 0.35 * h;
                    Canvas.fill(Canvas.path().move(x, 0).line(x + wide * h, 0).line(x + (wide + 0.7) * h, h).line(x + 0.7 * h, h).close(), color ?? Color("shine"));
                }
        });
    }

    /// <summary>ガラスの外を、枠の色で塗る</summary>
    public void frame(ScriptPath[]? shapes = null, string? color = null, ScriptPath? outer = null)
    {
        if (!Flat) Canvas!.fill((outer ?? shape ?? Canvas.rect(0, 0, length, height)).subtract(Glass(shapes)), Canvas.alpha(color ?? Color("frame"), Number("frameOpacity")));
    }

    /// <summary>窓の外側と、ガラスの縁の輪郭線。色と太さは、書かなければ壁の輪郭線と同じ</summary>
    public void lines(ScriptPath[]? shapes = null, string? color = null, double? width = null, ScriptPath? outer = null)
    {
        if (Flat) return;
        double w = width ?? lineWidth;
        var glass = Glass(shapes);
        var edge = outer ?? shape ?? Canvas!.rect(0, 0, length, height);
        // 外側の線は、窓からはみ出させない。ガラスの縁の線は、縁を真ん中にして引く
        bool inner = look["glassLine"]?.GetValue<bool>() != false;
        // 曲線の天井に載せる面の外側の線は、部屋の輪郭線と一緒に引く
        var line = top != null ? !inner ? null : InnerLines ? glass.stroke(w) : glass.stroke(w).subtract(top.path().stroke(1.1 * w)) : inner ? edge.stroke(2 * w).union(glass.stroke(w)) : edge.stroke(2 * w);
        if (line != null) Canvas!.fill(line.intersect(edge), color ?? lineColor);
    }

    /// <summary>標準の窓を描く（ガラス・反射・枠・輪郭線）</summary>
    public void draw() { glass(); shine(); frame(); lines(); }
}
