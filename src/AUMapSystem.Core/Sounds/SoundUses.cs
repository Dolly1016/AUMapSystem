namespace AUMapSystem.Core;

/// <summary>マップで音のアセットを使っている所（目録の使い道と、参照の検査）</summary>
public static class SoundUses
{
    /// <summary>（参照、アセットの節、使っている所の名前。マップ全体なら null）</summary>
    public static IEnumerable<(string? Reference, string Section, string? Where)> All(MapProject project)
    {
        var sounds = project.Map.Sounds;
        foreach (var (reference, section, _) in Of(sounds)) yield return (reference, section, UiText.T("AssetCatalog.Usage.2"));
        foreach (var bg in project.Map.Backgrounds ?? []) foreach (var (reference, section, _) in Of(bg.Sounds)) yield return (reference, section, bg.Id);
        foreach (var o in project.Map.Objects ?? []) foreach (var a in o.Ambients ?? []) yield return (a.Type, SoundAssets.Ambients, UiText.T("object.outdoor"));
        foreach (var lb in project.Buildings.Values)
        {
            var b = lb.Building;
            var areas = (b.Interior?.Regions?.Items ?? []).Select(r => r.Sounds).Prepend(b.Interior?.Regions?.Default?.Sounds);
            foreach (var (reference, section, _) in areas.SelectMany(Of)) yield return (reference, section, b.DisplayName);
            foreach (var a in (b.Objects ?? []).SelectMany(o => o.Ambients ?? [])) yield return (a.Type, SoundAssets.Ambients, b.DisplayName);
        }
        // アセットの中の参照
        foreach (var pack in project.Packs)
            foreach (var item in pack.Items)
                foreach (var (_, target, reference) in SoundAssets.ReferencesOf(item.Section, item.Def))
                    if (SoundAssets.Find(project.Packs, pack, target, reference) is { } hit) yield return ($"{hit.Pack.Id}/{hit.Item.Uid}", target, item.Name);
    }

    /// <summary>（参照、アセットの節、値の場所）</summary>
    public static IEnumerable<(string? Reference, string Section, string Pointer)> Of(AreaSounds? s)
    {
        if (s == null) yield break;
        yield return (s.Footstep, SoundAssets.Footsteps, "/footstep");
        for (int i = 0; i < (s.Ambients?.Count ?? 0); i++) yield return (s.Ambients![i].Type, SoundAssets.Ambients, $"/ambients/{i}/type");
    }

    public static IEnumerable<(string? Reference, string Section, string Pointer)> Of(MapSounds? s)
    {
        if (s == null) yield break;
        yield return (s.Footstep, SoundAssets.Footsteps, "/footstep");
        yield return (s.OutdoorFootstep, SoundAssets.Footsteps, "/outdoorFootstep");
        for (int i = 0; i < (s.Ambients?.Count ?? 0); i++) yield return (s.Ambients![i].Type, SoundAssets.Ambients, $"/ambients/{i}/type");
        for (int i = 0; i < (s.OutdoorAmbients?.Count ?? 0); i++) yield return (s.OutdoorAmbients![i].Type, SoundAssets.Ambients, $"/outdoorAmbients/{i}/type");
        yield return (s.Alarm, SoundAssets.Sounds, "/alarm");
        yield return (s.VentEnter, SoundAssets.Sounds, "/ventEnter");
        yield return (s.VentExit, SoundAssets.Sounds, "/ventExit");
        for (int i = 0; i < (s.VentMove?.Count ?? 0); i++) yield return (s.VentMove![i], SoundAssets.Sounds, $"/ventMove/{i}");
    }
}
