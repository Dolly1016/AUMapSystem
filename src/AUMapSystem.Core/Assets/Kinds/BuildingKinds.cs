using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>床と壁のパターン</summary>
sealed class PatternKind() : AssetKind("patterns", "AssetCatalog.KindName.1")
{
    public override IReadOnlyList<string> TextKeys => ["use", "image"];
    public override JsonObject Template() => new() { ["use"] = PatternUses.Floor };
    public override bool ShownInRoom(JsonObject? def) => ScriptProperties.FileOf(def) != null;

    /// <summary>既定の座標の画像（textures の中で at が default の物。無ければ最初）か image</summary>
    public override string? Preview(AssetPack pack, JsonObject def)
    {
        if (def["image"].Text() is { } image) return image;
        return PatternDims.Read(def) is not { Textures.Count: > 0 } dims ? null : (dims.Usual ?? dims.Textures[0]).Image;
    }

    internal override void Check(AssetCheck c)
    {
        if (!c.Has("image") && !c.Has("script") && c.Def["textures"] is not JsonArray { Count: > 0 }) c.Missing("image");
        if (c.Def[PatternStretch.Key] != null && PatternStretch.Of(c.Def) == null) c.Invalid(PatternStretch.Key);
        if (PatternDims.Read(c.Def) is not { } dims) return;
        for (int i = 0; i < dims.Dims.Count; i++)
            if (dims.Dims[i].Name.Trim().Length == 0 || dims.Dims[i].Values.Count == 0 || dims.Dims.Take(i).Any(x => Names.Same(x.Name, dims.Dims[i].Name))) c.Invalid("dimensions");
        for (int i = 0; i < dims.Textures.Count; i++)
        {
            var t = dims.Textures[i];
            if (t.Image == null) c.Missing($"textures/{i}/image");
            bool unknown = t.At.Count > dims.Dims.Count || t.At.Select((a, k) => a != null && k < dims.Dims.Count && !dims.Dims[k].Values.Any(v => Names.Same(v, a))).Any(x => x);
            bool repeated = dims.Textures.Take(i).Any(o => o.At.Count == t.At.Count && o.At.Zip(t.At).All(p => p.First == null ? p.Second == null : p.Second != null && Names.Same(p.First, p.Second)));
            if (unknown || repeated) c.Invalid($"textures/{i}/at");
        }
        if (dims.Usual == null) c.Missing("textures");
    }

    public override void Describe(AssetEntry e, JsonObject into)
    {
        into["use"] = AssetCatalog.UseOf(e);
        if (AssetCatalog.Dimensions(e.Def) is { Count: > 0 } dims)
            into["variants"] = new JsonObject(dims.Select(d => KeyValuePair.Create(d.Dimension, (JsonNode?)new JsonArray(d.Values.Select(v => (JsonNode?)v).ToArray()))));
    }
}

sealed class DoorKind() : AssetKind("doors", "AssetCatalog.KindName.2")
{
    public override IReadOnlyList<string> TextKeys => ["kind", "template", "rail", "wallPattern"];
    public override JsonObject Template() => new() { ["kind"] = DoorKinds.Front, ["width"] = 1.3, ["wallHeight"] = 0.7 };
    public override bool ShownInRoom(JsonObject? def) => true;
    public override string? Preview(AssetPack pack, JsonObject def) => AssetCatalog.ImageOf(pack, def["rail"]) ?? AssetCatalog.ImageOf(pack, def["image"]);

    internal override void Check(AssetCheck c)
    {
        if (!DoorKinds.Known(DoorKinds.Written(c.Def))) c.Invalid("kind");
        c.Flag("shadow");
        c.Positive("width", required: true);
        c.Positive("wallHeight");
        if (!c.Has("rail") && ShipDoor.Of(c.Def["template"].Text()) == null) c.Add(DiagnosticCode.AssetImageNone, "rail", new { asset = c.Asset, key = "rail" });
    }

    public override void Describe(AssetEntry e, JsonObject into) => into["kind"] = DoorKinds.Of(e.Def);
}

sealed class WindowKind() : AssetKind(WindowStyle.Section, "asset.kind.window")
{
    public override JsonObject Template() => new() { ["width"] = WindowStyle.DefaultWidth, ["height"] = WindowStyle.DefaultHeight, ["bottom"] = WindowStyle.DefaultBottom };
    public override bool ShownInRoom(JsonObject? def) => true;
    public override string? Preview(AssetPack pack, JsonObject def) => AssetCatalog.ImageOf(pack, def["image"]);

    internal override void Check(AssetCheck c)
    {
        c.Positive("width");
        c.Positive("height");
        c.Between("bottom", 0);
        c.Between("floor", 0);
        c.Flag("shadow");
        c.Flag("innerLines");
        if (c.Def["shape"] != null && WindowStyle.ShapeOf(c.Def["shape"]) == null) c.Invalid("shape");
    }
}

sealed class PillarKind() : AssetKind("pillars", "AssetCatalog.KindName.3")
{
    public override IReadOnlyList<string> TextKeys => ["pattern"];
    public override JsonObject Template() => new() { ["shape"] = new JsonObject { ["circle"] = 0.25 } };
    public override bool ShownInRoom(JsonObject? def) => true;

    internal override void Check(AssetCheck c)
    {
        if (c.Def["shape"] is not JsonObject shape) c.Missing("shape");
        else if (PillarFoot.Of(shape) == null) c.Invalid("shape");
        c.Positive("height");
    }
}

sealed class RailingKind() : AssetKind("railings", "asset.kind.railing")
{
    public override JsonObject Template() => new() { ["height"] = 0.25, ["spacing"] = 0.5, ["ppu"] = 100 };
    public override bool ShownInRoom(JsonObject? def) => true;

    internal override void Check(AssetCheck c)
    {
        c.Positive("height");
        c.Positive("spacing");
    }
}

/// <summary>床の縁</summary>
sealed class FloorRimKind() : AssetKind(FloorRimStyle.Section, "asset.kind.floorRim")
{
    public override JsonObject Template() => new() { ["width"] = 0.15, ["height"] = 0.3 };
    public override bool ShownInRoom(JsonObject? def) => true;

    internal override void Check(AssetCheck c)
    {
        c.Between("width", 0);
        c.Between("height", 0);
        c.Color("color");
    }
}

/// <summary>通路の枠</summary>
sealed class FrameKind() : AssetKind(FrameStyle.Section, "asset.kind.frame")
{
    public override bool ShownInRoom(JsonObject? def) => true;
    public override string? Preview(AssetPack pack, JsonObject def) => AssetCatalog.ImageOf(pack, def["image"]);
    internal override void Check(AssetCheck c) => c.Positive("ppu");
}

sealed class ThemeKind() : AssetKind(AssetThemes.Section, "theme.kind")
{
    public override JsonObject Template() => new() { ["type"] = AssetThemes.Building };

    /// <summary>分類が分かり、値が同じパックの合うアセット（パターンの種別・ドアの種別）を指す</summary>
    internal override void Check(AssetCheck c)
    {
        var type = AssetThemes.TypeOf(c.Def);
        if (!AssetThemes.Types.Contains(type)) { c.Invalid("type"); return; }
        if (type == AssetThemes.Map)
        {
            foreach (var key in AssetThemes.MapSlots)
                if (c.Def[key] != null && !MapColor.TryParse(c.Def[key]!.GetValue<string>(), out _)) c.Invalid(key);
            return;
        }
        foreach (var (key, section) in AssetThemes.BuildingSlots)
            if (c.Def[key]?.GetValue<string>() is { } uid && !AssetThemes.Fits(key, c.Pack.Find(section, uid)?.Def)) c.Invalid(key);
    }

    public override void Describe(AssetEntry e, JsonObject into) => into["type"] = AssetThemes.TypeOf(e.Def);
}
