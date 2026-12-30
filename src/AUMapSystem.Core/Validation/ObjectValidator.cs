namespace AUMapSystem.Core;

/// <summary>置いたオブジェクト（装飾・コンソール・装置）の検査。outdoor は、建物の外に置いた物</summary>
sealed class ObjectValidator(FileCheck c, bool outdoor)
{
    public void Validate(List<PlacedObject>? objects)
    {
        var ids = new HashSet<string>();
        foreach (var (i, o) in (objects ?? new()).Index())
        {
            if (!ids.Add(Names.Normalize(o.Id))) c.Add(DiagnosticCode.ObjectIdDuplicate, $"/objects/{i}/id", new { id = o.Id });
            Object(o, $"/objects/{i}");
        }
    }

    void Object(PlacedObject o, string ptr)
    {
        if (!Devices.Known(o.Device)) c.Add(DiagnosticCode.DeviceUnknown, ptr + "/device", new { value = o.Device });
        DeviceValidator.Object(c, o, ptr);
        if (o.Model is { } model && !c.Project.Files.Exists(model.File)) c.Add(DiagnosticCode.ObjectModelMissing, ptr + "/model/file", new { name = Named.ObjectLabel(c.Project, o), file = model.File });
        if (o.Model?.Unfinished == true) c.Add(DiagnosticCode.ObjectModelUnfinished, ptr + "/model", new { name = Named.ObjectLabel(c.Project, o) });
        if (o.Device != Devices.Vent && (o.Object != null || o.Model?.Unfinished != true)) c.Asset(o.Object ?? "", AssetKind.Object.Section, ptr + "/object");
        c.Sounds((o.Ambients ?? []).Select((a, k) => ((string?)a.Type, SoundAssets.Ambients, $"/{k}/type")), ptr + "/ambients");
        c.Ambients(o.Ambients, ptr + "/ambients");
        if (!ObjectLayers.Known(o.Layer)) c.Add(DiagnosticCode.ObjectLayerUnknown, ptr + "/layer", new { value = o.Layer });
        else if (o.Layer == ObjectLayers.Under && !outdoor) c.Add(DiagnosticCode.ObjectLayerUnderInBuilding, ptr + "/layer");
        foreach (var (shape, key) in new[] { (o.Collider, "collider"), (o.Shadow, "shadow") })
            if (!ObjectShapeUses.Known(shape?.Use)) c.Add(DiagnosticCode.ObjectShapeUseUnknown, $"{ptr}/{key}/use", new { value = shape!.Use });
        if (o.Decontaminating == true && (o.Console != null || o.Device != null)) c.Add(DiagnosticCode.DecontaminatingObjectUsed, ptr + "/decontaminating", new { name = Named.ObjectLabel(c.Project, o) });
        c.Parallax(o.Parallax, outdoor && ObjectParallax.Allowed(o), Named.ObjectLabel(c.Project, o), ptr);
        c.FrontMask(o.FrontMask, ptr);
        foreach (var (key, value) in o.Animation?.Invalid() ?? []) c.Add(DiagnosticCode.ObjectAnimationInvalid, $"{ptr}/animation/{key}", new { key, value = value?.ToJsonString() ?? "" });
        if (o.Animation?.Frames is { } frames) c.Add(DiagnosticCode.ObjectAnimationInvalid, ptr + "/animation/frames", new { key = "frames", value = string.Join(", ", frames) });
        if (o.Console is { } console) Console(console, ptr + "/console");
    }

    void Console(ConsoleSpec console, string ptr)
    {
        if (console.Room != null && !c.KnownRoom(console.Room)) c.Add(DiagnosticCode.ConsoleRoomUnknown, ptr + "/room", new { room = console.Room });
        foreach (var (k, type) in (console.TaskTypes ?? new()).Index()) c.TaskType(type, $"{ptr}/taskTypes/{k}");
        foreach (var (k, valid) in (console.ValidTasks ?? new()).Index()) c.TaskType(valid.TaskType, $"{ptr}/validTasks/{k}/taskType");
    }
}
