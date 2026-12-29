using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>アセットの試聴: 使う音と鳴らし方。Loops は止めるまでくり返す。Steps は続けて何歩か鳴らす（長さは決まらない）</summary>
public sealed record SoundSample(IReadOnlyList<SoundInfo> Sounds, double Volume = 1, bool Loops = false, bool Steps = false);

abstract class AudibleKind(string section, string nameKey) : AssetKind(section, nameKey)
{
    public override bool AllowsFolders => true;
    public override bool HasSound => true;
    public override SoundSample? Sample(AssetEntry e) => e.Uid != null && e.Pack.Find(Section, e.Uid) is { } item ? Sample(e, item) : null;
    protected abstract SoundSample Sample(AssetEntry e, AssetItem item);
}

/// <summary>音。file を決めるまで使えない</summary>
sealed class SoundKind() : AudibleKind(SoundAssets.Sounds, "asset.kind.sound")
{
    protected override IReadOnlyList<AssetField> OwnFields { get; } =
    [
        new("file", AssetField.File), new("game", "{clip, length}"),
    ];
    protected override SoundSample Sample(AssetEntry e, AssetItem item) => new([SoundInfo.Of(e.Pack, item)]);

    internal override void Check(AssetCheck c)
    {
        if (c.Def["game"] is not { } game) { if (!c.Has("file")) c.Missing("file"); }
        else if (game is not JsonObject g || SoundAssets.Text(g["clip"]) == null || g["length"].Number() is not > 0) c.Invalid("game");
    }
}

sealed class FootstepKind() : AudibleKind(SoundAssets.Footsteps, "asset.kind.footstep")
{
    protected override IReadOnlyList<AssetField> OwnFields { get; } =
    [
        new("sounds", "[asset]"),
    ];
    public override JsonObject Template() => new() { ["sounds"] = new JsonArray() };
    protected override SoundSample Sample(AssetEntry e, AssetItem item) => new(SoundAssets.Footstep(e.Scope.Packs, e.Pack, item).Sounds, Steps: true);
    internal override void Check(AssetCheck c) { if (c.Def["sounds"] is not JsonArray { Count: > 0 }) c.Missing("sounds"); }
}

/// <summary>環境音。sound を決めるまで使えない</summary>
sealed class AmbientKind() : AudibleKind(SoundAssets.Ambients, "asset.kind.ambient")
{
    protected override IReadOnlyList<AssetField> OwnFields { get; } =
    [
        new("sound", AssetField.Asset), new("volume", AssetField.Number), new("distance", AssetField.Number), new("walls", AssetField.Number),
        new("muffled", AssetField.Flag), new("fade", AssetField.Number),
    ];
    protected override SoundSample Sample(AssetEntry e, AssetItem item)
    {
        var ambient = SoundAssets.Ambient(e.Scope.Packs, e.Pack, item);
        return new(ambient.Sound is { } sound ? [sound] : [], ambient.Volume, Loops: true);
    }

    internal override void Check(AssetCheck c)
    {
        if (!c.Has("sound")) c.Missing("sound");
        c.Positive("distance");
        c.Positive("fade");
        c.Between("volume", 0, AmbientInfo.MaxVolume);
        c.Between("walls", 0, 1);
        c.Flag("muffled");
    }
}
