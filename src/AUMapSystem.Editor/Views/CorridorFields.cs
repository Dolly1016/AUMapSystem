using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>インスペクタの、通路の設定の欄: 幅・端ごとの幅と通行口の床の長さ・枠・床。変えたいときは apply に、corridor.set の set の中身を渡す</summary>
sealed class CorridorFields(PropertySheet sheet, MapProject project, LinkOutline o, Action<JsonObject> apply)
{
    static string T(string key) => UiText.T(key);

    public void Show()
    {
        sheet.Section(T("InspectorPanel.Path.1"));
        sheet.NumberField(T("InspectorPanel.Path.5"), o.Width, T("property.auto"), v => apply(Ops.Of(("width", v))));
        for (int i = 0; i < o.Ends.Count; i++)
        {
            int k = i;
            var end = o.Ends[k];
            var building = Named.BuildingLabel(project, end.Building);
            sheet.Section(end.Door != null && Named.Building(project, end.Building) is { } room
                ? UiText.T("InspectorPanel.Path.2", new { building, door = Named.DoorLabel(room.Building, end.Door) }) : building);
            if (end.Door != null) continue;   // 幅は、ドアの種類で決まる
            void Set(LinkEnd changed) => apply(Ops.Of(("ends", Ops.Value(o.Ends.Select((e, j) => j == k ? changed : e).ToList()))));
            sheet.NumberField(T("inspector.corridor.endWidth"), end.Width, o.Width is { } w ? PropertySheet.N(w) : T("property.auto"), v => Set(end with { Width = v }));
            sheet.NumberField(T("inspector.corridor.reach"), end.Reach, T("property.auto"), v => Set(end with { Reach = v }));
        }
        Frames();
    }

    /// <summary>床のパターンと、床を描くスクリプトのプロパティ。apply には、corridor.set の set の中身を渡す</summary>
    public static void Floor(PropertySheet sheet, MapProject project, Building b, Action<JsonObject> apply)
    {
        var floor = b.Interior?.Regions?.Default?.Floor;
        var usual = AssetThemes.FloorOf(project, b);
        void Set(params (string, JsonNode?)[] values) => apply(Ops.Of(("floor", Ops.Of(values))));
        sheet.Section(T("floor.exists"));
        sheet.AssetField(T("BuildingEditPanel.FloorFields.3"), floor?.Pattern, usual == null ? null : UiText.T("theme.inherited", new { value = AssetCatalog.Label(project, usual) }), AssetPurpose.FloorPattern, project, r => Set(("pattern", r), ("values", null)));
        if ((floor?.Pattern ?? usual) is { } used) ScriptFields.Used(sheet, project, "patterns", used, [floor?.Values], v => Set(("values", v)));
    }

    void Frames()
    {
        JsonObject Frame(params (string, JsonNode?)[] values) => Ops.Of(("frames", Ops.Of(values)));
        var f = o.Frames;
        sheet.Section(T("asset.kind.frame"));
        sheet.AssetField(T("asset.kind.frame"), f?.Type, null, AssetPurpose.FrameType, project, r => apply(r == null ? Ops.Of(("frames", null)) : Frame(("type", r), ("values", null))));
        if (f == null) return;
        sheet.NumberField(T("inspector.corridor.spacing"), f.Spacing, T("property.none"), v => apply(Frame(("spacing", v))));
        sheet.Check(T("inspector.corridor.ends"), f.Ends != false, null, on => apply(Frame(("ends", on ? null : false))));
        if (o.Ends.Count > 2) sheet.Check(T("inspector.corridor.branches"), f.Branches != false, null, on => apply(Frame(("branches", on ? null : false))));
        ScriptFields.Used(sheet, project, FrameStyle.Section, f.Type, [f.Values], v => apply(Frame(("values", v))));
    }
}
