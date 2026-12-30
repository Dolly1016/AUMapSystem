namespace AUMapSystem.Core;

/// <summary>
/// 参照の検査。ID の重なり、存在しないIDへの参照、存在しないアセットへの参照、形と壁の組み合わせ。
/// 幾何的な検査（自己交差など）はここではしない。
/// 見る物ごとに分かれている: パック → マップ → 建物 → 屋外のオブジェクト → タスク → 装置・サボタージュ → 移動装置
/// </summary>
public static class ProjectValidator
{
    public static void Validate(MapProject p, DiagnosticLog d)
    {
        foreach (var pack in p.Packs.Where(x => !x.IsGame)) PackValidator.Validate(pack, d, $"pack {pack.Id}");
        SoundReferences(p, d);

        var map = new FileCheck(p, d, Path.GetFileName(p.AumapPath));
        MapValidator.Settings(map);
        foreach (var building in p.Buildings.Values) new BuildingValidator(map, building).Validate();
        new ObjectValidator(map, outdoor: true).Validate(p.Map.Objects);
        TaskValidator.Validate(map);
        DeviceValidator.Validate(map);
        TransportValidator.Validate(p, map.File, d);
    }

    /// <summary>アセットの中の音の参照（ほかのパックの物）</summary>
    static void SoundReferences(MapProject p, DiagnosticLog d)
    {
        foreach (var pack in p.Packs)
            foreach (var item in pack.Items)
                foreach (var (key, target, reference) in SoundAssets.ReferencesOf(item.Section, item.Def))
                    if (reference != null && Names.SplitAssetRef(reference) != null && SoundAssets.Find(p.Packs, pack, target, reference) == null)
                        d.Add(DiagnosticCode.AssetSoundMissing, $"pack {pack.Id}", $"/{item.Section}/{item.Key}/{key}", new { asset = $"{pack.Id}/{item.Name}", reference });
    }
}
