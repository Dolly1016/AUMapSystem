namespace AUMapSystem.Core;

/// <summary>マップのファイルの検査（建物・装置・移動装置は、別の検査で見る）</summary>
static class MapValidator
{
    public static void Settings(FileCheck c)
    {
        var map = c.Project.Map;
        c.Sounds(SoundUses.Of(map.Sounds), "/sounds");
        c.Ambients(map.Sounds?.Ambients, "/sounds/ambients");
        c.Ambients(map.Sounds?.OutdoorAmbients, "/sounds/outdoorAmbients");
        Style(c, map.Style);
        foreach (var (k, color) in (map.Ground?.Floor.Value?.Colors ?? new()).Index()) c.Color(color, $"/ground/floor/colors/{k}");
        c.Color(map.Ground?.Wall.Value?.Color, "/ground/wall/color");
        Backgrounds(c);
        c.Color(map.BackgroundColor, "/backgroundColor");
        Scenery(c);
        Placements(c);
        Rooms(c);
        c.DoorOpening(map.DoorOpening, map.DoorCloseSeconds, "/doorOpening", "/doorCloseSeconds");
        Spawn(c);
    }

    static void Style(FileCheck c, MapStyle? style)
    {
        (string? Reference, PatternPlace Place, string Key)[] patterns =
        [
            (style?.Patterns?.Floor, PatternPlace.Floor, "floor"), (style?.Patterns?.Wall, PatternPlace.InnerWall, "wall"),
            (style?.Patterns?.Exterior, PatternPlace.OuterWall, "exterior"), (style?.Patterns?.Passage, PatternPlace.Floor, "passage"),
        ];
        foreach (var (reference, place, key) in patterns) c.PatternRole(reference, place, "/style/patterns/" + key);
        c.Asset(style?.Themes?.Map, AssetThemes.Section, "/style/themes/map");
        c.Asset(style?.Themes?.Building, AssetThemes.Section, "/style/themes/building");
        foreach (var (reference, _, key) in patterns) c.Asset(reference, AssetKind.Pattern.Section, "/style/patterns/" + key);
        if (!WallKinds.Known(style?.Wall?.Kind)) c.Add(DiagnosticCode.WallKindUnknown, "/style/wall/kind", new { kind = style!.Wall!.Kind });
        c.Color(style?.Colors?.Cap, "/style/colors/cap");
        c.Color(style?.Colors?.Line, "/style/colors/line");
    }

    // ---------------------------------------------------------------- 背景・景色

    static void Backgrounds(FileCheck c)
    {
        var ids = new HashSet<string>();
        foreach (var (k, bg) in (c.Project.Map.Backgrounds ?? new()).Index())
        {
            string ptr = $"/backgrounds/{k}";
            if (!ids.Add(Names.Normalize(bg.Id))) c.Add(DiagnosticCode.BackgroundIdDuplicate, ptr + "/id", new { id = bg.Id });
            Shape(c, bg.Shape, ptr + "/shape");
            foreach (var (h, hole) in (bg.Holes ?? new()).Index()) Shape(c, hole, $"{ptr}/holes/{h}");
            c.Color(bg.Color, ptr + "/color");
            c.Color(bg.Outline?.Color, ptr + "/outline/color");
            c.AreaSounds(bg.Sounds, ptr + "/sounds");
            c.Parallax(bg.Parallax, bg.Outdoor == null, bg.Id, ptr);
            Paint(c, bg, ptr);
        }
    }

    static void Shape(FileCheck c, ShapeSpec s, string pointer) { if (s.Problem() is { } error) c.Add(DiagnosticCode.ShapeInvalid, pointer, new { error }); }

    /// <summary>背景の描き込み</summary>
    static void Paint(FileCheck c, BackgroundSpec bg, string pointer)
    {
        var before = new List<string>();
        foreach (var (i, q) in (bg.Paint ?? new()).Index())
        {
            string ptr = $"{pointer}/paint/{i}";
            if (q.Problem(before) is { } error) c.Add(DiagnosticCode.PaintInvalid, ptr, new { id = bg.Id, index = i + 1, error });
            c.Color(q.Color, ptr + "/color");
            c.Color(q.Rim?.Color, ptr + "/rim/color");
            foreach (var (k, color) in (q.Colors ?? new()).Index()) c.Color(color, $"{ptr}/colors/{k}");
            if (q.Id != null) before.Add(q.Id);
            c.Asset(q.Brush, MeshAssets.BrushSection, ptr + "/brush");
            c.Asset(q.Stamp, MeshAssets.StampSection, ptr + "/stamp");
            if (q.Kind == "scatter" && q.Mask is { Image.Length: > 0 } mask && !c.Project.Files.Exists(mask.Image))
                c.Add(DiagnosticCode.PaintMaskMissing, ptr + "/mask/image", new { id = bg.Id, index = i + 1, path = mask.Image });
        }
    }

    static void Scenery(FileCheck c)
    {
        var ids = new HashSet<string>();
        foreach (var (k, s) in (c.Project.Map.Scenery ?? new()).Index())
        {
            if (!ids.Add(Names.Normalize(s.Id))) c.Add(DiagnosticCode.SceneryIdDuplicate, $"/scenery/{k}/id", new { id = s.Id });
            foreach (var (key, value) in s.Invalid()) c.Add(DiagnosticCode.SceneryInvalid, $"/scenery/{k}/{key}", new { name = Named.SceneryLabel(s), key, value = ModelJson.ToNode(value)?.ToJsonString() ?? "" });
            foreach (var (i, image) in (s.Images ?? new()).Index()) c.Asset(image, AssetKind.Object.Section, $"/scenery/{k}/images/{i}");
        }
    }

    // ---------------------------------------------------------------- 建物の配置・部屋・スポーン

    static void Placements(FileCheck c)
    {
        var ids = new HashSet<string>();
        var placed = new Dictionary<string, int>();   // 建物のファイル（正規化したパス）→ 最初に置いた buildings の番号
        foreach (var (i, pl) in c.Project.Map.Buildings.Index())
        {
            if (!ids.Add(Names.Normalize(pl.Id))) c.Add(DiagnosticCode.PlacementIdDuplicate, $"/buildings/{i}/id", new { id = pl.Id });
            c.UidFormat(pl.Id, Uids.Building, "ProjectValidator.Validate.5", $"/buildings/{i}/id");
            // 1 つの建物はマップに最大 1 か所
            var key = Path.GetFullPath(Path.Combine(c.Project.Root, pl.File)).ToLowerInvariant();
            if (!placed.TryAdd(key, i)) c.Add(DiagnosticCode.PlacementBuildingTwice, $"/buildings/{i}/file", new { path = pl.File, first = placed[key] });
        }
    }

    static void Rooms(FileCheck c)
    {
        var ids = new HashSet<string>();
        foreach (var (i, r) in (c.Project.Map.Rooms ?? new()).Index())
        {
            if (!ids.Add(Names.Normalize(r.Id))) c.Add(DiagnosticCode.RoomIdDuplicate, $"/rooms/{i}/id", new { id = r.Id });
            else c.UidFormat(r.Id, Uids.Room, "ProjectValidator.Validate.6", $"/rooms/{i}/id");
            c.DoorOpening(r.DoorOpening, r.DoorCloseSeconds, $"/rooms/{i}/doorOpening", $"/rooms/{i}/doorCloseSeconds");
        }
    }

    /// <summary>スポーン地点: 半径と、どの人数でも並ぶ位置が地面（ground.rect）の中か</summary>
    static void Spawn(FileCheck c)
    {
        var map = c.Project.Map;
        if (map.Spawn is { } spawn && (spawn.Radius < 0 || !double.IsFinite(spawn.Radius)))
        {
            c.Add(DiagnosticCode.SpawnRadiusInvalid, "/spawn/radius", new { value = spawn.Radius });
            return;
        }
        var ground = (map.Ground ?? new GroundSpec()).Rect;
        bool Outside(WorldPoint q) => ground.Length < 4 || q.X < ground[0] || q.Y < ground[1] || q.X > ground[2] || q.Y > ground[3];
        foreach (var (key, pointer, name) in new[] { (Spawns.InitialKey, "/spawn/center", "spawn.initial"), (Spawns.MeetingKey, map.Spawn?.Meeting != null ? "/spawn/meeting" : "/spawn/center", "spawn.meeting") })
        {
            var center = Spawns.CenterOf(map, key);
            int players = Enumerable.Range(1, Spawns.MaxPlayers).FirstOrDefault(n => Spawns.Positions(center, Spawns.Radius(map), n).Any(Outside));
            if (players > 0) c.Add(DiagnosticCode.SpawnOutsideGround, pointer, new { spawn = UiText.T(name), players });
        }
    }

    // ---------------------------------------------------------------- タスク

    public static void Tasks(FileCheck c)
    {
        var p = c.Project;
        (List<TaskRef>? List, string Key)[] lists = [(p.Map.Tasks?.Common, "common"), (p.Map.Tasks?.Long, "long"), (p.Map.Tasks?.Short, "short")];
        var seen = new HashSet<string>();
        foreach (var (list, key) in lists)
            foreach (var (i, t) in (list ?? new()).Index())
            {
                string ptr = $"/tasks/{key}/{i}";
                c.Asset(t.Task, AssetKind.Task.Section, ptr);
                c.Asset(t.Minigame, MinigameInfo.Section, ptr);
                c.TaskType(t.TaskType, ptr);
                if (t.TaskType != null && p.AssetType(AssetKind.Task.Section, t.Task)?.Def["taskType"]?.ToString() is { } original && original != t.TaskType && GameTypes.FixedTaskTypes.Contains(original))
                    c.Add(DiagnosticCode.TaskTypeFixed, ptr, new { task = t.Task, taskType = t.TaskType, original });
                if (!seen.Add(Names.Normalize(t.Task) + "|" + t.TaskType)) c.Add(DiagnosticCode.TaskDuplicate, ptr, new { task = t.Task });
                if (t.StartAt != null && !GameTypes.SystemTypes.Contains(t.StartAt) && p.Map.Definition?.SystemTypes?.Any(x => x.Name == t.StartAt) != true)
                    c.Add(DiagnosticCode.TaskStartAtUnknown, ptr, new { task = t.Task, startAt = t.StartAt });
            }
        if (seen.Count == 0) return;
        // タスクを使うマップなのに、1 つも無い種類
        foreach (var (list, key) in lists)
            if (list is not { Count: > 0 }) c.Add(DiagnosticCode.TaskListEmpty, "/tasks", new { list = UiText.T("task.list." + key) });
    }
}
