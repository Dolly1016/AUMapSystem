using AUMapSystem.Core;
using System.Text.Json.Nodes;

namespace AUMapSystem.Drawing;

/// <summary>
/// 通路の枠の標準の描き方（スクリプトの input.frame）。床を横切る帯と、左右へ進む道では奥の壁の柱、上下へ進む道では両脇の受け。
/// スクリプトの無い枠は draw() だけで描く。スクリプトは、部分ごとに呼んで、間に自分の画像や形を足せる
/// </summary>
public sealed class ScriptFrame
{
    readonly double x, y, length, height;
    readonly bool upright, end;
    readonly JsonObject look;
    readonly string lineColor;
    readonly double lineWidth;
    internal ScriptCanvas? Canvas;

    /// <param name="x">道を横切る線の始点（左か下）</param>
    /// <param name="look">標準の描き方のプロパティの値（FrameStyle.Standard）</param>
    internal ScriptFrame(double x, double y, double length, double height, bool upright, bool end, JsonObject look, string lineColor, double lineWidth) =>
        (this.x, this.y, this.length, this.height, this.upright, this.end, this.look, this.lineColor, this.lineWidth) = (x, y, length, height, upright, end, look, lineColor, lineWidth);

    double Number(string key) => look[key].Number()!.Value;
    string Color(string key) => (string)look[key]!;
    double Width => Number(end ? "endWidth" : "width");

    ScriptPath Rect(double along, double across, double l, double w) => upright ? Canvas!.rect(x + across, y + along, w, l) : Canvas!.rect(x + along, y + across, l, w);

    /// <summary>形を塗り、外側に縁の線を付ける。線は、道の両端（壁）から外へは出さない</summary>
    void Draw(ScriptPath shape, string color)
    {
        var line = shape.union(shape.stroke(2 * lineWidth, "butt", "miter"));
        if (lineWidth > 0) Canvas!.fill(upright ? line : line.intersect(Canvas.rect(x, y - 2, length, 4)), lineColor);
        Canvas!.fill(shape, color);
    }

    /// <summary>床を横切る帯と、その溝。部屋の口の溝は、矢羽根の形</summary>
    public void strip(double? width = null, string? color = null, string? groove = null)
    {
        double w = width ?? Width;
        if (w <= 0) return;
        Draw(Rect(0, -w / 2, length, w), color ?? Color("strip"));
        if (look["grooves"]?.GetValue<bool>() == false) return;
        var n = Canvas!.fit(length - 0.06, end ? 0.13 : 0.075);
        double d = end ? 0.03 : 0, h = w * 0.28;
        ScriptPath At(ScriptPath p, double along, double across, bool first) =>
            (upright ? (x + across, y + along) : (x + along, y + across)) is var (a, b) && first ? p.move(a, b) : p.line(a, b);
        for (int i = 0; i < n.count; i++)
        {
            double s = 0.03 + (i + 0.5) * n.size;
            Canvas.fill(At(At(At(Canvas.path(), s - d, -h, true), s + d, 0, false), s - d, h, false).stroke(0.022, "butt", "miter"), groove ?? Color("groove"));
        }
    }

    /// <summary>奥の壁の柱の形（左右へ進む道だけ。ほかは空）。足元は、床へ少し出て細くなる</summary>
    public ScriptPath postShape(double? width = null)
    {
        double h = (width ?? Number("postWidth")) / 2, top = y + length;
        if (!upright || h <= 0) return Canvas!.path();
        return Canvas!.path().move(x - h, top + height).line(x + h, top + height).line(x + h, top + 0.02).line(x + h * 0.55, top - 0.13).line(x - h * 0.55, top - 0.13).line(x - h, top + 0.02).close();
    }

    /// <summary>奥の壁の柱</summary>
    public void post(double? width = null, string? color = null, string? band = null)
    {
        var shape = postShape(width);
        if (shape.length <= 0) return;
        Draw(shape, color ?? Color("post"));
        double b = Number("bandWidth");
        if (b > 0) Canvas!.fill(shape.intersect(Canvas.rect(x - (width ?? Number("postWidth")) / 2, y + length - 1, b, height + 2)), band ?? Color("band"));
    }

    /// <summary>上下へ進む道の、両脇の受け。部屋の口には付けない</summary>
    public void braces(double? size = null, string? color = null)
    {
        double l = Math.Min(size ?? Number("braceLength"), length / 2), w = Width;
        if (upright || end || l <= 0) return;
        foreach (var (at, k) in new[] { (x, 1), (x + length, -1) })
            Draw(Canvas!.path().move(at, y + w * 0.9).line(at, y - w * 0.6).line(at + k * l, y - w * 0.6).line(at + k * l, y + w * 0.2).close(), color ?? Color("post"));
    }

    /// <summary>標準の枠を描く（帯・柱・受け）</summary>
    public void draw() { strip(); braces(); post(); }
}
