namespace AUMapSystem.Core;

/// <summary>装置・サボタージュ・ミニゲームの、参照と値の検査。コンソール・カメラの数と、ベントの位置は、生成のときに確かめる</summary>
static class DeviceValidator
{
    /// <summary>置いた装置 1 つの設定</summary>
    public static void Object(FileCheck c, PlacedObject o, string pointer)
    {
        if (Devices.Known(o.Device) && o.Device != null && o.Console != null) c.Add(DiagnosticCode.DeviceWithConsole, pointer + "/console", new { id = o.Id, device = UiText.T("device." + o.Device) });
        if (o.DeviceSettings is { } s && Devices.Kind(o.Device) is { } kind)
            foreach (var (key, value) in kind.Invalid(s)) c.Add(DiagnosticCode.DeviceSettingInvalid, pointer + "/deviceSettings/" + key, new { id = o.Id, device = kind.Name, key, value });
    }

    public static void Validate(FileCheck c)
    {
        var p = c.Project;
        foreach (var x in Devices.Placed(p).Where(x => x.Object.Device == Devices.EmergencyButton).Skip(1)) c.For(x.File).Add(DiagnosticCode.EmergencyButtonDuplicate, x.Pointer, new { id = x.Object.Id });
        if (!VentStyles.Known(p.Map.Vents?.Style)) c.Add(DiagnosticCode.VentStyleUnknown, "/vents/style", new { value = p.Map.Vents!.Style });
        var links = p.Map.Vents?.Links ?? new();
        var counts = new Dictionary<string, int>();
        for (int i = 0; i < links.Count; i++)
        {
            var link = links[i];
            string ptr = $"/vents/links/{i}";
            if (new[] { link.From, link.To }.FirstOrDefault(r => !IsVent(p, r)) is { } bad) c.Add(DiagnosticCode.VentLinkMissing, ptr, new { building = ObjectHost.Find(p, bad.Building)?.Name ?? bad.Building, vent = bad.Object });
            else if (link.From.Is(link.To) || links.Take(i).Any(l => l.Joins(link.From, link.To))) c.Add(DiagnosticCode.VentLinkDuplicate, ptr, new { from = Named.ObjectLabel(p, link.From), to = Named.ObjectLabel(p, link.To) });
            else
                foreach (var end in new[] { link.From, link.To })
                {
                    var key = Names.Normalize(end.Building + "/" + end.Object);
                    if ((counts[key] = counts.GetValueOrDefault(key) + 1) == Devices.MaxVentLinks + 1) c.Add(DiagnosticCode.VentTooManyLinks, ptr, new { vent = Named.ObjectLabel(p, end), max = Devices.MaxVentLinks });
                }
        }

        var kinds = new HashSet<string>();
        for (int i = 0; i < (p.Map.Sabotages?.Count ?? 0); i++)
        {
            var s = p.Map.Sabotages![i];
            string ptr = $"/sabotages/{i}";
            if (SabotageKind.Of(s.Kind) is not { } kind) { c.Add(DiagnosticCode.SabotageKindUnknown, ptr + "/kind", new { value = s.Kind, kinds = string.Join(", ", SabotageKind.All.Select(k => k.Id)) }); continue; }
            if (!kinds.Add(s.Kind)) c.Add(DiagnosticCode.SabotageKindDuplicate, ptr + "/kind", new { sabotage = kind.Name });
            if (s.Seconds is { } sec && (kind.Seconds == null || !(sec > 0) || !double.IsFinite(sec))) c.Add(DiagnosticCode.SabotageSecondsInvalid, ptr + "/seconds", new { sabotage = kind.Name, value = sec });
            if (s.Fix != null && kind.Fixes.All(f => f.Id != s.Fix)) c.Add(DiagnosticCode.SabotageFixUnknown, ptr + "/fix", new { sabotage = kind.Name, value = s.Fix, fixes = string.Join(", ", kind.Fixes.Select(f => f.Id)) });
            c.Asset(s.Minigame, MinigameInfo.Section, ptr + "/minigame");
            Fits(s.Minigame, kind.FixOf(s.Fix).MinigameClass, true, ptr + "/minigame");
        }

        foreach (var (list, key) in new[] { (p.Map.Tasks?.Common, "common"), (p.Map.Tasks?.Long, "long"), (p.Map.Tasks?.Short, "short") })
            for (int i = 0; i < (list?.Count ?? 0); i++)
                if (list![i].Minigame is { } g)
                    Fits(g, MinigameInfo.ClassOf(p, p.AssetType("tasks", list[i].Task)?.Def["minigame"]?.GetValue<string>()), false, $"/tasks/{key}/{i}");

        void Fits(string? reference, string? original, bool sabotage, string pointer)
        {
            if (p.Asset(MinigameInfo.Section, reference) is not { } a) return;   // 参照の検査で知らせている
            if (MinigameInfo.Of(p.Packs, a.Pack, a.Item) is not { } g) c.Add(DiagnosticCode.MinigameInvalid, pointer, new { minigame = a.Item.Name });
            else if (!g.Fits(original, sabotage)) c.Add(DiagnosticCode.MinigameMismatch, pointer, new { minigame = a.Item.Name, own = g.Class, original });
        }
    }

    static bool IsVent(MapProject p, ObjectRef r) => ObjectHost.Find(p, r.Building)?.Find(r.Object)?.Device == Devices.Vent;
}
