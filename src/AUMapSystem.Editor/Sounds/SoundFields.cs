using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia.Controls;

namespace AUMapSystem.Editor;

/// <summary>音の割り当ての欄（インスペクタ・建物エディタで共通）</summary>
public static class SoundFields
{
    static string T(string key) => UiText.T(key);

    static AssetEntry? Entry(MapProject project, AssetKind kind, string? reference) =>
        reference == null ? null : AssetCatalog.List(project).FirstOrDefault(e => e.Kind == kind && AssetCatalog.Keys(reference).Contains(Names.Normalize(e.Ref)));

    /// <summary>「再生」と「停止」</summary>
    public static void PlayButtons(PropertySheet sheet, AssetEntry? e, double? volume = null)
    {
        bool can = e != null && SoundPlayer.CanPlay(e);
        sheet.Buttons((T("sound.play"), () => SoundPlayer.Start(e!, volume), can, null), (T("sound.stop"), SoundPlayer.Stop, can, null));
    }

    /// <summary>領域・背景・通路の音。usual は、書かなかったときの足音、inherited は、書かなかったときの環境音（領域だけ）。apply に、変える項目だけを渡す</summary>
    public static void Area(PropertySheet sheet, MapProject project, AreaSounds? s, string? usual, List<AmbientUse>? inherited, Action<JsonNode?> apply)
    {
        void Set(string key, JsonNode? value) => apply(Ops.Of((key, value)));
        sheet.Section(T("sound.section"));
        sheet.AssetField(T("asset.kind.footstep"), s?.Footstep, usual, AssetPurpose.FootstepType, project, r => Set("footstep", r));
        if (inherited == null) { Ambients(sheet, project, s?.Ambients ?? [], list => Set("ambients", list.Count == 0 ? null : Ops.Value(list))); return; }
        Choice(sheet, s?.Ambients, UiText.T("sound.ambients.region", new { value = NamesOf(project, inherited) }), list => Set("ambients", Ops.Value(list)));
        if (s?.Ambients is { } own) Ambients(sheet, project, own, list => Set("ambients", Ops.Value(list)));
    }

    /// <summary>環境音を、既定のままにするか、指定するか（何も足さなければ、鳴らさない）</summary>
    public static void Choice(PropertySheet sheet, List<AmbientUse>? own, string usual, Action<List<AmbientUse>?> apply) =>
        sheet.Choice(T("asset.kind.ambient"), [ChoiceItem.Default(usual), new(T("sound.ambients.own"))], own == null ? 0 : 1, i => apply(i == 0 ? null : []));

    static string NamesOf(MapProject project, List<AmbientUse> list) => list.Count == 0 ? T("property.none") : string.Join("、", list.Select(a => AssetCatalog.Label(project, a.Type)));

    /// <summary>環境音の並び。1 つずつ、アセット・音量・距離。「なし」にすると、並びから消える</summary>
    public static void Ambients(PropertySheet sheet, MapProject project, List<AmbientUse> list, Action<List<AmbientUse>> apply, double? usualDistance = null)
    {
        for (int i = 0; i < list.Count; i++)
        {
            int k = i;
            var a = list[k];
            void Change(AmbientUse? next) => apply(next == null ? list.Where((_, j) => j != k).ToList() : list.Select((x, j) => j == k ? next : x).ToList());
            var asset = project.Asset(SoundAssets.Ambients, a.Type);
            var info = asset is { } x ? SoundAssets.Ambient(project.Packs, x.Pack, x.Item) : null;
            sheet.AssetField(T("asset.kind.ambient"), a.Type, null, AssetPurpose.AmbientType, project, r => Change(r == null ? null : new AmbientUse { Type = r }));
            sheet.NumberField(T("sound.volume"), a.Volume, PropertySheet.N(info?.Volume ?? AmbientInfo.DefaultVolume), v => Change(a with { Volume = v }));
            sheet.NumberField(T("sound.distance"), a.Distance, (info?.Distance ?? usualDistance) is { } d ? PropertySheet.N(d) : T("sound.distance.area"), v => Change(a with { Distance = v }));
            PlayButtons(sheet, Entry(project, AssetKind.Ambient, a.Type), a.Volume);
        }
        sheet.Button(T("sound.ambient.add"), () => _ = Add());
        async Task Add()
        {
            if (TopLevel.GetTopLevel(sheet) is not Window owner) return;
            var (chosen, r) = await AssetPickerWindow.Pick(owner, project, AssetPurpose.AmbientType, null, false);
            if (chosen && r != null) apply([.. list, new AmbientUse { Type = r }]);
        }
    }

    /// <summary>マップの音</summary>
    public static void Map(PropertySheet sheet, MapProject project, Action<string, string, JsonNode?> apply)
    {
        var s = project.Map.Sounds ?? new MapSounds();
        void Asset(string label, string key, string? value, string? usual, AssetPurpose purpose) => sheet.AssetField(T(label), value, usual, purpose, project, r => apply(label, key, r));
        var game = T("sound.game");
        sheet.Section(T("asset.kind.footstep"));
        Asset("sound.map.footstep", "footstep", s.Footstep, null, AssetPurpose.FootstepType);
        Asset("sound.map.outdoorFootstep", "outdoorFootstep", s.OutdoorFootstep, s.Footstep == null ? null : UiText.T("sound.map.sameFootstep", new { value = AssetCatalog.Label(project, s.Footstep) }), AssetPurpose.FootstepType);
        sheet.Section(T("sound.map.ambients"));
        Choice(sheet, s.Ambients, T("sound.map.baseAmbient"), list => apply("sound.map.ambients", "ambients", list == null ? null : Ops.Value(list)));
        if (s.Ambients is { } own) Ambients(sheet, project, own, list => apply("sound.map.ambients", "ambients", Ops.Value(list)));
        sheet.Section(T("sound.map.outdoorAmbients"));
        Ambients(sheet, project, s.OutdoorAmbients ?? [], list => apply("sound.map.outdoorAmbients", "outdoorAmbients", list.Count == 0 ? null : Ops.Value(list)));
        sheet.Section(T("sound.map.effects"));
        Asset("sound.map.alarm", "alarm", s.Alarm, game, AssetPurpose.SoundType);
        Asset("sound.map.ventEnter", "ventEnter", s.VentEnter, game, AssetPurpose.SoundType);
        Asset("sound.map.ventExit", "ventExit", s.VentExit, game, AssetPurpose.SoundType);
        List(sheet, project, T("sound.map.ventMove"), s.VentMove ?? [], game, list => apply("sound.map.ventMove", "ventMove", list.Count == 0 ? null : Ops.List(list)));
    }

    /// <summary>どれかが鳴る音の並び。最後の欄で追加し、「なし」にすると消える</summary>
    public static void List(PropertySheet sheet, MapProject project, string label, IReadOnlyList<string> list, string? usual, Action<List<string>> apply)
    {
        for (int i = 0; i < list.Count; i++)
        {
            int k = i;
            sheet.AssetField($"{label} {k + 1}", list[k], null, AssetPurpose.SoundType, project, r => apply(r == null ? list.Where((_, j) => j != k).ToList() : list.Select((x, j) => j == k ? r : x).ToList()));
        }
        sheet.AssetField($"{label} {list.Count + 1}", null, list.Count == 0 ? usual : null, AssetPurpose.SoundType, project, r => { if (r != null) apply([.. list, r]); });
    }
}
