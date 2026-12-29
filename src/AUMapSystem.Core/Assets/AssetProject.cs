using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AUMapSystem.Core;

/// <summary>
/// パックの情報（アセットプロジェクトの .auasset に書き、zip のパックの pack.json の頭に入れる）。
/// Name は表示用の名前（ゲームには出ない）。id と名前は、作るときには書かなくてよく、書き出すときに要る
/// </summary>
/// <param name="Id">パックの id（アセットの参照 "id/UID" の前半）。書き出すときに必要</param>
/// <param name="Version">版（例: 1.0.0）</param>
/// <param name="Name">表示名。書き出すときに必要</param>
/// <param name="Author">作者</param>
public sealed record AssetPackInfo(string Id, string Version, string? Name = null, string? Author = null)
{
    static readonly Regex IdPattern = new(@"^[A-Za-z][A-Za-z0-9_.-]*$");
    static readonly Regex VersionPattern = new(@"^\d+\.\d+\.\d+$");

    /// <summary>新しいアセットプロジェクトのバージョン</summary>
    public const string FirstVersion = "1.0.0";

    /// <summary>id として使えるか（英字で始まる英数字と _ . -。local はローカルアセットの id なので使えない）</summary>
    public static bool IdValid(string id) => IdPattern.IsMatch(id) && !string.Equals(id, AssetPack.LocalId, StringComparison.OrdinalIgnoreCase);

    /// <summary>版として使えるか（メジャー.マイナー.パッチ）</summary>
    public static bool VersionValid(string version) => VersionPattern.IsMatch(version);

    /// <summary>
    /// id と版の検査（file は診断に出すファイル）。書いた id は使える形か。export（パックに書き出す）なら、id と名前が要る
    /// </summary>
    public void Validate(DiagnosticLog d, string file, bool export = false)
    {
        if (Id.Length > 0 && !IdValid(Id)) d.Add(DiagnosticCode.AssetProjectIdInvalid, file, "/id", new { id = Id });
        if (!VersionValid(Version)) d.Add(DiagnosticCode.AssetProjectVersionInvalid, file, "/version", new { version = Version });
        if (!export) return;
        if (Id.Length == 0) d.Add(DiagnosticCode.AssetProjectIdMissing, file, "/id");
        if (string.IsNullOrWhiteSpace(Name)) d.Add(DiagnosticCode.AssetProjectNameMissing, file, "/name");
    }

    public JsonObject ToJson(string format)
    {
        var o = new JsonObject { ["format"] = format, ["id"] = Id, ["version"] = Version };
        if (!string.IsNullOrWhiteSpace(Name)) o["name"] = Name;
        if (!string.IsNullOrWhiteSpace(Author)) o["author"] = Author;
        return o;
    }

    /// <summary>JSON から読む。name は文字列か、言語ごとの訳（Japanese・English の順に使う）</summary>
    public static AssetPackInfo FromJson(JsonObject o)
    {
        var name = o["name"].Text() ?? (o["name"] is JsonObject n ? (n["Japanese"] ?? n["English"] ?? n.FirstOrDefault().Value)?.GetValue<string>() : null);
        return new AssetPackInfo(o["id"].Text() ?? "", o["version"].Text() ?? "", name, o["author"].Text());
    }
}

/// <summary>
/// アセットプロジェクト。マップの情報を持たない、アセットだけのプロジェクト。
/// <code>
/// &lt;どこでもよいディレクトリ&gt;/
///   &lt;名前&gt;.auasset   パックの情報（id・版・名前・作者。JSON）
///   assets/          アセット。マップのローカルアセット（&lt;マップ&gt;/assets/）と同じ形（pack.json・images/・objects/・private/）
/// </code>
/// zip のパック（DataModel.md の 4 章）に書き出せる。マップのローカルアセットからも作れる（ExportFrom）
/// </summary>
public sealed class AssetProject
{
    public const string Extension = ".auasset";
    public const string Format = "aumap.assetproject/1";
    public const string PackFormat = "aumap.pack/1";

    /// <summary>.auasset のパス</summary>
    public required string Path { get; init; }
    public string Root => System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;
    public string AssetsDir => AssetsDirOf(Root);
    public required AssetPackInfo Info { get; init; }

    public static string AssetsDirOf(string root) => System.IO.Path.Combine(root, "assets");

    public static AssetProject Load(string path)
    {
        var json = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new InvalidDataException(UiText.T("AssetProject.Load.1", new { path = path }));
        return new AssetProject { Path = path, Info = AssetPackInfo.FromJson(json) };
    }

    /// <summary>パックとして読む（id・版は .auasset の物）</summary>
    public AssetPack ReadPack() => AssetStore.ReadDirectory(AssetsDir, Info.Id, Info.Version);

    /// <summary>.auasset を書く（assets/ は触らない）</summary>
    public static void WriteInfo(string path, AssetPackInfo info) => WriteText(path, InfoText(info));

    /// <summary>.auasset の中身（書く文字。最後に改行）</summary>
    public static string InfoText(AssetPackInfo info) => info.ToJson(Format).ToJsonString(Indented) + "\n";

    /// <summary>
    /// 新しいアセットプロジェクトを作る（.auasset と、空の assets/pack.json）。.auasset のディレクトリに assets/ がもうあれば作らない
    /// </summary>
    public static AssetProject Create(string path, AssetPackInfo info)
    {
        var root = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
        var dir = AssetsDirOf(root);
        if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
            throw new IOException(UiText.T("AssetProject.Create.1", new { dir = dir }));
        Directory.CreateDirectory(dir);
        WriteText(System.IO.Path.Combine(dir, "pack.json"), "{}\n");
        WriteInfo(path, info);
        return new AssetProject { Path = path, Info = info };
    }

    /// <summary>パック（マップのローカルアセットなど）の中身を写して、新しいアセットプロジェクトを作る</summary>
    public static AssetProject ExportFrom(AssetPack pack, string path, AssetPackInfo info)
    {
        var p = Create(path, info);
        WriteText(System.IO.Path.Combine(p.AssetsDir, "pack.json"), pack.Manifest.ToJsonString(Indented));
        foreach (var f in pack.Files)
        {
            var to = System.IO.Path.Combine(p.AssetsDir, f);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
            File.WriteAllBytes(to, pack.Read(f) ?? throw new FileNotFoundException(UiText.T("AssetProject.WriteZip.1", new { f })));
        }
        return p;
    }

    /// <summary>
    /// zip のパックを書く。pack.json は、パックの情報（format・id・版・名前・作者）の後に、目録（manifest）の節を並べた物。
    /// files はパックの中のパス（pack.json 以外）、read はその中身。中身が同じなら同じ zip になる（並び・時刻をそろえる。sha256 で見分けるため）
    /// </summary>
    public static void WriteZip(string zipPath, AssetPackInfo info, JsonObject manifest, IEnumerable<string> files, Func<string, byte[]?> read)
    {
        var pack = info.ToJson(PackFormat);
        foreach (var (k, v) in manifest)
            if (k is not ("format" or "id" or "version" or "name" or "author")) pack[k] = v?.DeepClone();
        var tmp = zipPath + ".tmp";
        var stamp = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using (var fs = File.Create(tmp))
        using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            void Add(string name, byte[] bytes)
            {
                var e = z.CreateEntry(name, CompressionLevel.Optimal);
                e.LastWriteTime = stamp;
                using var s = e.Open();
                s.Write(bytes);
            }
            Add("pack.json", System.Text.Encoding.UTF8.GetBytes(pack.ToJsonString(Indented) + "\n"));
            foreach (var f in files.Where(f => f != "pack.json").Distinct().Order(StringComparer.Ordinal))
                Add(f, read(f) ?? throw new FileNotFoundException(UiText.T("AssetProject.WriteZip.1", new { f = f })));
        }
        File.Move(tmp, zipPath, true);
    }

    public static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static void WriteText(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text.EndsWith('\n') ? text : text + "\n");
        File.Move(tmp, path, true);
    }
}

/// <summary>
/// パックの中身の検査（マップの検査とアセットのエディタで共通）:
///   非公開の素材の使い方とファイルがあるか（AUM1211）、パターンの種別（AUM1209）、定義が指す公開のファイルがあるか（AUM1207）
/// </summary>
public static class PackValidator
{
    /// <summary>パックの中のファイルを置くディレクトリ（定義の値のうち、これで始まる物がファイルを指す）</summary>
    static readonly string[] FileFolders = { "images/", SoundAssets.Folder, AssetPack.ScriptsFolder, AssetPack.ObjectsFolder, AssetPack.PrivateFolder };

    public static void Validate(AssetPack pk, DiagnosticLog d, string file)
    {
        foreach (var (section, asset, path) in pk.PrivateMissing())
            d.Add(DiagnosticCode.AssetPrivateMissing, file, $"/{section}/{asset}", new { pack = pk.Id, section, asset, path });
        foreach (var name in pk.Manifest["patterns"] is JsonObject po ? po.Select(kv => kv.Key) : Array.Empty<string>())
            if (PatternUses.Of(pk.Type("patterns", name)) is { } u && !PatternUses.Known(u))
                d.Add(DiagnosticCode.PatternUseUnknown, file, $"/patterns/{name}/use", new { pattern = $"{pk.Id}/{name}", use = u });
        var files = new HashSet<string>(pk.Images.Concat(pk.PrivateFiles).Concat(pk.Files.Where(f => f.StartsWith(AssetPack.ScriptsFolder, StringComparison.OrdinalIgnoreCase) || f.StartsWith(SoundAssets.Folder, StringComparison.OrdinalIgnoreCase))), StringComparer.OrdinalIgnoreCase);
        foreach (var section in AssetPack.Sections)
        {
            if (pk.Manifest[section] is not JsonObject o) continue;
            foreach (var (name, def) in o)
                foreach (var (pointer, path) in FileRefs(def, $"/{section}/{name}"))
                    if (!AssetPack.IsPrivate(path) && !files.Contains(path))   // 非公開のメディアは上（PrivateMissing）で見る
                        d.Add(DiagnosticCode.AssetImageMissing, file, pointer, new { pack = pk.Id, image = path });
        }
        foreach (var it in pk.Items.Where(x => x.Key != null)) ValidateAsset(pk, it, d, file);
    }

    /// <summary>アセットが使える形か。どの種類にもある項目を見てから、種類ごとの検査に渡す</summary>
    static void ValidateAsset(AssetPack pk, AssetItem it, DiagnosticLog d, string file)
    {
        var c = new AssetCheck(pk, it, d, file);
        if (AssetKind.OfSection(it.Section) is { } kind)
        {
            if (kind.WrongText(it.Def) is { } wrong) c.Invalid(wrong);
            var known = kind.Fields.Select(f => f.Key).ToList();
            foreach (var key in it.Def.Select(kv => kv.Key).Except(known)) c.Add(DiagnosticCode.AssetKeyUnknown, key, new { asset = c.Asset, key, section = it.Section, keys = string.Join(", ", known) });
        }
        // 描くスクリプトの、プロパティの宣言と値
        var properties = ScriptProperties.Of(pk, it.Section, it.Def);
        foreach (var key in properties.Wrong) c.Add(DiagnosticCode.ScriptPropertyInvalid, "script", new { asset = c.Asset, script = ScriptProperties.FileOf(it.Def), key });
        foreach (var key in properties.Invalid(it.Def["values"] as JsonObject)) c.Invalid($"values/{key}", (it.Def["values"] as JsonObject)![key]);
        c.Color("lineColor");
        // 音のアセットの参照。ほかのパックの物があるかは、マップの検査で見る
        foreach (var (key, target, reference) in SoundAssets.ReferencesOf(it.Section, it.Def))
            if (reference == null || Names.SplitAssetRef(reference) == null && pk.Find(target, reference) == null) c.Invalid(key, reference);
        AssetKind.OfSection(it.Section)?.Check(c);
    }

    /// <summary>
    /// 定義の中の、パックのファイルを指す値（images/・scripts/・objects/・private/ で始まる文字列）と、その場所（JSON Pointer）。
    /// ゲームの素材の名前（物の source.sprite など）は、パックのファイルではないので数えない
    /// </summary>
    public static IEnumerable<(string Pointer, string Path)> FileRefs(JsonNode? n, string pointer)
    {
        switch (n)
        {
            case JsonObject o:
                foreach (var (k, v) in o)
                    foreach (var r in FileRefs(v, $"{pointer}/{k}")) yield return r;
                break;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++)
                    foreach (var r in FileRefs(a[i], $"{pointer}/{i}")) yield return r;
                break;
            case JsonValue v when v.TryGetValue<string>(out var s) && FileFolders.Any(f => s.StartsWith(f, StringComparison.OrdinalIgnoreCase)):
                yield return (pointer, s);
                break;
        }
    }
}
