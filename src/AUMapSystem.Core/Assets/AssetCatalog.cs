using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// アセット 1 つ。Name は表示名、Uid はパックの中で一意な UID（画像は null）。
/// Ref は設定に書く参照（"パック/UID"。画像はパックの中のパス）。
/// PreviewImage はプレビューに使う、パックの中の画像（無ければ null。柱は形を描く）
/// </summary>
public sealed record AssetEntry(AssetKind Kind, AssetPack Pack, string Name, string Ref, string? PreviewImage, JsonObject? Def, string? Uid = null)
{
    /// <summary>一緒に使うパック（足音・環境音が指す、ほかのパックの音を探す）</summary>
    public AssetScope Scope { get; init; } = new([Pack]);
}

/// <summary>一緒に使うパックの並び。アセットが同じかを比べるときは、見ない</summary>
public sealed class AssetScope(IReadOnlyList<AssetPack> packs)
{
    public IReadOnlyList<AssetPack> Packs => packs;
    public override bool Equals(object? other) => other is AssetScope;
    public override int GetHashCode() => 0;
}

/// <summary>
/// プロジェクトで使えるアセットの目録（アセット一覧と、目的別のアセットビューアで使う）。
/// パックの目録（pack.json）の節の名前は、書いてある綴りのまま並べる
/// </summary>
public static class AssetCatalog
{
    /// <summary>プロジェクトのパック（ローカルアセットを含む）の、すべてのアセット。種類 → パック → 名前の順</summary>
    public static List<AssetEntry> List(MapProject project) => List(project.Packs);

    /// <summary>パックの、すべてのアセット（パックの順に、種類 → 目録の順）。with は、一緒に使うパック（書かなければ packs）</summary>
    public static List<AssetEntry> List(IEnumerable<AssetPack> packs, IReadOnlyList<AssetPack>? with = null)
    {
        var outp = new List<AssetEntry>();
        var all = packs.ToList();
        if (all.Count(p => p.IsGame) > 1) all = all.Where(p => !p.IsGame).Append(all.Where(p => p.IsGame).OrderBy(p => GameAssets.IsOld(p.Id)).First()).ToList();   // 前の分かれていたパックは、どれも同じ中身
        var scope = new AssetScope(with ?? all);
        foreach (var pack in all)
        {
            foreach (var kind in AssetKind.Defined)
                foreach (var it in pack.Items.Where(x => x.Section == kind.Section))
                    outp.Add(new AssetEntry(kind, pack, it.Name, $"{pack.Id}/{it.Uid}", kind.Preview(pack, it.Def), it.Def, it.Uid) { Scope = scope });
            foreach (var img in pack.Images.Where(f => f.StartsWith("images/", StringComparison.OrdinalIgnoreCase)))
                outp.Add(new AssetEntry(AssetKind.Image, pack, img, img, img, null));
        }
        return outp;
    }

    /// <summary>
    /// 定義の値が指す、パックの中の画像（無ければ null）。
    /// パターンの名前を指す値（images/ で始まらない物）は、同じパックのパターンの画像にする
    /// </summary>
    internal static string? ImageOf(AssetPack pack, JsonNode? value)
    {
        if (value?.GetValue<string>() is not { } v) return null;
        if (v.StartsWith("images/", StringComparison.OrdinalIgnoreCase) || v.StartsWith(AssetPack.ObjectsFolder, StringComparison.OrdinalIgnoreCase) || AssetPack.IsPrivate(v)) return v;
        return Names.SplitAssetRef(v) is null && pack.Type(AssetKind.Pattern.Section, v) is { } pattern ? AssetKind.Pattern.Preview(pack, pattern) : null;
    }

    /// <summary>画面に出す定義: 非公開の素材（private/ のパス）を伏せた写し</summary>
    public static JsonNode PublicDef(JsonNode def)
    {
        JsonNode? Hide(JsonNode? n) => n switch
        {
            JsonObject o => new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, Hide(kv.Value)))),
            JsonArray a => new JsonArray(a.Select(Hide).ToArray()),
            JsonValue v when v.TryGetValue<string>(out var s) && AssetPack.IsPrivate(s) => JsonValue.Create(UiText.T("AssetCatalog.PublicDef.1")),
            _ => n?.DeepClone(),
        };
        return Hide(def)!;
    }

    /// <summary>パターンの次元と値（{"Wetness": ["Dry", "Grout Wet", …]}。PatternDims で読み替えた後）。無ければ空</summary>
    public static List<(string Dimension, List<string> Values)> Dimensions(JsonObject? def) =>
        PatternDims.Read(def)?.Dims.Select(d => (d.Name, d.Values)).ToList() ?? new();

    /// <summary>
    /// マップでの使い道: 参照（そろえた "パック/名前" と、名前だけ）→ 使い道の名前（床・壁面・外壁面・境界の壁・柱・ドア・通路の壁）と、使っている建物
    /// </summary>
    public static Dictionary<string, SortedSet<string>> Usage(MapProject project)
    {
        var outp = new Dictionary<string, SortedSet<string>>();
        void Add(string? reference, string use, string? where)
        {
            if (string.IsNullOrWhiteSpace(reference)) return;
            var label = where != null ? UiText.T("AssetCatalog.Usage.1", new { use = use, where = where }) : use;
            foreach (var key in Keys(reference))
            {
                if (!outp.TryGetValue(key, out var set)) outp[key] = set = new SortedSet<string>();
                set.Add(label);
            }
        }
        var style = project.Map.Style;
        Add(style?.Patterns?.Floor, UiText.T("AssetCatalog.PurposeUses.1"), UiText.T("AssetCatalog.Usage.2"));
        Add(style?.Patterns?.Wall, UiText.T("AssetCatalog.PurposeUses.2"), UiText.T("AssetCatalog.Usage.2"));
        Add(style?.Patterns?.Exterior, UiText.T("AssetCatalog.PurposeUses.4"), UiText.T("AssetCatalog.Usage.2"));
        Add(style?.Patterns?.Passage, UiText.T("AssetCatalog.PurposeUses.1"), UiText.T("AssetCatalog.Usage.3"));
        Add(style?.Themes?.Building, UiText.T("theme.building"), UiText.T("AssetCatalog.Usage.2"));
        Add(style?.Themes?.Map, UiText.T("theme.map"), UiText.T("AssetCatalog.Usage.2"));
        // 背景の描き込みの散布ブラシ・メッシュスタンプ（どこは背景の id）
        foreach (var bg in project.Map.Backgrounds ?? new())
            foreach (var q in bg.Paint ?? new())
            {
                Add(q.Brush, UiText.T("asset.kind.scatterBrush"), bg.Id);
                Add(q.Stamp, UiText.T("asset.kind.meshStamp"), bg.Id);
            }
        foreach (var g in (project.Map.Sabotages ?? new()).Select(s => s.Minigame).Concat(new[] { project.Map.Tasks?.Common, project.Map.Tasks?.Long, project.Map.Tasks?.Short }.SelectMany(l => l ?? new()).Select(t => t.Minigame)))
            Add(g, UiText.T("asset.kind.minigame"), null);
        foreach (var o in project.Map.Objects ?? new()) Add(o.Object, UiText.T("AssetCatalog.KindName.5"), UiText.T("object.outdoor"));
        foreach (var s in project.Map.Scenery ?? new())
            foreach (var image in s.Images ?? new()) Add(image, UiText.T("AssetCatalog.KindName.5"), Named.SceneryLabel(s));
        foreach (var (reference, section, where) in SoundUses.All(project)) Add(reference, AssetKind.OfSection(section)!.Name, where);
        foreach (var lb in project.Buildings.Values)
        {
            var b = lb.Building;
            var id = b.DisplayName;
            Add(b.Theme, UiText.T("theme.building"), id);
            Add(b.Walls?.Pattern, UiText.T("AssetCatalog.PurposeUses.2"), id);
            if (b.Walls?.Exterior is { IsSet: true } ex) Add(ex.Value, UiText.T("AssetCatalog.PurposeUses.4"), id);
            foreach (var d in b.Doors ?? new())
                if (d.Doorless == true) Add(d.Threshold, UiText.T("AssetCatalog.PurposeUses.1"), id); else Add(d.Type, UiText.T("AssetCatalog.KindName.2"), id);
            Add(b.Interior?.Regions?.Default?.Floor?.Pattern, UiText.T("AssetCatalog.PurposeUses.1"), id);
            foreach (var it in b.Interior?.Regions?.Items ?? new())
            {
                Add(it.Floor?.Pattern, UiText.T("AssetCatalog.PurposeUses.1"), id);
                Add(it.Walls?.Pattern, UiText.T("AssetCatalog.PurposeUses.2"), id);       // 領域の内壁
                Add(it.Walls?.Exterior, UiText.T("AssetCatalog.PurposeUses.4"), id);    // 領域の外壁
            }
            foreach (var p in b.Interior?.Partitions ?? new()) Add(p.Wall.Value?.Pattern, UiText.T("AssetCatalog.PurposeUses.3"), id);
            foreach (var rail in (b.Interior?.Partitions ?? new()).Select(p => p.Railing).Concat((b.Outline.AsVertices()?.Vertices ?? new()).Select(v => v.Edge?.Railing))) Add(rail?.Type, UiText.T("asset.kind.railing"), id);
            foreach (var v in b.Outline.AsVertices()?.Vertices ?? new()) Add(v.Edge?.FloorRim?.Type, UiText.T("asset.kind.floorRim"), id);
            foreach (var w in (b.Windows ?? new()).Concat((b.Interior?.Partitions ?? new()).SelectMany(p => p.Windows ?? new()))) Add(w.Type, UiText.T("asset.kind.window"), id);
            Add(b.Outline.AsLink()?.Frames?.Type, UiText.T("asset.kind.frame"), id);
            foreach (var c in b.Ceilings ?? new()) { Add(c.Pattern, UiText.T("ceiling"), id); Add(c.Window, UiText.T("ceiling"), id); }
            foreach (var pl in b.Interior?.Pillars ?? new()) Add(pl.Type, UiText.T("AssetCatalog.KindName.3"), id);
            foreach (var o in b.Objects ?? new()) Add(o.Object, UiText.T("AssetCatalog.KindName.5"), id);
        }
        return outp;
    }

    /// <summary>参照を引く鍵（"パック/UID" のそろえた形）</summary>
    public static IEnumerable<string> Keys(string reference)
    {
        yield return Names.Normalize(reference);
    }

    /// <summary>アセットの使い道（Usage から、"パック/UID" で引く）</summary>
    public static IReadOnlyCollection<string> UsesOf(Dictionary<string, SortedSet<string>> usage, AssetEntry e) =>
        usage.TryGetValue(Names.Normalize(e.Ref), out var s) ? s : Array.Empty<string>();

    /// <summary>参照（"パック/UID"）の表示名（「名前」。見つからなければ参照のまま）</summary>
    public static string Label(MapProject project, string? reference)
    {
        if (reference == null) return "";
        if (Names.SplitAssetRef(reference) is { } parts && Uids.IsUid(parts.Name, Uids.Asset)
            && project.Packs.FirstOrDefault(p => Names.Same(p.Id, parts.Pack))?.ByUid(parts.Name) is { } it)
            return it.Name;
        return reference;
    }

    /// <summary>パターンの種別（目録の use。パターンでなければ null）</summary>
    public static string? UseOf(AssetEntry e) => e.Kind == AssetKind.Pattern ? PatternUses.Of(e.Def) : null;

    /// <summary>
    /// 目的に合うアセット。パターンは、種別が目的に合う物だけ（汎用壁は内壁にも外壁にも）。種別なしのパターンは最後に出す。
    /// その中で、使っている物（目的に合う使い道）を先に、あとはパック・名前の順
    /// </summary>
    public static List<AssetEntry> ForPurpose(MapProject project, AssetPurpose purpose)
    {
        var usage = Usage(project);
        var uses = purpose.Uses;
        return List(project).Where(purpose.Accepts)
            .OrderBy(e => purpose.Role != null && UseOf(e) == null ? 1 : 0)
            .ThenBy(e => UsesOf(usage, e).Any(u => uses.Any(x => u.StartsWith(x))) ? 0 : 1)
            .ThenBy(e => e.Pack.Id, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
