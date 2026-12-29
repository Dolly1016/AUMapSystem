using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace AUMapSystem.Editor;

/// <summary>メッシュエディタのインスペクタ: 選んだ輪郭・くり抜き・描き込みの設定。値は、そのときの形・描き込みから変える</summary>
public sealed class MeshPanel : ScrollViewer
{
    /// <summary>継承した型には、テンプレートがそのままでは当たらない（スクロールできなくなる）</summary>
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    /// <summary>メッシュアセットの塗りつぶしの、もとの色</summary>
    const string FaceColor = "#5A4068";

    readonly MeshModel model;
    readonly MeshCanvas canvas;
    readonly PropertySheet sheet = new(96) { Margin = new Thickness(10, 8) };
    /// <summary>色を選んでいる間に、編集か選択が変わった</summary>
    bool stale;

    internal PropertySheet Sheet => sheet;
    MeshGeometry Geo => model.Geometry;

    public MeshPanel(MeshModel model, MeshCanvas canvas)
    {
        (this.model, this.canvas) = (model, canvas);
        Width = 320;
        Content = sheet;
        canvas.SelectionChanged += Refresh;
        model.Changed += () => { if (!model.Edit.Previewing) Refresh(); };
        sheet.ColorClosed += () => { if (stale) Refresh(); };
        Refresh();
    }

    public void Refresh()
    {
        stale = sheet.ColorOpen;
        if (stale) return;
        sheet.Clear();
        var g = Geo;
        int active = canvas.Active;
        if (g.PaintAt(active) is { } q) Paint(active - g.PaintBase, q);
        else if (g.ShapeAt(active) is { } shape)
        {
            ShapeFields(active, shape, true);
            if (active == 0) sheet.Button(UiText.T("meshEditor.addHole"), canvas.AddHole);
            else sheet.Button(UiText.T("meshEditor.removeHole"), canvas.RemoveActive);
        }
        sheet.Refocus();
    }

    void Apply(string label, params JsonObject[] ops) { if (model.Edit.Apply(label, ops) == null) Refresh(); }

    // ---------------------------------------------------------------- 形

    /// <summary>形の種類（kinds のとき）と、矩形の範囲・円の中心と半径・選んだ頂点の座標</summary>
    void ShapeFields(int index, ShapeSpec shape, bool kinds)
    {
        var kind = ShapeEdits.KindOf(shape);
        ShapeSpec? Now() => Geo.ShapeAt(index) is { } now && ShapeEdits.KindOf(now) == kind ? now : null;
        void Set(string label, Func<ShapeSpec, ShapeSpec?> change)
        {
            if (Now() is { } now && change(now) is { } next) Apply(UiText.T(label), model.SetShape(index, next));
            else Refresh();
        }
        void Number(string key, double value, Func<ShapeSpec, double, ShapeSpec?> set) => sheet.NumberField(key, value, null, v => Set("meshEditor.number", now => v is { } x ? set(now, x) : null));

        if (kinds)
            sheet.Choice(UiText.T("add.background.shape"), [UiText.T("add.background.rect"), UiText.T("add.background.circle"), UiText.T("add.background.polygon"), UiText.T("add.background.curve")],
                (int)kind, k => Set("meshEditor.kind", now => ShapeEdits.Convert(now, (ShapeKind)k)));
        if (shape.Rect is { } r)
            for (int i = 0; i < 4; i++)
            {
                int k = i;
                Number(new[] { "x0", "y0", "x1", "y1" }[i], r[i], (now, v) =>
                {
                    var next = now.Rect!.ToArray();
                    next[k] = v;
                    return next[0] < next[2] && next[1] < next[3] ? now with { Rect = next } : null;
                });
            }
        else if (shape.Circle is { } c)
        {
            Number("x", c.Center.X, (now, v) => now with { Circle = now.Circle! with { Center = new(v, now.Circle.Center.Y) } });
            Number("y", c.Center.Y, (now, v) => now with { Circle = now.Circle! with { Center = new(now.Circle.Center.X, v) } });
            Number(UiText.T("meshEditor.radius"), c.Radius, (now, v) => v > 0 ? now with { Circle = now.Circle! with { Radius = v } } : null);
        }
        else if (canvas.SelectedVertex is var selected and >= 0 && ShapeEdits.Handles(shape) is var handles && selected < handles.Count)
        {
            ShapeSpec? Move(ShapeSpec now, Func<WorldPoint, WorldPoint> to) => ShapeEdits.Handles(now) is var h && selected < h.Count ? ShapeEdits.MoveHandle(now, selected, to(h[selected])) : null;
            Number("x", handles[selected].X, (now, v) => Move(now, p => new(v, p.Y)));
            Number("y", handles[selected].Y, (now, v) => Move(now, p => new(p.X, v)));
            if (shape.Curve is { } curve) sheet.Check(UiText.T("meshEditor.cornerField"), curve[selected].Corner == true, UiText.T("meshEditor.corner"), _ => canvas.ToggleCorner());
        }
    }

    // ---------------------------------------------------------------- 描き込み

    void Paint(int k, PaintSpec q)
    {
        int index = Geo.PaintBase + k;
        var name = model.HasOutline ? Named.PaintLabel(Geo.Paint, k) : UiText.T("meshEditor.faceItem", new { n = k + 1 });
        string label = UiText.T("meshEditor.paintLabel", new { name });
        PaintSpec? Now() => k < Geo.Paint.Count && Geo.Paint[k].Kind == q.Kind ? Geo.Paint[k] : null;
        void Set(string key, JsonNode? value) { if (Now() != null) Apply(label, model.SetPaint(k, (key, value))); }
        // 0 より大きい数（ほかの値なら、欄を戻す）
        void Positive(string key, double? v) { if (v is > 0) Set(key, v); else Refresh(); }

        sheet.Title(name, Named.PaintKind(q.Kind));
        if (model.HasOutline) sheet.TextField(UiText.T("meshEditor.paintName"), q.Id, null, t => Set("id", string.IsNullOrWhiteSpace(t) ? null : t.Trim()));
        if (model.ColorOptional) sheet.Check(UiText.T("meshEditor.faceColor"), q.Color == null, UiText.T("meshEditor.faceScatterColor"), on => Set("color", on ? null : FaceColor));
        if (q.Colors is not { Count: > 0 } && (q.Color != null || !model.ColorOptional))
            sheet.ColorField(UiText.T("meshEditor.paintColor"), q.Color, model.HasOutline ? MapColor.Hex(MapColor.Darker(model.BaseColor))[..7] : FaceColor, c => Set("color", c));

        switch (q.Kind)
        {
            case "path":
                sheet.NumberField(UiText.T("meshEditor.paintWidth"), q.Width, null, v => Positive("width", v));
                if (Geo.ShapeAt(index) is { } line) ShapeFields(index, line, false);
                Rim(q, Set);
                break;
            case "scatter":
                Scatter(k, q, label, Now, Set);
                break;
            case "stamp":
                sheet.AssetField(UiText.T("meshEditor.stampAsset"), q.Stamp, null, AssetPurpose.MeshStamp, model.Edit.Project, r => Set("stamp", r), allowNone: false);
                var at = q.At ?? default;
                sheet.NumberField("x", at.X, null, v => { if (v is { } x) Set("at", Ops.Value(new WorldPoint(x, (Now()?.At ?? default).Y))); else Refresh(); });
                sheet.NumberField("y", at.Y, null, v => { if (v is { } y) Set("at", Ops.Value(new WorldPoint((Now()?.At ?? default).X, y))); else Refresh(); });
                sheet.NumberField(UiText.T("meshEditor.stampAngle"), q.Angle ?? 0, null, v => Set("angle", v is null or 0 ? null : v));
                sheet.NumberField(UiText.T("meshEditor.stampScale"), q.Scale ?? 1, null, v => { if (v is null or 1) Set("scale", null); else Positive("scale", v); });
                break;
            default:
                if (q.Shape != null) ShapeFields(index, q.Shape, true);
                Rim(q, Set);
                break;
        }
        sheet.Button(UiText.T("meshEditor.removePaint"), canvas.RemoveActive, model.HasOutline || Geo.Paint.Count > 1);
    }

    void Rim(PaintSpec q, Action<string, JsonNode?> set)
    {
        sheet.Check(UiText.T("meshEditor.paintRim"), q.Rim != null, UiText.T("meshEditor.paintRimOn"), on => set("rim", on ? new JsonObject() : null));
        if (q.Rim is not { } rim) return;
        sheet.NumberField(UiText.T("meshEditor.paintRimWidth"), rim.Width ?? RimSpec.DefaultWidth, null, v => { if (v is > 0) set("rim", Ops.Of(("width", v))); else Refresh(); });
        sheet.ColorField(UiText.T("meshEditor.paintRimColor"), rim.Color, MapColor.Hex(MapColor.Darker(MapColor.Parse(q.Color, "#808080")))[..7], c => set("rim", Ops.Of(("color", c))));
    }

    void Scatter(int k, PaintSpec q, string label, Func<PaintSpec?> now, Action<string, JsonNode?> set)
    {
        var g = Geo;
        void Slider(string text, double value, double min, double max, double step, Action<double> commit) => sheet.SliderField(UiText.T(text), value, min, max, step, _ => { }, commit);
        void Positive(double v, Action apply) { if (v > 0) apply(); else Refresh(); }

        sheet.AssetField(UiText.T("meshEditor.scatterBrush"), q.Brush, null, AssetPurpose.ScatterBrush, model.Edit.Project, r => set("brush", r), allowNone: false);
        double density = q.Density ?? 1;
        Slider("meshEditor.scatterDensity", density, 0.1, Math.Max(10, density), 0.1, v => Positive(v, () => set("density", v)));
        // 最小と最大は、片方がもう片方を越えたら、もう片方も合わせる
        double[] Size() => now()?.Size is { Length: 2 } s ? s : [0.04, 0.1];
        var size = Size();
        double largest = Math.Max(2, size[1]);
        Slider("meshEditor.scatterMin", size[0], 0.01, largest, 0.01, v => Positive(v, () => set("size", new JsonArray(v, Math.Max(v, Size()[1])))));
        Slider("meshEditor.scatterMax", size[1], 0.01, largest, 0.01, v => Positive(v, () => set("size", new JsonArray(Math.Min(v, Size()[0]), v))));
        Slider("meshEditor.scatterAngle", q.Angle ?? 0, -180, 180, 1, v => set("angle", v == 0 ? null : v));
        Slider("meshEditor.scatterAngleJitter", q.AngleJitter ?? 180, 0, 180, 1, v => set("angleJitter", v == 180 ? null : v));

        // 色（複数なら、どれかを使う）
        void SetColors(IEnumerable<string> colors)
        {
            var list = colors.ToList();
            Apply(label, list.Count == 1 ? model.SetPaint(k, ("colors", null), ("color", list[0])) : model.SetPaint(k, ("color", null), ("colors", Ops.List(list))));
        }
        List<string> Colors() => now() is { Colors: { Count: > 0 } several } ? several : [now()?.Color ?? MapColor.Hex(MapColor.Darker(model.BaseColor))[..7]];
        bool many = q.Colors is { Count: > 0 };
        if (many)
            for (int i = 0; i < q.Colors!.Count; i++)
            {
                int n = i;
                sheet.ColorField(UiText.T("meshEditor.scatterColorN", new { n = i + 1 }), q.Colors[i], null, c => SetColors(Colors().Select((x, j) => j == n ? c : x)));
            }
        var add = (UiText.T("meshEditor.scatterAddColor"), (Action)(() => SetColors(Colors() is var c ? c.Append(c[^1]) : [])), true, (string?)null);
        sheet.Buttons(many ? [add, (UiText.T("meshEditor.scatterRemoveColor"), () => SetColors(Colors().SkipLast(1)), q.Colors!.Count > 1, null)] : [add]);

        // 配置先: 描き込みのない部分か、奥にある描き込み（名前が無ければ、付けてから指す）
        var under = Enumerable.Range(0, k).Where(i => g.Paint[i].Kind != "scatter").ToList();
        sheet.Choice(UiText.T("meshEditor.scatterWithin"), (string[])[UiText.T("meshEditor.scatterOnBase"), .. under.Select(i => Named.PaintLabel(g.Paint, i))],
            q.Within == null ? 0 : 1 + under.FindIndex(i => g.Paint[i].Id is { } id && Names.Same(id, q.Within)), i =>
            {
                if (i == 0) { set("within", null); return; }
                int target = under[i - 1];
                if (g.Paint[target].Id is { } id) { set("within", id); return; }
                id = Enumerable.Range(1, int.MaxValue).Select(n => $"p{n}").First(x => !Geo.Paint.Any(p => p.Id != null && Names.Same(p.Id, x)));
                Apply(label, model.SetPaint(target, ("id", id)), model.SetPaint(k, ("within", id)));
            });
        sheet.Button(UiText.T("meshEditor.scatterReseed"), () => set("seed", (now()?.Seed ?? 1) + 1));

        sheet.Section(UiText.T("meshEditor.scatterRange"));
        ToggleButton Tool(object content, bool on, Action click)
        {
            var b = new ToggleButton { Content = content, IsChecked = on, Padding = new Thickness(8, 3) };
            b.Click += (_, _) => { click(); canvas.InvalidateVisual(); Refresh(); };
            return b;
        }
        sheet.Children.Add(new WrapPanel
        {
            Margin = new Thickness(0, 2),
            Children =
            {
                Tool(UiText.T("meshEditor.maskMode"), canvas.MaskMode, () => canvas.MaskMode = !canvas.MaskMode),
                Tool(Icons.WithText(Icons.Brush, UiText.T("meshEditor.maskBrush")), !canvas.Eraser, () => canvas.Eraser = false),
                Tool(UiText.T("meshEditor.maskEraser"), canvas.Eraser, () => canvas.Eraser = true),
            },
        });
        sheet.SliderField(UiText.T("meshEditor.maskSize"), canvas.BrushSize, 0.1, 8, 0.1, v => canvas.BrushSize = Math.Max(0.1, v), v => canvas.BrushSize = Math.Max(0.1, v));
        if (q.Mask != null) sheet.Button(UiText.T("meshEditor.maskClear"), () => set("mask", null));
    }
}
