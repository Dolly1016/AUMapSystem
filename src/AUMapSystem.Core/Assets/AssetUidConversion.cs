using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// 名前をキーにした古い形の目録を、UID をキーにした形に直す（アセットプロジェクトを開いたとき）。
///   - 節の中のキーを UID にし、名前は定義の name に書く。UID は、読み込みと同じく節と名前から決める（AssetPack.Create の UID。
///     名前で指していた参照を直すときに、同じ UID になる）
///   - 非公開の素材のディレクトリ（private/&lt;節&gt;/&lt;名前&gt;/）を private/&lt;節&gt;/&lt;UID&gt;/ に移し、定義の中のそのパスを書き換える
///   - 定義の中の、同じパックのアセットを名前で指す値（base・wallPattern・pattern）を UID にする
///   - objects/ に置いただけの画像の物も、目録に書く（{"name", "image"}）
/// </summary>
public static class AssetUidConversion
{
    /// <summary>直した目録と、移すファイル（元のパス → 新しいパス）。直す所が無ければ null</summary>
    public static (JsonObject Manifest, List<(string From, string To)> Moves)? Convert(JsonObject manifest, IReadOnlyList<string> files)
    {
        var pack = AssetPack.Create(manifest, AssetPack.LocalId, "", files.ToList(), null, null);
        if (!pack.Items.Any(x => x.Key == null || !Uids.IsUid(x.Key, Uids.Asset))) return null;
        var moves = new List<(string, string)>();
        // 古い private/ のディレクトリ → 新しいディレクトリ
        var dirs = new List<(string From, string To)>();
        foreach (var it in pack.Items.Where(x => x.Key != null && !Uids.IsUid(x.Key, Uids.Asset)))
            dirs.Add((AssetPack.PrivateDir(it.Section, it.Key!), AssetPack.PrivateDir(it.Section, it.Uid)));
        string MovePath(string s)
        {
            foreach (var (from, to) in dirs)
                if (s.StartsWith(from, StringComparison.OrdinalIgnoreCase)) return to + s[from.Length..];
            return s;
        }
        foreach (var f in files)
            if (MovePath(f) is var to && to != f) moves.Add((f, to));

        // 同じパックのアセットを名前で指す値: base（同じ節）、wallPattern・pattern（パターン）、アセットテーマの値
        JsonNode? Rewrite(JsonNode? n, string section, string? key)
        {
            switch (n)
            {
                case JsonObject o:
                    return new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, Rewrite(kv.Value, section, kv.Key))));
                case JsonArray a:
                    return new JsonArray(a.Select(x => Rewrite(x, section, key)).ToArray());
                case JsonValue v when v.TryGetValue<string>(out var s):
                    if (AssetPack.IsPrivate(s)) return JsonValue.Create(MovePath(s));
                    var target = section == AssetThemes.Section && key != null ? AssetThemes.SlotSection(key)
                        : key switch { "base" => section, "wallPattern" or "pattern" => "patterns", _ => null };
                    if (target != null && !Uids.IsUid(s, Uids.Asset) && !s.Contains('/') && pack.Find(target, s) is { } t) return JsonValue.Create(t.Uid);
                    return v.DeepClone();
                default:
                    return n?.DeepClone();
            }
        }

        var outp = new JsonObject();
        foreach (var (k, v) in manifest)
        {
            if (!AssetPack.Sections.Contains(k) || v is not JsonObject)
            {
                outp[k] = v?.DeepClone();
                continue;
            }
            var sec = new JsonObject();
            foreach (var it in pack.Items.Where(x => x.Section == k))
            {
                var def = (JsonObject)Rewrite(it.Def, k, null)!;
                var withName = new JsonObject { ["name"] = it.Name };
                foreach (var (dk, dv) in def) if (dk != "name") withName[dk] = dv?.DeepClone();
                sec[it.Uid] = withName;
            }
            outp[k] = sec;
        }
        // objects/ に置いただけの物（目録に objects の節が無かったとき）
        if (outp["objects"] == null && pack.Items.Any(x => x.Section == "objects"))
            outp["objects"] = new JsonObject(pack.Items.Where(x => x.Section == "objects").Select(it =>
                KeyValuePair.Create(it.Uid, (JsonNode?)new JsonObject { ["name"] = it.Name, ["image"] = it.Def["image"]?.DeepClone() })));
        return (outp, moves);
    }
}
