using System.Text;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>
/// 操作を続けて適用する途中のアセット（マップのローカルアセットか、アセットプロジェクトの assets/）。
/// 目録（pack.json）・メディアのファイル・パックの情報を変え、書くファイルの中身にする。
/// 名前をキーにした古い形の目録は、変える前に UID の形に直す
/// </summary>
public sealed class AssetDraft
{
    readonly MapProject original;
    readonly Action changed;
    readonly Dictionary<string, byte[]?> files = new(StringComparer.OrdinalIgnoreCase);
    JsonObject manifest;
    MapProject? project;

    internal AssetDraft(MapProject project, Action changed)
    {
        (original, this.changed) = (project, changed);
        manifest = (JsonObject)project.OwnAssets.Manifest.DeepClone();
        Info = project.PackInfo;
        if (AssetUidConversion.Convert(manifest, project.OwnAssets.Files) is not { } c) return;
        foreach (var (from, to) in c.Moves) { files[Path(to)] = original.OwnAssets.Read(from); files[Path(from)] = null; }
        SetManifest(c.Manifest);
    }

    static string Path(string inner) => $"{ProjectFiles.AssetDir}/{ProjectFiles.Normalize(inner)}";

    /// <summary>操作の引数のファイル（プロジェクトのディレクトリからの相対パスか絶対パス）の絶対パス</summary>
    public string FullPath(string file) => original.Files.FullPath(file);

    /// <summary>パックの情報（ローカルアセットなら null）</summary>
    public AssetPackInfo? Info { get; private set; }
    public JsonObject Manifest => manifest;
    /// <summary>今の中身のパック</summary>
    public AssetPack Pack => (project ??= original.WithAssets(original.Files.With(files), Info)).OwnAssets;
    /// <summary>変えたファイル（プロジェクトのディレクトリからの相対パス → 中身。null は削除）</summary>
    public IReadOnlyDictionary<string, byte[]?> Changes => files;

    void Changed()
    {
        project = null;
        changed();
    }

    void SetManifest(JsonObject next)
    {
        manifest = next;
        files[ProjectFiles.AssetManifest] = Encoding.UTF8.GetBytes(next.ToJsonString(AssetProject.Indented) + "\n");
        Changed();
    }

    public void SetInfo(AssetPackInfo info)
    {
        Info = info;
        files[original.AumapFile] = Encoding.UTF8.GetBytes(AssetProject.InfoText(info));
        Changed();
    }

    // ---------------------------------------------------------------- アセット

    /// <summary>アセット: UID・表示名・"節/表示名"（表示名が、ほかの種類と重なるとき）</summary>
    public AssetItem Asset(string selector)
    {
        if (Pack.ByUid(selector) is { } byId) return byId;
        var named = Pack.Items.Where(i => Names.Same($"{i.Section}/{i.Name}", selector)).ToList();
        if (named.Count == 0) named = Pack.Items.Where(i => Names.Same(i.Name, selector)).ToList();
        return MapDraft.One(named, selector, i => i.Uid, "op.error.unknownAsset");
    }

    /// <summary>表示名に使えるか（/ で区切れるのは、オブジェクト・タスク・音だけ。同じ種類の中で重ならない）</summary>
    public string CheckName(AssetKind kind, string? name, string? except = null)
    {
        var section = kind.Section;
        var n = (name ?? "").Trim();
        if (n.Length == 0 || n.Contains('\\') || n.Contains("..") || n.StartsWith('/') || n.EndsWith('/') || n.Contains('/') && !kind.AllowsFolders)
            throw new OperationException(DiagnosticCode.EditAssetNameInvalid, new { name });
        if (Pack.Items.Any(x => x.Section == section && Names.Same(x.Name, n) && !Names.Same(x.Uid, except ?? "")))
            throw new OperationException(DiagnosticCode.EditAssetNameTaken, new { section, name = n });
        return n;
    }

    /// <summary>アセットの定義を置き換える（無ければ、節の最後に追加する）</summary>
    public void Put(string section, string uid, JsonObject def)
    {
        // 節と定義の並びは保つ。表示名は先頭に書く
        var ordered = new JsonObject { ["name"] = def["name"]?.DeepClone() };
        foreach (var (k, v) in def) if (k != "name") ordered[k] = v?.DeepClone();
        var next = (JsonObject)manifest.DeepClone();
        if (next[section] is not JsonObject o) next[section] = o = new JsonObject();
        o[uid] = ordered;
        SetManifest(next);
        // 値の型が違って読めない定義は、ここで断る
        if (AssetKind.OfSection(section)?.WrongText(def) is { } wrong) throw new OperationException("op.error.badValue", new { path = $"{section}/{def["name"].Text()}/{wrong}" });
        try { PackValidator.Validate(Pack, new DiagnosticLog(), ""); _ = AssetCatalog.List([Pack]).Count; }
        catch (Exception e) when (e is InvalidOperationException or FormatException) { throw new OperationException("op.error.badValue", new { path = $"{section}/{(string?)def["name"]}" }); }
    }

    /// <summary>アセットと、ほかのアセットが使っていないその素材（private/ の専用のディレクトリの中と、objects/ に置いた画像、audio/ の音）を消す</summary>
    public void Remove(AssetItem item)
    {
        var others = Pack.Items.Where(x => x != item).SelectMany(x => PackValidator.FileRefs(x.Def, "")).Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var own = PackValidator.FileRefs(item.Def, "").Select(r => r.Path).Where(f => f.StartsWith(AssetPack.ObjectsFolder, StringComparison.OrdinalIgnoreCase) || f.StartsWith(SoundAssets.Folder, StringComparison.OrdinalIgnoreCase));
        var dir = AssetPack.PrivateDir(item.Section, item.Uid);
        foreach (var f in Pack.PrivateFiles.Where(f => f.StartsWith(dir, StringComparison.OrdinalIgnoreCase)).Concat(own).Where(f => !others.Contains(f)).ToList()) files[Path(f)] = null;
        var next = (JsonObject)manifest.DeepClone();
        if (next[item.Section] is JsonObject o && o.Remove(item.Uid) && o.Count == 0) next.Remove(item.Section);
        SetManifest(next);
    }

    // ---------------------------------------------------------------- メディア

    /// <summary>パックの中のファイル（images/tile.png など）</summary>
    public string Media(string selector) =>
        Pack.Files.FirstOrDefault(f => string.Equals(f, ProjectFiles.Normalize(selector), StringComparison.OrdinalIgnoreCase)) ?? throw new OperationException("op.error.unknownMedia", new { name = selector });

    /// <summary>まだ使っていないパス（重なれば、名前の後に番号を付ける）</summary>
    public string NewMedia(string inner)
    {
        var used = Pack.Files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ext = System.IO.Path.GetExtension(inner);
        var stem = inner[..^ext.Length];
        for (int i = 2; used.Contains(inner); i++) inner = $"{stem}_{i}{ext}";
        return inner;
    }

    public void SetMedia(string inner, byte[]? bytes)
    {
        files[Path(inner)] = bytes;
        Changed();
    }

    /// <summary>ファイルを移して、定義の中のそのパスも書き換える</summary>
    public void MoveMedia(string from, string to)
    {
        JsonNode? Rewrite(JsonNode? n) => n switch
        {
            JsonObject o => new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, Rewrite(kv.Value)))),
            JsonArray a => new JsonArray(a.Select(Rewrite).ToArray()),
            JsonValue v when v.TryGetValue<string>(out var s) && string.Equals(s, from, StringComparison.OrdinalIgnoreCase) => JsonValue.Create(to),
            _ => n?.DeepClone(),
        };
        files[Path(to)] = Pack.Read(from);
        files[Path(from)] = null;
        SetManifest((JsonObject)Rewrite(manifest)!);
    }
}
