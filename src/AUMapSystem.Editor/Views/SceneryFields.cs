using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>景色（雲・星・雪）とパララックスの、インスペクタの欄。set は、変える項目の並び</summary>
static class SceneryFields
{
    static string T(string key) => UiText.T(key);
    static string N(double v) => PropertySheet.N(v);

    public static void Show(PropertySheet sheet, MapProject project, ScenerySpec s, Action<JsonObject> set, Action<JsonObject?> live)
    {
        void Apply(string key, JsonNode? value) => set(Ops.Of((key, value)));
        if (SceneryKinds.Of(s.Kind) is not { } kind) return;
        var place = s.Place ?? kind.Place;
        sheet.Choice(T("scenery.place"), SceneryPlaces.All.Select(p => T("scenery.place." + p)).ToList(), Array.IndexOf(SceneryPlaces.All, place),
            i => Apply("place", SceneryPlaces.All[i] == kind.Place ? null : SceneryPlaces.All[i]));
        if (place == SceneryPlaces.Front) sheet.Check(T("scenery.indoors"), s.Indoors == true, null, v => Apply("indoors", v ? true : null));

        sheet.Section(T("scenery.look"));
        // 決まった形か、画像素材
        var images = s.Images ?? [];
        sheet.Choice(T("scenery.shape"), [.. kind.Shapes.Select(x => new ChoiceItem(T("scenery.shape." + x))), .. images.Count > 0 ? new[] { new ChoiceItem(T("scenery.shape.images")) } : []],
            images.Count > 0 ? kind.Shapes.Length : Math.Max(0, Array.IndexOf(kind.Shapes, s.Shape)), i => { if (i < kind.Shapes.Length) set(Ops.Of(("shape", i == 0 ? null : kind.Shapes[i]), ("images", null))); });
        JsonArray Images(IEnumerable<string> list) => new(list.Select(x => (JsonNode)x).ToArray());
        for (int k = 0; k < images.Count; k++)
        {
            int i = k;
            sheet.AssetField(UiText.T("scenery.image", new { n = i + 1 }), images[i], null, AssetPurpose.ObjectType, project,
                r => Apply("images", Images(r == null ? images.Where((_, j) => j != i) : images.Select((x, j) => j == i ? r : x))));
        }
        sheet.AssetField(T("scenery.image.add"), null, null, AssetPurpose.ObjectType, project, r => { if (r != null) Apply("images", Images(images.Append(r))); }, allowNone: false);
        var colors = s.Colors is { Count: > 0 } own ? own : ["#FFFFFF"];
        for (int k = 0; k < colors.Count; k++)
        {
            int i = k;
            JsonArray With(string hex) => Images(colors.Select((x, j) => j == i ? hex : x));
            sheet.ColorField(UiText.T("scenery.color", new { n = i + 1 }), s.Colors == null ? null : colors[i], colors[i], hex => Apply("colors", With(hex)),
                hex => live(hex == null ? null : Ops.Of(("colors", With(hex)))));
        }
        sheet.Buttons((T("scenery.color.add"), () => Apply("colors", Images(colors.Append(colors[^1]))), true, null), (T("scenery.color.remove"), () => Apply("colors", Images(colors.SkipLast(1))), colors.Count > 1, null));
        sheet.NumberField(T("scenery.amount"), s.Amount, N(kind.Amount), v => Apply("amount", v));
        var size = s.Size ?? [kind.SizeMin, kind.SizeMax];
        sheet.NumberField(T("scenery.sizeMin"), s.Size?[0], N(kind.SizeMin), v => Apply("size", Pair(v ?? kind.SizeMin, Math.Max(v ?? kind.SizeMin, size[1]))));
        sheet.NumberField(T("scenery.sizeMax"), s.Size?[1], N(kind.SizeMax), v => Apply("size", Pair(Math.Min(v ?? kind.SizeMax, size[0]), v ?? kind.SizeMax)));
        sheet.SliderField(T("scenery.opacity"), s.Opacity ?? 1, 0, 1, 0.05, _ => { }, v => Apply("opacity", v == 1 ? null : v));
        sheet.SliderField(T("scenery.twinkle"), s.Twinkle ?? 0, 0, 1, 0.05, _ => { }, v => Apply("twinkle", v == 0 ? null : v));

        sheet.Section(T("scenery.move"));
        var speed = s.Speed ?? kind.Speed;
        sheet.NumberField(T("scenery.speed.x"), s.Speed?.X, N(kind.Speed.X), v => Apply("speed", Pair(v ?? kind.Speed.X, speed.Y)));
        sheet.NumberField(T("scenery.speed.y"), s.Speed?.Y, N(kind.Speed.Y), v => Apply("speed", Pair(speed.X, v ?? kind.Speed.Y)));
        sheet.SliderField(T("scenery.variation"), s.Variation ?? kind.Variation, 0, 1, 0.05, _ => { }, v => Apply("variation", v == kind.Variation ? null : v));
        sheet.NumberField(T("scenery.sway"), s.Sway, N(kind.Sway), v => Apply("sway", v));
        Parallax(sheet, s.Parallax, v => Apply("parallax", v));

        sheet.Section(T("scenery.area"));
        sheet.Check(T("scenery.area.use"), s.Area != null, null, on =>
        {
            var g = project.Map.Ground?.Rect ?? new GroundSpec().Rect;
            Apply("area", on ? new JsonArray(g.Select(x => (JsonNode)x).ToArray()) : null);
        });
        for (int k = 0; k < (s.Area?.Length ?? 0); k++)
        {
            int i = k;
            sheet.NumberField(T("scenery.area." + i), s.Area![i], null, v => { if (v is { } x) Apply("area", new JsonArray(s.Area.Select((a, j) => (JsonNode)(j == i ? x : a)).ToArray())); });
        }
    }

    static JsonArray Pair(double a, double b) => new(a, b);

    /// <summary>パララックスの割合（どちらも 0 なら、書かない）</summary>
    public static void Parallax(PropertySheet sheet, Offset? now, Action<JsonNode?> apply)
    {
        var p = now ?? default;
        void Set(double x, double y) => apply(x == 0 && y == 0 ? null : Pair(x, y));
        sheet.SliderField(T("parallax.x"), p.X, -1, 1, 0.01, _ => { }, v => Set(v, p.Y));
        sheet.SliderField(T("parallax.y"), p.Y, -1, 1, 0.01, _ => { }, v => Set(p.X, v));
    }
}
