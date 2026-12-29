using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>音の設定の参照を UID にして、値を確かめる</summary>
static class SoundReferences
{
    public static MapSounds? Resolve(MapDraft draft, MapSounds? s)
    {
        if (s == null || s.Empty) return null;
        string? Footstep(string? r) => r == null ? null : draft.Asset(SoundAssets.Footsteps, r);
        string? Sound(string? r) => r == null ? null : draft.Asset(SoundAssets.Sounds, r);
        return new MapSounds
        {
            Footstep = Footstep(s.Footstep), OutdoorFootstep = Footstep(s.OutdoorFootstep), Ambients = Ambients(draft, s.Ambients), OutdoorAmbients = ListEdits.OrNull(Ambients(draft, s.OutdoorAmbients) ?? []),
            Alarm = Sound(s.Alarm), VentEnter = Sound(s.VentEnter), VentExit = Sound(s.VentExit), VentMove = ListEdits.OrNull((s.VentMove ?? []).Select(x => Sound(x)!)),
        };
    }

    public static AreaSounds? Resolve(MapDraft draft, AreaSounds? s) => AreaSounds.OrNull(s == null ? null : s with
    {
        Footstep = s.Footstep == null ? null : draft.Asset(SoundAssets.Footsteps, s.Footstep), Ambients = Ambients(draft, s.Ambients),
    });

    public static List<AmbientUse>? Ambients(MapDraft draft, List<AmbientUse>? uses) => uses?.Select(a =>
    {
        if (a.Volume is < 0 or > AmbientInfo.MaxVolume) throw new OperationException("op.error.badValue", new { path = "ambients.volume" });
        if (a.Distance is <= 0) throw new OperationException("op.error.badValue", new { path = "ambients.distance" });
        return a with { Type = draft.Asset(SoundAssets.Ambients, a.Type) };
    }).ToList();

    /// <summary>set で書いた、アセットの中の音の参照を UID にする（同じパックの物は UID だけ）</summary>
    public static void Resolve(MapDraft draft, AssetPack own, string section, JsonObject def, JsonObject? set)
    {
        foreach (var (key, target, list) in SoundAssets.References(section))
        {
            string One(string r)
            {
                if (own.Find(target, r) is { } mine) return mine.Uid;
                var found = draft.Asset(target, r);
                return Names.SplitAssetRef(found) is { } parts && Names.Same(parts.Pack, own.Id) ? parts.Name : found;
            }
            if (set?[key] is JsonArray all && list) def[key] = new JsonArray(all.Select(x => (JsonNode?)(x is JsonValue v && v.TryGetValue<string>(out var r) ? One(r) : x?.DeepClone())).ToArray());
            else if (set?[key] is JsonValue v && v.TryGetValue<string>(out var r)) def[key] = One(r);
        }
    }
}
