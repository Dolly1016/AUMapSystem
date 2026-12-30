using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>オブジェクトの設定（object.set で変える所）</summary>
public sealed record ObjectSettings
{
    /// <inheritdoc cref="PlacedObject.Name"/>
    public string? Name { get; init; }
    /// <inheritdoc cref="PlacedObject.Object"/>
    public string? Object { get; init; }
    /// <inheritdoc cref="PlacedObject.At"/>
    public RoomPoint? At { get; init; }
    /// <inheritdoc cref="PlacedObject.FlipX"/>
    public bool? FlipX { get; init; }
    /// <summary>描く位置。back = いつもプレイヤーより奥、just = 位置によってプレイヤーと前後する、front = いつもプレイヤーより手前、under = 背景の後ろ（屋外だけ）。書かなければアセットの値、それも無ければ just</summary>
    [Choices("back", "just", "front", "under")]
    public string? Layer { get; init; }
    /// <inheritdoc cref="PlacedObject.Collider"/>
    public ObjectShapeSpec? Collider { get; init; }
    /// <inheritdoc cref="PlacedObject.Shadow"/>
    public ObjectShapeSpec? Shadow { get; init; }
    /// <inheritdoc cref="PlacedObject.Animation"/>
    public ObjectAnimation? Animation { get; init; }
    /// <inheritdoc cref="PlacedObject.Parallax"/>
    public Offset? Parallax { get; init; }
    /// <inheritdoc cref="PlacedObject.Decontaminating"/>
    public bool? Decontaminating { get; init; }
    /// <inheritdoc cref="PlacedObject.Ambients"/>
    public List<AmbientUse>? Ambients { get; init; }
    /// <inheritdoc cref="PlacedObject.Console"/>
    public ConsoleSpec? Console { get; init; }
    /// <summary>調べる装置の種類。emergencyButton = 緊急ボタン、adminMap = アドミン、monitor = カメラの画面、camera = カメラ、vitals = バイタル。null で装置をやめる。ベントは vent.add で置く</summary>
    [Choices("emergencyButton", "adminMap", "monitor", "camera", "vitals")]
    public string? Device { get; init; }
    /// <inheritdoc cref="PlacedObject.DeviceSettings"/>
    public DeviceSpec? DeviceSettings { get; init; }
}

/// <summary>置いたオブジェクトの操作</summary>
public abstract record ObjectOperation : Operation
{
    /// <summary>置いてある建物。書かなければ屋外</summary>
    public string? Building { get; init; }
    protected override string LabelName(MapDraft draft) => draft.Host(Building).Name;
}

[Operation("object.add", "object.add.label")]
public sealed record AddObject : ObjectOperation
{
    public required string Object { get; init; }
    public required RoomPoint At { get; init; }
    public string? Name { get; init; }
    public Patch<ObjectSettings>? Set { get; init; }

    public override string Apply(MapDraft draft)
    {
        var host = draft.Host(Building);
        var asset = draft.Asset("objects", Object);
        var def = draft.Project.AssetType("objects", asset)?.Def;
        if ((string?)def?[VentStyles.AssetKey] is { } style) return Vent(draft, style);
        var device = Devices.Kind((string?)def?["device"]?["kind"])?.Id;   // アセットに既定値があれば、装置かコンソールにする
        var o = new PlacedObject
        {
            Id = Uids.New(Uids.Object, host.Objects.Select(x => x.Id)), Name = Texts.Clean(Name), Object = asset, At = Texts.Round(At),
            Device = device, Console = device == null && def?["console"] != null ? new ConsoleSpec() : null,
        };
        if (Set != null) o = SetObject.Change(draft, o, Set);
        draft.SetObjects(host, [.. host.Objects, o]);
        return o.Id;
    }

    /// <summary>ベントのアセット。見た目と音はマップで 1 種類なので、最初に置いた物に決まる</summary>
    string Vent(MapDraft draft, string style)
    {
        var now = VentStyles.Of(draft.Map);
        if (now != style)
        {
            if (Devices.Vents(draft.Project).Any()) throw new OperationException("op.error.ventStyle", new { now = UiText.T("vent.style." + now) });
            draft.Map = draft.Map with { Vents = Vents.OrNull((draft.Map.Vents ?? new()) with { Style = style == VentStyles.Skeld ? null : style }) };
        }
        return new AddVent { Building = Building, At = At, Name = Name }.Apply(draft);
    }
}

[Operation("object.set", "op.label.setObject")]
public sealed record SetObject : ObjectOperation
{
    public required string Object { get; init; }
    public required Patch<ObjectSettings> Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var host = draft.Host(Building);
        var o = draft.Object(host, Object);
        draft.SetObjects(host, host.Objects.Select(x => x == o ? Change(draft, x, Set) : x).ToList());
        Models.Forget(draft, o.Model?.Picture);
        return null;
    }

    internal static PlacedObject Change(MapDraft draft, PlacedObject o, Patch<ObjectSettings> set)
    {
        if (set.Has("flipX") && o.Device != Devices.Vent && (set.Apply(new ObjectSettings()).FlipX == true) != (o.FlipX == true)) o = TurnedObjects.Flip(o);
        var s = set.Apply(new ObjectSettings { FlipX = o.FlipX, Name = o.Name, Object = o.Object, At = o.At, Layer = o.Layer, Collider = o.Collider, Shadow = o.Shadow, Animation = o.Animation, Decontaminating = o.Decontaminating, Parallax = o.Parallax, Ambients = o.Ambients, Console = o.Console, Device = o.Device, DeviceSettings = o.DeviceSettings });
        if (o.Device == Devices.Vent && (s.Object ?? s.Layer) != null | s.FlipX == true | s.Console != null | s.Collider != null | s.Shadow != null | s.Animation != null | s.Device != o.Device | s.DeviceSettings != null) throw new OperationException("op.error.device", new { name = Named.ObjectLabel(draft.Project, o) });
        if (!ObjectLayers.Known(s.Layer)) throw new OperationException("op.error.layer", new { layer = s.Layer });
        if (s.Animation is { } move)
        {
            if (move.Frames != null) throw new OperationException("op.error.animationFrames");
            foreach (var (key, value) in move.Invalid()) throw new OperationException("op.error.animation", new { key, value = value?.ToJsonString() ?? "" });
        }
        var console = set.Has("console") && s.Console?.Room is { } room ? s.Console with { Room = draft.Room(room).Id } : s.Console;
        var (device, settings) = o.Device == Devices.Vent ? (o.Device, null) : Role(draft, o, set, s, ref console);
        bool used = console != null || device != null;
        if (used && set.Has("decontaminating") && s.Decontaminating == true) throw new OperationException("op.error.decontaminating", new { name = Named.ObjectLabel(draft.Project, o) });
        bool shifts = ObjectParallax.Allowed(o with { Layer = s.Layer, Console = console, Device = device });
        if (s.Parallax is { } shift && set.Has("parallax") && (!shifts || !ScenerySpec.Valid(shift))) throw new OperationException("op.error.parallax", new { name = Named.ObjectLabel(draft.Project, o) });
        return o with
        {
            Parallax = shifts ? s.Parallax : null,
            Decontaminating = s.Decontaminating == true && !used ? true : null,
            Name = Texts.Clean(s.Name), Model = set.Has("object") ? null : o.Model, Object = set.Has("object") && s.Object != null ? draft.Asset("objects", s.Object) : o.Object, At = Texts.Round(s.At ?? o.At),
            Layer = s.Layer, Collider = s.Collider, Shadow = s.Shadow, Animation = s.Animation == new ObjectAnimation() ? null : s.Animation, Console = console, Ambients = set.Has("ambients") ? ListEdits.OrNull(SoundReferences.Ambients(draft, s.Ambients) ?? []) : s.Ambients, Device = device, DeviceSettings = settings,
        };
    }

    /// <summary>装置とコンソールは、どちらか一方。片方にすると、もう片方をやめる。装置の種類を替えると、前の種類の設定は消す</summary>
    static (string? Device, DeviceSpec? Settings) Role(MapDraft draft, PlacedObject o, Patch<ObjectSettings> set, ObjectSettings s, ref ConsoleSpec? console)
    {
        string name = Named.ObjectLabel(draft.Project, o);
        if (s.Device != null && Devices.Kind(s.Device) == null) throw new OperationException("op.error.deviceUnknown", new { value = s.Device, kinds = string.Join(", ", Devices.Kinds.Select(k => k.Id)) });
        if (s.Device != null && console != null)
        {
            if (set.Has("device") && set.Has("console")) throw new OperationException("op.error.deviceConsole", new { name });
            if (set.Has("console")) return (null, null);
            console = null;
        }
        if (Devices.Kind(s.Device) is not { } kind) return set.Has("deviceSettings") && s.DeviceSettings != null ? throw new OperationException("op.error.noDevice", new { name }) : (null, null);
        // 種類を替えたときは、今度の操作で書いた設定だけを残す
        var settings = s.Device == o.Device ? s.DeviceSettings : set.Has("deviceSettings") ? set.Apply(new ObjectSettings()).DeviceSettings : null;
        if (settings != null)
            foreach (var (key, value) in kind.Invalid(settings)) throw new OperationException("op.error.deviceSettings", new { name, device = kind.Name, key, value });
        return (kind.Id, settings == null || ModelJson.ToNode(settings).AsObject().Count == 0 ? null : settings);
    }
}

[Operation("object.remove", "object.delete.label")]
public sealed record RemoveObject : ObjectOperation
{
    public required string Object { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var host = draft.Host(Building);
        var o = draft.Object(host, Object);
        draft.SetObjects(host, host.Objects.Where(x => x != o));
        Vents.Forget(draft, host.Building, o.Id);
        Models.Forget(draft, o.Model?.Picture);
        return null;
    }
}

/// <summary>オブジェクトを、別の建物か屋外に移す。書かなければ、マップの中の位置は変わらない。ベントのつながりは残る</summary>
[Operation("object.transfer", "object.transfer.label")]
public sealed record TransferObject : ObjectOperation
{
    public required string Object { get; init; }
    /// <summary>移す先の建物。書かなければ屋外</summary>
    public string? To { get; init; }
    /// <summary>移した後の位置（移す先の座標）</summary>
    public RoomPoint? At { get; init; }

    public override string Apply(MapDraft draft)
    {
        var (from, to) = (draft.Host(Building), draft.Host(To));
        var o = draft.Object(from, Object);
        if (from.Building == to.Building) throw new OperationException("op.error.sameHost", new { name = Named.ObjectLabel(draft.Project, o), to = to.Name });
        var at = At ?? new RoomPoint(o.At.X + from.Origin.X - to.Origin.X, o.At.Y + from.Origin.Y - to.Origin.Y);
        var ids = to.Objects.Select(x => x.Id).ToList();
        var moved = o with { Id = ids.Any(x => Names.Same(x, o.Id)) ? Uids.New(Uids.Object, ids) : o.Id, At = Texts.Round(at) };
        draft.SetObjects(from, from.Objects.Where(x => x != o));
        draft.SetObjects(to, [.. to.Objects, moved]);
        Vents.Follow(draft, new ObjectRef { Building = from.Building, Object = o.Id }, new ObjectRef { Building = to.Building, Object = moved.Id });
        return moved.Id;
    }
}
