namespace AUMapSystem.Core;

/// <summary>マスク画像の調整レイヤーで選べる、バリエーションと値</summary>
public static class MaskVariants
{
    /// <summary>
    /// 建物で使うパターンの、バリエーションごとの値（パターンの定義の順序。いくつかのパターンで同じバリエーションなら、値を合わせる）。
    /// パターンは、生成と同じ順（領域 → 建物 → 建物のアセットテーマ → マップ → マップのアセットテーマ）で探す
    /// </summary>
    public static List<(string Dimension, List<string> Values)> List(MapProject project, Building b, IReadOnlyCollection<string> targets)
    {
        var items = b.Interior?.Regions?.Items ?? new();
        var inner = AssetThemes.InnerWallOf(project, b);
        var patterns = new List<string?>();
        if (targets.Contains("floor")) patterns.AddRange([b.Interior?.Regions?.Default?.Floor?.Pattern ?? AssetThemes.FloorOf(project, b), .. items.Select(i => i.Floor?.Pattern)]);
        if (targets.Any(t => t is "wall" or "partition" or "pillar"))
            patterns.AddRange([inner, .. items.Select(i => i.Walls?.Pattern), .. (b.Interior?.Partitions ?? new()).Select(p => p.Wall.Value?.Pattern)]);
        if (targets.Contains("exterior"))
            patterns.AddRange([b.Walls?.Exterior is { IsSet: true } own ? own.Value : AssetThemes.OuterWallOf(project, b) ?? inner, .. items.Select(i => i.Walls?.Exterior)]);

        var found = new List<(string Dimension, List<string> Values)>();
        foreach (var (dimension, values) in patterns.OfType<string>().Distinct().Select(r => project.AssetType("patterns", r)?.Def).OfType<System.Text.Json.Nodes.JsonObject>().SelectMany(AssetCatalog.Dimensions))
        {
            int i = found.FindIndex(x => Names.Same(x.Dimension, dimension));
            if (i < 0) found.Add((dimension, values.ToList()));
            else found[i].Values.AddRange(values.Where(v => !found[i].Values.Any(x => Names.Same(x, v))).ToList());
        }
        return found;
    }
}
