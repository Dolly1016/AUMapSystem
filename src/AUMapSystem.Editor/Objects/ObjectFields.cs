using System.Text.Json.Nodes;
using AUMapSystem.Core;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>
/// オブジェクト・ベント 1 つの設定の欄。建物エディタと、主な画面のインスペクタ（屋外）で共通。
/// 変えたいときは apply に、見出しのキーと操作（object.set。置いてある建物は、使う側が書く）を渡す
/// </summary>
public sealed class ObjectFields(PropertySheet sheet, MapProject project, PlacedObject o, Action<string, JsonObject> apply, Action delete, bool outdoor = false, Action? paintFront = null, Action? pickDepth = null)
{
    static string T(string key) => UiText.T(key);

    public void Show()
    {
        JsonObject Set(string key, JsonNode? value) => ObjectHandles.SetObject(o.Id, (key, value));
        var info = ObjectInfo.Of(project, o);
        sheet.EditableTitle(o.Name, Named.ObjectLabel(project, o with { Name = null }), T("object.title"), null, n => apply("object.rename.label", Set("name", n)));
        if (o.Device != Devices.Vent && (o.Object != null || o.Model?.Unfinished != true)) sheet.AssetField(T("object.asset"), o.Object, null, AssetPurpose.ObjectType, project, r => apply("object.asset.label", Set("object", r)), allowNone: false);
        if (o.Device != Devices.Vent)
        {
            int role = o.Console != null ? 1 : Array.FindIndex(Devices.Kinds, k => k.Id == o.Device) is var i and >= 0 ? i + 2 : 0;
            sheet.Choice(T("object.role"), [T("object.role.none"), T("object.console"), .. Devices.Kinds.Select(k => k.Name)], role, i => apply("object.role.label",
                i == 1 ? Set("console", new JsonObject()) : i >= 2 ? Set("device", Devices.Kinds[i - 2].Id) : Set(o.Console != null ? "console" : "device", null)));
        }
        ModelFields();
        sheet.Section(T("object.position"));
        sheet.NumberField("x", o.At.X, null, v => { if (v is { } x) apply("object.move.label", Set("at", Value(new RoomPoint(x, o.At.Y)))); });
        sheet.NumberField("y", o.At.Y, null, v => { if (v is { } y) apply("object.move.label", Set("at", Value(new RoomPoint(o.At.X, y)))); });

        // ベントは、見た目も動きもゲームの物なので、位置と表示名だけ
        if (o.Device == Devices.Vent)
        {
            sheet.Row(T("vent.style"), T("vent.style." + VentStyles.Of(project.Map)));
            AmbientFields();
            sheet.Button(T("vent.remove"), delete);
            return;
        }
        sheet.Section(T("object.drawing"));
        sheet.Choice(T("object.layer"), ObjectLayerChoices.Items((string?)info?.Def["layer"] ?? ObjectLayers.Just, outdoor), ObjectLayerChoices.Index(o.Layer), i => apply("object.layer.label", Set("layer", ObjectLayerChoices.Value(i))));
        FrontMaskFields(info?.Def["frontMask"] != null);
        sheet.Check(T("object.flipX"), o.FlipX == true, null, v => apply("object.flipX.label", Set("flipX", v ? true : null)));
        if (outdoor && ObjectParallax.Allowed(o)) SceneryFields.Parallax(sheet, o.Parallax, v => apply("object.parallax.label", Set("parallax", v)));
        bool washing = o.Decontaminating == true, still = washing || o.Parallax != null;
        if (!outdoor && o.Console == null && o.Device == null) sheet.Check(T("object.decontaminating"), washing, null, v => apply("object.decontaminating.label", Set("decontaminating", v ? true : null)));
        if (info != null)
        {
            sheet.Section(T("animation"));
            var usual = ObjectAnimation.Of(info.Def) ?? new();
            AnimationFields.Show(sheet, o.Animation ?? new(), washing ? usual with { Together = usual.Together ?? true } : usual, o.Console == null && o.Device == null, (key, value) => apply("animation.label", Set("animation", Of((key, value)))));
            if (!still) sheet.Section(T("object.shape"));
        }
        // 当たり判定・影: アセットの形・カスタム（キャンバスで頂点を動かす）・なし
        string[] uses = [ObjectShapeUses.Asset, ObjectShapeUses.Custom, ObjectShapeUses.None];
        string Usual(string kind) => UiText.T("asset.default", new { value = T(info?.Def[kind] is JsonArray { Count: >= 3 } ? "object.shape.exists" : "object.shape.none") });
        foreach (var (kind, shape) in still ? [] : new[] { ("collider", o.Collider), ("shadow", o.Shadow) })
            sheet.Choice(T("object." + kind), [ChoiceItem.Default(Usual(kind)), new(T("object.shape.custom")), new(T("object.shape.none"))], Array.IndexOf(uses, ObjectShapeUses.Of(shape)), i => apply($"object.{kind}.label", Set(kind, Shape(uses[i], shape, info, kind))));

        if (o.Console is { } c)
        {
            sheet.Section(T("object.console"));
            ConsoleFields(c, info?.Def["console"] as JsonObject);
        }
        if (DeviceInfo.Of(project, o) is { } device) DeviceFields(device);
        AmbientFields();
        sheet.Button(T("object.delete"), delete);
    }

    /// <summary>置いた 3D モデルの、向きと大きさ</summary>
    void ModelFields()
    {
        if (o.Model is not { } m) return;
        void Pose(string key, double? value) { if (value is { } v) apply("model.pose.label", Op("model.pose", ("object", o.Id), (key, v))); }
        sheet.Section(T("model.title"));
        sheet.Row(T("model.file"), Path.GetFileName(m.File));
        sheet.Row(T("model.state"), T(m.Unfinished ? "model.state.unfinished" : "model.state.finished"));
        sheet.NumberField(T("model.turn"), m.Turn, null, v => Pose("turn", v));
        sheet.NumberField(T("model.down"), m.Down ?? ObjectModel.UsualDown, null, v => Pose("down", v));
        sheet.NumberField(T("model.forward"), m.Forward ?? 0, null, v => Pose("forward", v));
        sheet.NumberField(T("model.left"), m.Left ?? 0, null, v => Pose("left", v));
        sheet.NumberField(T("model.height"), m.Height, null, v => Pose("height", v));
    }

    /// <summary>ここから鳴る環境音</summary>
    void AmbientFields()
    {
        sheet.Section(T("sound.section"));
        SoundFields.Ambients(sheet, project, o.Ambients ?? [], list => apply("sound.label", ObjectHandles.SetObject(o.Id, ("ambients", list.Count == 0 ? null : Value(list)))), AmbientInfo.DefaultDistance);
    }

    /// <summary>前面マスクの決め方と、塗るボタン（屋外では塗れないので、塗ってある物のほかは、カスタムを選べない）</summary>
    void FrontMaskFields(bool usual)
    {
        string[] uses = [ObjectShapeUses.Asset, ObjectShapeUses.Custom, ObjectShapeUses.None];
        sheet.Choice(T("frontMask"), [ChoiceItem.Default(UiText.T("asset.default", new { value = T(usual ? "object.shape.exists" : "object.shape.none") })),
            new(T("object.shape.custom"), Enabled: paintFront != null || o.FrontMask?.Image != null), new(T("object.shape.none"))],
            Array.IndexOf(uses, o.FrontMask?.Use ?? ObjectShapeUses.Asset), i => apply("frontMask.set.label", Op("frontMask.set", ("object", o.Id), ("use", uses[i]))));
        if (paintFront != null) sheet.Button(T("frontMask.paint"), paintFront);
        if (o.FrontMask?.Custom != null || usual && (o.FrontMask?.Use ?? ObjectShapeUses.Asset) == ObjectShapeUses.Asset)
            FrontDepthFields.Add(sheet, ("object", o.Id), o.FrontMask, o.FrontMask?.Y is { } y ? Math.Round(o.At.Y + y, 4) : null, apply, pickDepth);
    }

    /// <summary>調べる装置の設定（その種類が使う物だけ）</summary>
    void DeviceFields(DeviceInfo device)
    {
        void Set(string label, params (string, JsonNode?)[] set) => apply(label, ObjectHandles.SetObject(o.Id, ("deviceSettings", Of(set))));
        var own = o.DeviceSettings ?? new();
        bool Uses(string key) => device.Kind.Settings.Contains(key);
        if (device.Kind.Usable) sheet.Section(device.Kind.Name);
        if (Uses("screen"))
            sheet.Choice(T("device.screen"), MonitorScreens.All.Select(s => T("device.screen." + s)).ToList(), Array.IndexOf(MonitorScreens.All, device.Screen), i => Set("device.settings.label", ("screen", MonitorScreens.All[i])));
        if (Uses("usableDistance")) sheet.NumberField(T("object.console.usableDistance"), own.UsableDistance, own.UsableDistance == null ? PropertySheet.N(device.UsableDistance) : null, v => Set("device.settings.label", ("usableDistance", v)));
        if (Uses("onlyFromBelow")) sheet.Check(T("object.console.fromAbove"), !device.OnlyFromBelow, null, v => Set("device.settings.label", ("onlyFromBelow", !v)));
        if (!Uses("viewSize")) return;
        sheet.Section(T("device.view"));
        var at = device.ViewOffset;
        sheet.NumberField(T("device.view.x"), at.X, null, v => { if (v is { } x) Set("device.view.label", ("viewOffset", Value(new RoomPoint(x, at.Y)))); });
        sheet.NumberField(T("device.view.y"), at.Y, null, v => { if (v is { } y) Set("device.view.label", ("viewOffset", Value(new RoomPoint(at.X, y)))); });
        sheet.NumberField(T("device.view.size"), device.ViewSize * 2, null, v => Set("device.view.label", ("viewSize", v / 2)));
        if (own.ViewOffset != null || own.ViewSize != null) sheet.Button(T("device.view.reset"), () => Set("device.view.label", ("viewOffset", null), ("viewSize", null)));
    }

    /// <summary>当たり判定・影の形の決め方を変える。カスタムの形は、アセットの形などに戻しても残す</summary>
    static JsonNode? Shape(string use, ObjectShapeSpec? now, ObjectInfo? info, string kind)
    {
        var points = use == ObjectShapeUses.Custom && now?.Points is not { Count: >= 3 } ? FirstShape(info, kind) : now?.Points;
        return use == ObjectShapeUses.Asset && points == null ? null : Value(new ObjectShapeSpec { Use = use == ObjectShapeUses.Asset ? null : use, Points = points });
    }

    /// <summary>カスタムにしたときの、始めの形: アセットの形。無ければ、画像の下の幅いっぱい・奥行き 0.3 の四角</summary>
    static List<RoomPoint> FirstShape(ObjectInfo? info, string kind)
    {
        if (info?.Def[kind] is JsonArray { Count: >= 3 } a) return a.Select(q => new RoomPoint(q![0]!.GetValue<double>() * (info.FlipX ? -1 : 1), q[1]!.GetValue<double>())).ToList();
        double half = 0.3;
        if (info != null && info.Pack.ImageSize(info.Image) is { } size && info.Rect(size.Width, size.Height) is var r) half = Math.Round((r[2] - r[0]) / 2 / 0.05) * 0.05;
        return [new(-half, 0), new(half, 0), new(half, 0.3), new(-half, 0.3)];
    }

    /// <summary>タスクの種類の名前。サボタージュを復旧する種類は、何の復旧かを書く</summary>
    static string TaskTypeName(string type) => SabotageKind.OfTask(type) is { } k ? UiText.T("sabotage.console.type", new { name = k.Name, type }) : type;

    /// <summary>コンソールの設定（書いていない欄は、アセットの既定値を薄く出す）</summary>
    void ConsoleFields(ConsoleSpec c, JsonObject? defaults)
    {
        void Set(string key, JsonNode? value) => apply("object.console.label", ObjectHandles.SetObject(o.Id, ("console", Of((key, value)))));
        RoomChoices.Field(sheet, project, T("object.console.room"), [new(T("object.console.room.auto"))], c.Room, r => Set("room", r));

        // 受け付けるタスクの種類（書かなければアセットの既定値）
        var shown = c.TaskTypes ?? (defaults?["taskTypes"] as JsonArray)?.Select(x => (string)x!).ToList() ?? new();
        foreach (var type in shown) sheet.Button(UiText.T("object.console.taskType.remove", new { type = TaskTypeName(type) }), () => Set("taskTypes", List(shown.Where(t => t != type))));
        var known = GameTypes.TaskTypes.Concat(project.Map.Definition?.TaskTypes?.Select(t => t.Name) ?? []).Where(t => !shown.Contains(t)).OrderBy(t => SabotageKind.OfTask(t) == null).ThenBy(t => t, StringComparer.Ordinal).ToList();
        sheet.Choice(T("object.console.taskType.add"), known.Select(TaskTypeName).Prepend("").ToList(), 0, i => { if (i > 0) Set("taskTypes", List(shown.Append(known[i - 1]))); });

        sheet.NumberField(T("object.console.consoleId"), c.ConsoleId, defaults?["consoleId"]?.ToString() ?? "0", v => Set("consoleId", v is { } x ? (int)Math.Round(x) : null));
        sheet.NumberField(T("object.console.usableDistance"), c.UsableDistance, defaults?["usableDistance"]?.ToString() ?? "1", v => Set("usableDistance", v));
        // ゲームの Console は「できない」側の値を持つが、画面では、できるときにチェックを入れる
        foreach (var (text, key, value) in new[] { ("throughWalls", "checkWalls", c.CheckWalls), ("fromAbove", "onlyFromBelow", c.OnlyFromBelow), ("fromOtherRooms", "onlySameRoom", c.OnlySameRoom) }.Where(x => x.Item2 != "onlySameRoom" || !outdoor || c.Room != null))   // 屋外には部屋の範囲が無い
            sheet.Check(T("object.console." + text), !(value ?? (bool?)defaults?[key] ?? false), null, v => Set(key, !v));
    }
}
