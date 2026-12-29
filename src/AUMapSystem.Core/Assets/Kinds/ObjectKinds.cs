using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

sealed class ObjectKind() : AssetKind("objects", "AssetCatalog.KindName.5")
{
    protected override IReadOnlyList<AssetField> OwnFields { get; } =
    [
        new("image", AssetField.File), new("ppu", AssetField.Number), new("pivot", "[x, y]"), new("layer", AssetField.Text, "back", "just", "front"),
        new("collider", "[[x, y]]"), new("shadow", "[[x, y]]"), new("frontMask", AssetField.File), new("console", "ConsoleSpec") { Model = typeof(ConsoleSpec) },
        new("device", "{kind, activeImage, \u2026DeviceSpec}") { Model = typeof(DeviceSpec) }, new("animation", "ObjectAnimation") { Model = typeof(ObjectAnimation) },
        new("particles", AssetField.Json), new("vent", AssetField.Json),
    ];
    public override bool AllowsFolders => true;
    public override JsonObject Template() => new() { ["ppu"] = 100, ["pivot"] = new JsonArray(0.5, 0.5) };
    public override string? Preview(AssetPack pack, JsonObject def) => AssetCatalog.ImageOf(pack, def["image"]);

    internal override void Check(AssetCheck c)
    {
        if (!c.Has("image")) c.Missing("image");
        c.Positive("ppu");
        if (c.Def[ObjectAnimation.Key] != null && !CheckAnimation(c)) return;
        if (c.Def["device"] is { } device && !DeviceInfo.ValidDefault(device)) c.Invalid("device");
    }

    /// <summary>動き。コマの画像の大きさを比べられなければ false</summary>
    static bool CheckAnimation(AssetCheck c)
    {
        if (ObjectAnimation.Of(c.Def) is not { } motion) { c.Invalid(ObjectAnimation.Key); return false; }
        foreach (var (key, value) in motion.Invalid()) c.Invalid($"{ObjectAnimation.Key}/{key}", value);
        if ((string?)c.Def["image"] is not { } still || c.Pack.ImageSize(still) is not var (w, h)) return false;
        for (int i = 0; i < (motion.Frames?.Count ?? 0); i++)
            if (c.Pack.ImageSize(motion.Frames![i]) is var (fw, fh) && (fw, fh) != (w, h))
                c.Add(DiagnosticCode.AssetFrameSize, $"{ObjectAnimation.Key}/frames/{i}", new { asset = c.Asset, image = motion.Frames[i], size = $"{fw}×{fh}", still, expected = $"{w}×{h}" });
        return true;
    }

    public override void Describe(AssetEntry e, JsonObject into) => (into["console"], into["device"]) = (e.Def?["console"] != null, (string?)e.Def?["device"]?["kind"]);
}

sealed class TaskKind() : AssetKind("tasks", "AssetCatalog.KindName.6")
{
    protected override IReadOnlyList<AssetField> OwnFields { get; } =
    [
        new("map", AssetField.Text, "Skeld", "MiraHQ", "Polus", "Airship", "Fungle"), new("mapId", AssetField.Number), new("task", AssetField.Text),
        new("taskType", AssetField.Text), new("length", AssetField.Text, "common", "long", "short"), new("maxStep", AssetField.Number), new("minigame", AssetField.Text),
        new("class", AssetField.Text),
    ];
    public override bool AllowsFolders => true;
    public override JsonObject Template() => new() { ["map"] = "Skeld", ["mapId"] = 0, ["task"] = "", ["taskType"] = "", ["length"] = "short", ["maxStep"] = 1 };
    internal override void Check(AssetCheck c) { foreach (var key in new[] { "map", "task", "taskType" }) if (!c.Has(key)) c.Missing(key); }
}

/// <summary>タスクの画面。base（もとのミニゲーム）か、class（プラグインの型）を決めるまで使えない</summary>
sealed class MinigameKind() : AssetKind(MinigameInfo.Section, "asset.kind.minigame")
{
    protected override IReadOnlyList<AssetField> OwnFields { get; } =
    [
        new("base", AssetField.Text), new("images", "{string: file}"), new("class", AssetField.Text), new("prefab", AssetField.Text), new("plugin", AssetField.Text),
        new("sprites", AssetField.Json),
    ];
    public override string? Preview(AssetPack pack, JsonObject def) =>
        AssetCatalog.ImageOf(pack, (def["images"] as JsonObject)?.FirstOrDefault().Value) ?? AssetCatalog.ImageOf(pack, LargestSprite(def));

    /// <summary>ゲームのミニゲームの、いちばん大きいスプライト（たいてい土台の画像）</summary>
    static JsonNode? LargestSprite(JsonObject def) => (def["sprites"] as JsonObject)?.Select(s => s.Value!).MaxBy(s => (int)s["size"]![0]! * (int)s["size"]![1]!)?["image"];

    internal override void Check(AssetCheck c) { if (!c.Has("base") && !c.Has("class")) c.Missing("base"); }
}

/// <summary>メッシュアセット: 塗りつぶしの面を持つ物</summary>
abstract class MeshKind(string section, string nameKey) : AssetKind(section, nameKey)
{
    protected static JsonObject Faces(string? color)
    {
        var def = new JsonObject();
        MeshAssets.WriteFaces(def, [MeshAssets.NewFace(color)]);
        return def;
    }

    protected abstract bool Jitters { get; }

    internal override void Check(AssetCheck c)
    {
        if (MeshAssets.Check(c.Def, Jitters) is not { } wrong) return;
        if (wrong == "faces" && c.Def["faces"] is not JsonArray { Count: > 0 }) c.Missing("faces");
        else c.Invalid(wrong);
    }
}

sealed class ScatterBrushKind() : MeshKind(MeshAssets.BrushSection, "asset.kind.scatterBrush")
{
    protected override IReadOnlyList<AssetField> OwnFields { get; } =
    [
        new("faces", "[MeshFace]") { Model = typeof(MeshFace) }, new("jitter", AssetField.Number),
    ];
    protected override bool Jitters => true;

    /// <summary>色は、散布の色を使う</summary>
    public override JsonObject Template()
    {
        var def = Faces(null);
        def["jitter"] = 0.15;
        return def;
    }
}

sealed class MeshStampKind() : MeshKind(MeshAssets.StampSection, "asset.kind.meshStamp")
{
    protected override IReadOnlyList<AssetField> OwnFields { get; } =
    [
        new("faces", "[MeshFace]") { Model = typeof(MeshFace) },
    ];
    protected override bool Jitters => false;
    public override JsonObject Template() => Faces("#5A4068");
}
