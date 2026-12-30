using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace AUMapSystem.Editor;

/// <summary>
/// インスペクタ（主な画面の右）: 選んだ物の詳しい情報と、すぐに変えられる設定。
///   何も選んでいない   マップのアセットテーマ・色・音・ドアサボタージュ
///   建物・通路         表示名（変えられる）と、配置・輪郭・壁・ドア・領域・内部のオブジェクト
///   背景               形、色・縁・屋外（変えられる）
///   屋外のオブジェクト 建物エディタと同じ設定（変えられる）
///   移動装置           タイプ、端の位置、動き（変えられる）
///   スポーン地点       位置と半径（変えられる）
/// 変えたいときは Edited で知らせる。色を選んでいる間は、Trying で、適用する前の操作を知らせる（やめたら null）
/// </summary>
public sealed class InspectorPanel : ScrollViewer
{
    /// <summary>ScrollViewer の見た目（テンプレート）を使う</summary>
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    readonly PropertySheet sheet = new() { Margin = new Thickness(10, 8) };
    MapProject? project;
    string? shown;
    bool stale;

    internal PropertySheet Sheet => sheet;

    /// <summary>欄を確定した（見出し、操作）</summary>
    public event Action<FieldEdit, string, Func<MapProject, JsonObject>>? Edited;
    /// <summary>色を選んでいる間の、適用する前の操作（変えずに閉じたら null）</summary>
    public event Action<JsonObject?>? Trying;
    /// <summary>「編集」を押した（建物の UID か、背景の名前）</summary>
    public event Action<string>? OpenRequested;
    /// <summary>「とまとめる」を押した（残す通路、まとめる通路）</summary>
    public event Action<string, string>? MergeRequested;

    IReadOnlyList<(string A, string B)> overlaps = [];
    /// <summary>重なっている通路の組（変わったら、出している通路を出し直す）</summary>
    public void SetOverlaps(IReadOnlyList<(string A, string B)> pairs)
    {
        if (overlaps.SequenceEqual(pairs)) return;
        overlaps = pairs;
        if (shown != null) Show(project, shown);
    }

    public InspectorPanel()
    {
        Content = sheet;
        Width = 340;
        // 入力している間に読み直したマップは、入力を終えてから出す
        sheet.Finished += () => { if (stale) Dispatcher.UIThread.Post(() => { if (stale) Show(project, shown); }); };
        Show(null, null);
    }

    static string N(double v) => PropertySheet.N(v);
    static string P(double x, double y) => PropertySheet.P(x, y);
    static string P(WorldPoint p) => P(p.X, p.Y);

    /// <summary>id（建物の UID・背景の名前・スポーン地点。null なら、何も選んでいない）を出す。同じ物を入力しているか、色を選んでいる間は、終わるまで作り直さない</summary>
    public void Show(MapProject? p, string? id)
    {
        project = p;
        stale = p != null && id == shown && (sheet.ColorOpen || sheet.Typing);
        if (stale) return;
        bool same = id == shown;
        shown = id;
        sheet.Clear();
        if (p == null) sheet.Title(UiText.T("InspectorPanel.Show.1"), UiText.T("InspectorPanel.Show.2"));
        else if (id == null) { sheet.Title(UiText.T("InspectorPanel.Show.1"), UiText.T("InspectorPanel.Show.3")); ShowMap(p); }
        else if (BuildingOf(p, id) is { } lb) ShowBuilding(p, id, lb);
        else if (BackgroundOf(p, id) is { } bg) ShowBackground(p, bg);
        else if (p.Map.Underlays?.FirstOrDefault(u => Names.Same(u.Id, id)) is { } u) ShowUnderlay(p, u);
        else if (SceneryOf(p, id) is { } s) ShowScenery(p, s);
        else if (ObjectOf(p, id) is { } o) ShowObject(p, o);
        else if (TransportOf(p, id) is { } t) ShowTransport(p, t);
        else if (Spawns.IsKey(id)) ShowSpawn(p, id);
        else sheet.Title(id, UiText.T("InspectorPanel.Show.4"));
        if (same) sheet.Refocus(); else Offset = default;
    }

    /// <summary>システム（part は、選んだ構成要素）を出す。open は構成要素を建物エディタで、settings は設定のウィンドウで開く</summary>
    public void ShowSystem(MapProject p, MapSystem s, SystemPart? part, Action<SystemPart> open, Action? settings)
    {
        (project, shown, stale) = (p, null, false);
        sheet.Clear();
        Offset = default;
        sheet.Title(s.Name, MapSystems.KindName(s.Kind));
        if (s.Kind == MapSystems.Decontamination && p.RoomBuilding(s.Building!)?.Building.Interior?.Regions is { } regions
            && (s.Parts[0].Id is { } region ? regions.Items?.FirstOrDefault(r => Names.Same(r.Id, region))?.Decontamination : regions.Default?.Decontamination) is { } wash)
        {
            sheet.Row(UiText.T("decontamination.open"), N(wash.OpenSeconds ?? Decontamination.DefaultSeconds));
            sheet.Row(UiText.T("decontamination.wash"), N(wash.WashSeconds ?? Decontamination.DefaultSeconds));
        }
        if (settings != null) sheet.Button(UiText.T("devices.menu"), settings);
        sheet.Section(UiText.T("system.parts", new { n = s.Parts.Count }));
        foreach (var x in s.Parts) sheet.Row(x.Label, SystemTree.HostName(p, x), dim: part != null && x != part);
        if ((part ?? s.Parts.FirstOrDefault(x => x.Building == s.Building)) is { Building: not null } target) sheet.Button(UiText.T("HierarchyPanel.BuildingMenu.9"), () => open(target));
    }

    /// <summary>置いた建物・通路か、未配置の建物</summary>
    static LoadedBuilding? BuildingOf(MapProject p, string id) => p.Buildings.GetValueOrDefault(id) ?? p.RoomBuilding(id);
    static BackgroundSpec? BackgroundOf(MapProject p, string id) => p.Map.Backgrounds?.FirstOrDefault(b => Names.Same(b.Id, id));
    static PlacedObject? ObjectOf(MapProject p, string id) => p.Map.Objects?.FirstOrDefault(o => Names.Same(o.Id, id));

    static TransportSpec? TransportOf(MapProject p, string id) => p.Map.Transports?.FirstOrDefault(t => Names.Same(t.Id, id));

    /// <summary>「削除」を押した（屋外のオブジェクトか移動装置の UID）</summary>
    public event Action<string>? DeleteRequested;

    void ShowObject(MapProject p, PlacedObject o)
    {
        // 欄どうしが同じ物（使い道と、その設定など）を変えるので、オブジェクト 1 つを単位に、外部の変更との重なりを見る
        var edit = new FieldEdit("object", o.Id, Named.ObjectLabel(p, o), p.AumapFile, p, q => ObjectOf(q, o.Id) is { } now ? Ops.Value(now) : null);
        new ObjectFields(sheet, p, o, (label, op) => Edited?.Invoke(edit, UiText.T(label), _ => (JsonObject)op.DeepClone()), () => DeleteRequested?.Invoke(o.Id), outdoor: true).Show();
    }

    void ShowTransport(MapProject p, TransportSpec t)
    {
        var name = Named.TransportLabel(t);
        var kind = TransportKinds.Of(t.Kind);
        FieldEdit Of(Func<TransportSpec, object?> read) => new("transport", t.Id, name, p.AumapFile, p, q => TransportOf(q, t.Id) is { } now ? Ops.Value(read(now)) : null);
        var label = UiText.T("transport.edit.label", new { name });
        JsonObject Set(string key, JsonNode? value) => Ops.Op("transport.set", ("transport", t.Id), ("set", Ops.Of((key, value))));
        sheet.EditableTitle(t.Name, name, UiText.T("transport.title"), null, Field<string?>(Of(x => x.Name), label, v => Set("name", v)));
        var placed = PlacedTransport.Of(p, t);
        if (kind is { Styles.Length: > 1 })
            sheet.Choice(UiText.T("transport.style"), kind.Styles.Select(s => UiText.T($"transport.style.{kind.Id}.{s}")).ToList(), Array.IndexOf(kind.Styles, kind.StyleOf(t)),
                Field<int>(Of(x => x.Style), label, i => Set("style", i == 0 ? null : kind.Styles[i])));
        foreach (var (end, key) in new[] { (t.From, "from"), (t.To, "to") })
        {
            sheet.Section(placed?.EndName(key == "from") ?? key);
            sheet.Row(UiText.T("transport.end.host"), end.Building == null ? UiText.T("object.outdoor") : BuildingOf(p, end.Building)?.Building.DisplayName ?? end.Building);
            if (end.Building is { } host) sheet.Button(UiText.T("HierarchyPanel.BuildingMenu.9"), () => OpenRequested?.Invoke(host));
            var edit = Of(x => key == "from" ? x.From : x.To);
            JsonObject At(double x, double y) => Set(key, Ops.Of(("at", Ops.Value(new RoomPoint(x, y)))));
            sheet.NumberField("x", end.At.X, null, v => { if (v is { } x) Edited?.Invoke(edit, label, _ => At(x, end.At.Y)); });
            sheet.NumberField("y", end.At.Y, null, v => { if (v is { } y) Edited?.Invoke(edit, label, _ => At(end.At.X, y)); });
        }
        void Number(string key, double? value, double? usual, Func<TransportSpec, object?> read) =>
            sheet.NumberField(UiText.T("transport." + key), value, usual is { } u ? N(u) : null, Field<double?>(Of(read), label, v => Set(key, v)));
        if (t.Kind == TransportKinds.Zipline)
        {
            var shape = placed == null ? null : new ZiplineShape(placed);
            sheet.Section(UiText.T("transport.move"));
            Number("upSeconds", t.UpSeconds, shape?.DefaultUp, x => x.UpSeconds);
            Number("downSeconds", t.DownSeconds, shape?.DefaultDown, x => x.DownSeconds);
        }
        else if (t.Kind == TransportKinds.Platform)
        {
            sheet.Section(UiText.T("transport.move"));
            Number("stopDistance", t.StopDistance, TransportKinds.DefaultStop, x => x.StopDistance);
        }
        sheet.Button(UiText.T("transport.remove"), () => DeleteRequested?.Invoke(t.Id));
    }

    static ScenerySpec? SceneryOf(MapProject p, string id) => p.Map.Scenery?.FirstOrDefault(s => Names.Same(s.Id, id));

    void ShowScenery(MapProject p, ScenerySpec s)
    {
        var name = Named.SceneryLabel(s);
        var label = UiText.T("scenery.editLabel", new { name });
        var edit = new FieldEdit("scenery", s.Id, name, p.AumapFile, p, q => SceneryOf(q, s.Id) is { } now ? Ops.Value(now) : null);
        JsonObject Set(JsonObject set) => Ops.Op("scenery.set", ("scenery", s.Id), ("set", set.DeepClone()));
        sheet.EditableTitle(s.Name, Named.SceneryLabel(s with { Name = null }), UiText.T("scenery.title"), null, Field<string?>(edit, label, v => Set(Ops.Of(("name", v)))));
        SceneryFields.Show(sheet, p, s, set => Edited?.Invoke(edit, label, _ => Set(set)), set => Trying?.Invoke(set == null ? null : Set(set)));
    }

    /// <summary>参考画像: 位置・幅・不透明度</summary>
    void ShowUnderlay(MapProject p, UnderlaySpec u)
    {
        sheet.Title(u.Id, UiText.T("underlay.title"));
        sheet.Section(UiText.T("spawn.position"));
        FieldEdit Of(Func<UnderlaySpec, object?> read) => new("underlay", u.Id, u.Id, p.AumapFile, p, q => q.Map.Underlays?.FirstOrDefault(x => Names.Same(x.Id, u.Id)) is { } now ? Ops.Value(read(now)) : null);
        var label = UiText.T("underlay.editLabel", new { name = u.Id });
        JsonObject Set(string key, JsonNode? value) => Ops.Op("underlay.set", ("underlay", u.Id), ("set", Ops.Of((key, value))));
        sheet.NumberField("x", u.At.X, null, Field<double?>(Of(x => x.At), label, v => Set("at", Ops.Value(new WorldPoint(v ?? 0, u.At.Y)))));
        sheet.NumberField("y", u.At.Y, null, Field<double?>(Of(x => x.At), label, v => Set("at", Ops.Value(new WorldPoint(u.At.X, v ?? 0)))));
        sheet.NumberField(UiText.T("underlay.width"), u.Width, N(UnderlaySpec.DefaultWidth), Field<double?>(Of(x => x.Width), label, v => Set("width", v)));
        sheet.Section(UiText.T("underlay.look"));
        sheet.SliderField(UiText.T("underlay.opacity"), u.Opacity ?? UnderlaySpec.DefaultOpacity, 0, 1, 0.05, _ => { }, v => Field<double>(Of(x => x.Opacity), label, d => Set("opacity", d))(v));
    }

    static Button EditButton(string id, bool enabled, string? tip, Action<string> open)
    {
        var b = new Button { Content = UiText.T("InspectorPanel.Building.1"), Padding = new Thickness(10, 2), VerticalAlignment = VerticalAlignment.Center, IsEnabled = enabled };
        if (tip != null) ToolTip.SetTip(b, tip);
        b.Click += (_, _) => open(id);
        return b;
    }

    /// <summary>1 つの欄。read はこの欄が変える値、set は値を変える操作</summary>
    Action<T> Field<T>(FieldEdit edit, string label, Func<T, JsonObject> set) => v => Edited?.Invoke(edit, label, _ => set(v));

    // ---------------------------------------------------------------- マップ

    static JsonObject SetMap(string key, JsonNode? value) => Ops.Op("map.set", ("set", Ops.Of((key, value))));
    FieldEdit MapField(MapProject p, string name, Func<MapDocument, object?> read) => new("map", p.Map.Id, name, p.AumapFile, p, q => Ops.Value(read(q.Map)));

    /// <summary>色の編集ですぐに選べる色: 壁の色と縁の色</summary>
    internal static IReadOnlyList<(string Label, string Hex)> Presets(MapProject p) => [(UiText.T("inspector.capColor"), AssetThemes.CapColor(p)), (UiText.T("inspector.lineColor"), AssetThemes.LineColor(p))];

    void ShowMap(MapProject p)
    {
        sheet.Section(UiText.T("theme.kind"));
        void Theme(string key, string textKey, string labelKey, AssetPurpose purpose, Func<ThemeRefs?, string?> read) =>
            sheet.AssetField(UiText.T(textKey), read(p.Map.Style?.Themes), null, purpose, p,
                Field<string?>(MapField(p, UiText.T(labelKey), m => read(m.Style?.Themes)), UiText.T(labelKey), v => SetMap("style", Ops.Of(("themes", Ops.Of((key, v)))))));
        Theme("map", "theme.mapField", "theme.map", AssetPurpose.MapTheme, t => t?.Map);
        Theme("building", "theme.buildingField", "theme.building", AssetPurpose.BuildingTheme, t => t?.Building);

        sheet.Section(UiText.T("inspector.mapColors"));
        void Color(string key, string textKey, string theme, string fallback, Func<ColorStyle?, string?> read)
        {
            JsonObject Set(string hex) => SetMap("style", Ops.Of(("colors", Ops.Of((key, hex)))));
            sheet.ColorField(UiText.T(textKey), read(p.Map.Style?.Colors), AssetThemes.MapColor(p, theme) ?? fallback,
                Field<string>(MapField(p, UiText.T(textKey), m => read(m.Style?.Colors)), UiText.T("inspector.mapColorLabel"), Set), hex => Trying?.Invoke(hex == null ? null : Set(hex)));
        }
        Color("cap", "inspector.capColor", AssetThemes.Cap, AssetThemes.DefaultCap, c => c?.Cap);
        Color("line", "inspector.lineColor", AssetThemes.Line, AssetThemes.DefaultLine, c => c?.Line);

        sheet.ColorField(UiText.T("scenery.backgroundColor"), p.Map.BackgroundColor, null, Field<string>(MapField(p, UiText.T("scenery.backgroundColor"), m => m.BackgroundColor), UiText.T("inspector.mapColorLabel"), hex => SetMap("backgroundColor", hex)),
            hex => Trying?.Invoke(hex == null ? null : SetMap("backgroundColor", hex)), empty: "", reset: p.Map.BackgroundColor == null ? null : () => Edited?.Invoke(MapField(p, UiText.T("scenery.backgroundColor"), m => m.BackgroundColor), UiText.T("inspector.mapColorLabel"), _ => SetMap("backgroundColor", null)));

        bool floor = p.Map.Ground?.Floor is { IsSet: true } own ? own.Value != null : p.Map.Ground?.Rect != null && !SceneryInfo.UsesSky(p.Map);
        sheet.Check(UiText.T("scenery.ground"), floor, null, Field<bool>(MapField(p, UiText.T("scenery.ground"), m => m.Ground?.Floor), UiText.T("inspector.mapColorLabel"),
            on => SetMap("ground", Ops.Of(("floor", on ? Ops.Value(GroundFloor.Usual) : null)))));

        MapSoundFields(p);

        sheet.Section(UiText.T("inspector.doorSabotage"));
        bool minigame = (p.Map.DoorOpening ?? DoorOpenings.Usual) == DoorOpenings.Minigame;
        sheet.Choice(UiText.T("door.opening"), [DoorOpeningChoices.Name(DoorOpenings.Auto), DoorOpeningChoices.Name(DoorOpenings.Minigame)], minigame ? 1 : 0,
            Field<int>(MapField(p, UiText.T("door.opening"), m => m.DoorOpening), UiText.T("door.opening.label"), i => SetMap("doorOpening", i == 1 ? null : DoorOpenings.Auto)));
        if (minigame) return;
        var seconds = Field<double?>(MapField(p, UiText.T("door.closeSeconds"), m => m.DoorCloseSeconds), UiText.T("door.closeSeconds.label"), v => SetMap("doorCloseSeconds", v));
        sheet.NumberField(UiText.T("door.closeSeconds"), p.Map.DoorCloseSeconds, N(DoorOpenings.DefaultCloseSeconds), seconds);
    }

    void MapSoundFields(MapProject p) => SoundFields.Map(sheet, p, (labelKey, key, value) =>
        Edited?.Invoke(MapField(p, UiText.T(labelKey), m => (Ops.Value(m.Sounds ?? new MapSounds()) as JsonObject)?[key]), UiText.T("sound.label"), _ => SetMap("sounds", Ops.Of((key, value?.DeepClone())))));

    // ---------------------------------------------------------------- スポーン地点

    void ShowSpawn(MapProject p, string key)
    {
        bool meeting = key == Spawns.MeetingKey;
        var name = UiText.T(meeting ? "spawn.meeting" : "spawn.initial");
        var label = UiText.T("spawn.editLabel", new { name });
        sheet.Title(name);
        sheet.Section(UiText.T("spawn.position"));
        var initial = Spawns.Initial(p.Map);
        var written = meeting ? p.Map.Spawn?.Meeting : initial;
        // 会議後のスポーン地点は、書かなければ初期スポーン地点と同じ（x・y の両方を消すと、同じに戻る）
        void Axis(string axis, Func<WorldPoint, double> get, Func<(double? X, double? Y), double?, (double? X, double? Y)> put)
        {
            var edit = MapField(p, name, m => (meeting ? m.Spawn?.Meeting : Spawns.Initial(m)) is { } at ? get(at) : null);
            sheet.NumberField(axis, written is { } w ? get(w) : null, meeting ? N(get(initial)) : null, v => Edited?.Invoke(edit, label, now =>
            {
                var start = Spawns.Initial(now.Map);
                var at = meeting ? now.Map.Spawn?.Meeting : start;
                var (x, y) = put((at?.X, at?.Y), v);
                JsonNode? value = meeting && x == null && y == null ? null : Ops.Value(new WorldPoint(x ?? start.X, y ?? start.Y));
                return SetMap("spawn", Ops.Of((meeting ? "meeting" : "center", value)));
            }));
        }
        Axis("x", at => at.X, (at, v) => (v, at.Y));
        Axis("y", at => at.Y, (at, v) => (at.X, v));
        sheet.NumberField(UiText.T("spawn.radius"), p.Map.Spawn?.Radius, N(Spawns.DefaultRadius), Field<double?>(MapField(p, name, m => m.Spawn?.Radius), label, v => SetMap("spawn", Ops.Of(("radius", v)))));
    }

    // ---------------------------------------------------------------- 背景

    static string Shape(ShapeSpec s) =>
        s.Curve is { } curve ? $"{UiText.T("add.background.curve")} ({curve.Count})"
        : s.Polygon is { } polygon ? UiText.T("InspectorPanel.Shape.1", new { pgCount = polygon.Count })
        : s.Rect is { Length: 4 } r ? UiText.T("InspectorPanel.Shape.2", new { r = N(r[0]), r2 = N(r[1]), r3 = N(r[2]), r4 = N(r[3]) })
        : s.Circle is { } c ? UiText.T("InspectorPanel.Shape.3", new { y = P(c.Center), radius = N(c.Radius) }) : UiText.T("InspectorPanel.Outline.10");

    void ShowBackground(MapProject p, BackgroundSpec bg)
    {
        sheet.Title(bg.Id, UiText.T("InspectorPanel.ShowBackground.1"), EditButton(bg.Id, true, null, id => OpenRequested?.Invoke(id)));
        sheet.Section(UiText.T("InspectorPanel.ShowBackground.2"));
        sheet.Row(UiText.T("InspectorPanel.ShowBackground.2"), Shape(bg.Shape));
        foreach (var hole in bg.Holes ?? []) sheet.Row(UiText.T("InspectorPanel.ShowBackground.3"), Shape(hole));

        JsonObject Set(string key, JsonNode? value) => Ops.Op("background.set", ("background", bg.Id), ("set", Ops.Of((key, value))));
        FieldEdit Of(Func<BackgroundSpec, object?> read) => new("background", bg.Id, bg.Id, p.AumapFile, p, q => BackgroundOf(q, bg.Id) is { } now ? Ops.Value(read(now)) : null);
        void Color(string textKey, string? value, string fallback, Func<BackgroundSpec, object?> read, Func<string, JsonObject> set) =>
            sheet.ColorField(UiText.T(textKey), value, fallback, Field<string>(Of(read), UiText.T("inspector.colorLabel", new { name = bg.Id }), set), hex => Trying?.Invoke(hex == null ? null : set(hex)), Presets(p));

        sheet.Section(UiText.T("InspectorPanel.ShowBackground.4"));
        Color("InspectorPanel.ShowBackground.5", bg.Color, AssetThemes.CapColor(p), b => b.Color, hex => Set("color", hex));
        var outline = UiText.T("inspector.outlineLabel", new { name = bg.Id });
        sheet.Check(UiText.T("InspectorPanel.ShowBackground.8"), bg.Outline != null, UiText.T("inspector.outlineDraw"), Field<bool>(Of(b => b.Outline), outline, on => Set("outline", on ? new JsonObject() : null)));
        if (bg.Outline is { } line)
        {
            Color("inspector.outlineColor", line.Color, AssetThemes.LineColor(p), b => b.Outline?.Color, hex => Set("outline", Ops.Of(("color", hex))));
            sheet.NumberField(UiText.T("inspector.outlineWidth"), line.Width, N(p.Map.Style?.LineWidth ?? 0.03), Field<double?>(Of(b => b.Outline?.Width), outline, v => Set("outline", Ops.Of(("width", v)))));
        }
        var outdoor = UiText.T("inspector.outdoorLabel", new { name = bg.Id });
        sheet.Check(UiText.T("inspector.outdoor"), bg.Outdoor != null, UiText.T("inspector.outdoorOn"), Field<bool>(Of(b => b.Outdoor), outdoor, on => Set("outdoor", on ? new JsonObject() : null)));
        if (bg.Outdoor is { } o)
            sheet.Check(UiText.T("inspector.outdoorShadow"), o.Shadow != false, UiText.T("inspector.outdoorShadowOn"),
                Field<bool>(Of(b => b.Outdoor?.Shadow), outdoor, on => Set("outdoor", Ops.Of(("shadow", on ? null : false)))));
        else
        {
            sheet.Section(UiText.T("parallax"));
            SceneryFields.Parallax(sheet, bg.Parallax, value => Field<JsonNode?>(Of(b => b.Parallax), UiText.T("parallax.label", new { name = bg.Id }), v => Set("parallax", v?.DeepClone()))(value));
        }
        var step = p.Map.Sounds?.OutdoorFootstep ?? p.Map.Sounds?.Footstep;
        SoundFields.Area(sheet, p, bg.Sounds, step == null ? null : UiText.T("sound.footstep.usual", new { value = AssetCatalog.Label(p, step) }), null, Field<JsonNode?>(Of(b => b.Sounds), UiText.T("sound.label"), v => Set("sounds", v?.DeepClone())));
    }

    // ---------------------------------------------------------------- 建物・通路

    void ShowBuilding(MapProject p, string id, LoadedBuilding lb)
    {
        var b = lb.Building;
        bool room = b.Outline.IsRoom, placed = p.Buildings.ContainsKey(id);
        var edit = new FieldEdit("building", id, b.DisplayName, lb.Placement.File, p, q => BuildingOf(q, id)?.Building.Name);
        sheet.EditableTitle(b.Name, id, UiText.T(room ? "InspectorPanel.Building.4" : "InspectorPanel.Building.5"),
            EditButton(id, room, UiText.T(room ? "InspectorPanel.Building.2" : "InspectorPanel.Building.3"), k => OpenRequested?.Invoke(k)),
            name => Edited?.Invoke(edit, UiText.T("MainWindow.RenameBuilding.1", new { id = name ?? id }),
                _ => room ? Ops.Op("building.set", ("building", id), ("set", Ops.Of(("name", name)))) : Ops.Op("corridor.set", ("corridor", id), ("set", Ops.Of(("name", name))))));
        var overlapping = overlaps.Where(x => Names.Same(x.A, id) || Names.Same(x.B, id)).Select(x => Names.Same(x.A, id) ? x.B : x.A).Where(p.Buildings.ContainsKey).ToList();
        if (overlapping.Count > 0)
        {
            sheet.Section(UiText.T("inspector.corridor.overlaps"));
            sheet.Buttons(overlapping.Select(other => (MapTree.MergeText(p.Buildings[other].Building.DisplayName), (Action)(() => MergeRequested?.Invoke(id, other)), true, (string?)null)).ToArray());
        }
        if (b.Outline.AsLink() is { } corridor)
        {
            var link = new FieldEdit("building", id, b.DisplayName, lb.Placement.File, p, q => BuildingOf(q, id)?.Building.Outline is { } now ? Ops.Value(now) : null);
            new CorridorFields(sheet, p, corridor, set => Edited?.Invoke(link, UiText.T("inspector.corridor.label", new { name = b.DisplayName }), _ => Ops.Op("corridor.set", ("corridor", id), ("set", (JsonObject)set.DeepClone())))).Show();
            var floor = new FieldEdit("building", id, b.DisplayName, lb.Placement.File, p, q => BuildingOf(q, id)?.Building is { } now ? Ops.Value(now.Interior?.Regions?.Default?.Floor) : null);
            CorridorFields.Floor(sheet, p, b, set => Edited?.Invoke(floor, UiText.T("inspector.corridor.label", new { name = b.DisplayName }), _ => Ops.Op("corridor.set", ("corridor", id), ("set", (JsonObject)set.DeepClone()))));
        }
        if (!room)
        {
            var sounds = new FieldEdit("building", id, b.DisplayName, lb.Placement.File, p, q => Ops.Value(BuildingOf(q, id)?.Building.Interior?.Regions?.Default?.Sounds));
            SoundFields.Area(sheet, p, b.Interior?.Regions?.Default?.Sounds, AreaSounds.Footsteps(p, b with { Interior = null }, null) is { } step ? UiText.T("sound.footstep.usual", new { value = AssetCatalog.Label(p, step) }) : null, null,
                Field<JsonNode?>(sounds, UiText.T("sound.label"), v => Ops.Op("corridor.set", ("corridor", id), ("set", Ops.Of(("sounds", v?.DeepClone()))))));
        }
        new BuildingFacts(sheet, p, id, lb, placed).Show();
    }
}
