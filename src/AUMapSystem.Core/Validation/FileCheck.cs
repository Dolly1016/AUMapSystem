using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>ファイル 1 つの検査: 診断の書き方と、マップと建物のどちらにもある値の検査</summary>
sealed class FileCheck(MapProject project, DiagnosticLog log, string file)
{
    readonly Dictionary<string, AssetPack> packs = project.Packs.ToDictionary(x => Names.Normalize(x.Id));
    readonly HashSet<string> rooms = (project.Map.Rooms ?? new()).Select(r => Names.Normalize(r.Id)).ToHashSet();

    public MapProject Project => project;
    public DiagnosticLog Log => log;
    public string File => file;
    public FileCheck For(string other) => new(project, log, other);

    public void Add(DiagnosticCode code, string pointer, object? values = null) => log.Add(code, file, pointer, values);

    // ---------------------------------------------------------------- UID と参照

    /// <summary>UID がこの種類の形か</summary>
    public void UidFormat(string id, char kind, string what, string pointer) { if (!Uids.IsUid(id, kind)) Add(DiagnosticCode.UidFormat, pointer, new { what = UiText.T(what), id, kind }); }

    /// <summary>マップの rooms[] にある部屋か</summary>
    public bool KnownRoom(string room) => rooms.Contains(Names.Normalize(room));
    public void Room(string? room, string pointer) { if (room != null && !KnownRoom(room)) Add(DiagnosticCode.RefRoomUnknown, pointer, new { room }); }

    public void TaskType(string? type, string pointer)
    {
        if (type != null && !GameTypes.TaskTypes.Contains(type) && project.Map.Definition?.TaskTypes?.Any(x => x.Name == type) != true) Add(DiagnosticCode.ConsoleTaskTypeUnknown, pointer, new { taskType = type });
    }

    // ---------------------------------------------------------------- アセット

    /// <summary>アセットの参照（"パックの id/アセットの UID"）</summary>
    public void Asset(string? reference, string section, string pointer)
    {
        if (reference == null) return;
        if (Names.SplitAssetRef(reference) is not var (pack, name)) { Add(DiagnosticCode.AssetRefFormat, pointer, new { reference }); return; }
        if (AssetPack.IsPrivate(name)) { Add(DiagnosticCode.AssetPrivateRef, pointer, new { reference }); return; }
        if (!packs.TryGetValue(Names.Normalize(pack), out var pk))
        {
            if (project.Map.Assets?.Packs.Any(x => Names.Same(x.Id, pack)) != true) Add(DiagnosticCode.AssetPackNotListed, pointer, new { reference, pack });
            return;   // 書いてあるが見つからないパックは、読み込みのときに知らせている
        }
        if (!Uids.IsUid(name, Uids.Asset))
            Add(DiagnosticCode.AssetRefByName, pointer, new { reference, name = pk.Find(section, name)?.Uid is { } u ? $"{pk.Id}/{u}" : UiText.T("ProjectValidator.Validate.1") });
        else if (pk.Find(section, name) == null)
            Add(DiagnosticCode.AssetTypeUnknown, pointer, new { reference, pack = pk.Id, version = pk.Version });
    }

    /// <summary>スクリプトで描くアセットの参照と、そのプロパティの値</summary>
    public void Scripted(string section, string? reference, Dictionary<string, JsonNode?>? values, string pointer, string key = "type")
    {
        Asset(reference, section, $"{pointer}/{key}");
        if (values == null || project.Asset(section, reference) is not { } a) return;
        foreach (var name in ScriptProperties.Of(a.Pack, section, a.Item.Def).Invalid(values))
            Add(DiagnosticCode.ScriptValueInvalid, $"{pointer}/values/{name}", new { asset = $"{a.Pack.Id}/{a.Item.Name}", key = name, value = values[name]?.ToJsonString() ?? "" });
    }

    /// <summary>パターンの種別が、使う所（役割）に合うか</summary>
    public void PatternRole(string? reference, PatternPlace place, string pointer)
    {
        if (project.AssetType(AssetKind.Pattern.Section, reference) is not { } t) return;
        var use = PatternUses.Of(t.Def);
        if (PatternUses.Known(use) && !PatternUses.Fits(use, place.Role)) Add(DiagnosticCode.PatternUseMismatch, pointer, new { pattern = reference, use = PatternUses.Name(use), place = UiText.T(place.NameKey) });
    }

    /// <summary>パターンの参照と、その種別</summary>
    public void Pattern(string? reference, PatternPlace place, string pointer)
    {
        Asset(reference, AssetKind.Pattern.Section, pointer);
        PatternRole(reference, place, pointer);
    }

    // ---------------------------------------------------------------- 値

    public void Color(string? color, string pointer) { if (color != null && !MapColor.TryParse(color, out _)) Add(DiagnosticCode.MapColorInvalid, pointer, new { color }); }

    public void Parallax(Offset? value, bool allowed, string name, string pointer)
    {
        if (value is not { } v) return;
        if (!ScenerySpec.Valid(v)) Add(DiagnosticCode.ParallaxInvalid, pointer + "/parallax", new { name, value = $"[{v.X}, {v.Y}]" });
        else if (!allowed) Add(DiagnosticCode.ParallaxNotAllowed, pointer + "/parallax", new { name });
    }

    /// <summary>ドアサボタージュ: 開け方と、閉まっている秒数</summary>
    public void DoorOpening(string? opening, double? seconds, string openingPointer, string secondsPointer)
    {
        if (!DoorOpenings.Known(opening)) Add(DiagnosticCode.DoorOpeningUnknown, openingPointer, new { value = opening });
        if (!DoorOpenings.ValidSeconds(seconds)) Add(DiagnosticCode.DoorCloseSecondsInvalid, secondsPointer, new { value = seconds });
    }

    /// <summary>前面マスク（オブジェクトと柵）</summary>
    public void FrontMask(FrontMask? m, string pointer)
    {
        if (m == null) return;
        if (!ObjectShapeUses.Known(m.Use)) Add(DiagnosticCode.FrontMaskUseUnknown, pointer + "/frontMask/use", new { value = m.Use });
        else if (m.Use == ObjectShapeUses.Custom && (m.Image == null || !project.Files.Exists(m.Image)))
            Add(DiagnosticCode.FrontMaskImageInvalid, pointer + "/frontMask/image", new { image = m.Image ?? "", error = UiText.T("ObjectsBuilder.Build.3") });
        if (!FrontMaskDepths.Known(m.Depth) || m.Depth == FrontMaskDepths.At && m.Y == null) Add(DiagnosticCode.FrontMaskDepthInvalid, pointer + "/frontMask/depth", new { value = m.Depth });
    }

    // ---------------------------------------------------------------- 音

    public void Sounds(IEnumerable<(string? Reference, string Section, string Pointer)> uses, string pointer)
    {
        foreach (var (reference, section, at) in uses) Asset(reference, section, pointer + at);
    }

    public void Ambients(List<AmbientUse>? uses, string pointer)
    {
        foreach (var (i, use) in (uses ?? new()).Index())
        {
            if (use.Volume is < 0 or > AmbientInfo.MaxVolume) Add(DiagnosticCode.AmbientValueInvalid, $"{pointer}/{i}/volume", new { key = "volume", value = use.Volume });
            if (use.Distance is <= 0) Add(DiagnosticCode.AmbientValueInvalid, $"{pointer}/{i}/distance", new { key = "distance", value = use.Distance });
        }
    }

    public void AreaSounds(AreaSounds? s, string pointer)
    {
        Sounds(SoundUses.Of(s), pointer);
        Ambients(s?.Ambients, pointer + "/ambients");
    }
}

/// <summary>パターンを使う所: 合う役割（PatternUses）と、画面に出す名前</summary>
sealed record PatternPlace(string Role, string NameKey)
{
    public static readonly PatternPlace Floor = new(PatternUses.Floor, "ProjectValidator.Validate.2"), InnerWall = new(PatternUses.InnerWall, "ProjectValidator.Validate.3"),
        OuterWall = new(PatternUses.OuterWall, "ProjectValidator.Validate.4"), Partition = new(PatternUses.InnerWall, "ProjectValidator.Validate.9");
}
