using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// アセット置き場（DataModel.md の 3.2・4 章）。既定は %LOCALAPPDATA%/AUMapEditor/assets/&lt;パック id&gt;/&lt;版&gt;/pack.zip。
/// パックを探す順: 置き場 → プロジェクトに同梱した写し（assets/packs/&lt;id&gt;-&lt;版&gt;.zip）
/// </summary>
public sealed class AssetStore
{
    public string Root { get; }

    /// <summary>置き場を変える環境変数（自動テストで、手元の置き場を使わないため）</summary>
    public const string RootVariable = "AUMAP_ASSET_STORE";

    public AssetStore(string? root = null)
    {
        Root = root ?? (Environment.GetEnvironmentVariable(RootVariable) is { Length: > 0 } set ? set
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AUMapEditor", "assets"));
    }

    /// <summary>マップに追加できるアセットパック（組み込みのアセットと、置き場の物）。id の順、同じ id なら新しいバージョンから。読めない物は飛ばす</summary>
    public List<StoredPack> List()
    {
        var found = new List<StoredPack>();
        if (Directory.Exists(BuiltinAssets.Dir)) Add(BuiltinAssets.Dir, BuiltinAssets.Id, BuiltinAssets.Version);
        Add(GameAssets.Dir, GameAssets.Id, GameAssets.Version);
        if (Directory.Exists(Root))
            foreach (var file in Directory.GetFiles(Root, "pack.zip", SearchOption.AllDirectories))
                if (Path.GetRelativePath(Root, file).Split(Path.DirectorySeparatorChar) is [var id, var version, _] && !GameAssets.Is(id)) Add(file, id, version);
        return found.OrderBy(p => p.Info.Id, StringComparer.OrdinalIgnoreCase).ThenByDescending(p => System.Version.TryParse(p.Info.Version, out var v) ? v : new Version(0, 0)).ToList();

        void Add(string path, string id, string version)
        {
            try { found.Add(new StoredPack(AssetPackInfo.FromJson(Read(path, id, version).Manifest) with { Id = id, Version = version }, path)); }
            catch (Exception e) when (Faults.IsUnreadable(e)) { }
        }
    }

    /// <summary>
    /// zip のアセットパックを、置き場に入れる。誤りがあれば diagnostics に入れて null。
    /// 同じ id・バージョンで内容の違う物がもうあれば入れない（使っているマップの見た目が、知らないうちに変わらないように）
    /// </summary>
    public StoredPack? Import(string zip, DiagnosticLog diagnostics)
    {
        AssetPack pack;
        try { pack = ReadPack(zip); }
        catch (Exception e) when (Faults.IsUnreadable(e)) { throw new InvalidDataException(UiText.T("pack.notPack", new { path = zip }), e); }
        var info = AssetPackInfo.FromJson(pack.Manifest);
        info.Validate(diagnostics, "pack.json", export: true);
        PackValidator.Validate(pack, diagnostics, "pack.json");
        if (diagnostics.HasErrors) return null;
        var to = StorePath(info.Id, info.Version);
        if (GameAssets.Is(info.Id) || BuiltinAssets.Is(info.Id, info.Version) || File.Exists(to) && Sha256(to) != Sha256(zip)) throw new IOException(UiText.T("pack.taken", new { id = info.Id, version = info.Version }));
        if (!File.Exists(to))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(zip, to + ".tmp", true);
            File.Move(to + ".tmp", to);
        }
        return new StoredPack(info, to);
    }

    public string StorePath(string id, string version) => Path.Combine(Root, id, version, "pack.zip");

    public static string EmbeddedPath(string projectRoot, string id, string version) =>
        Path.Combine(projectRoot, "assets", "packs", $"{id}-{version}.zip");

    /// <summary>パックの zip を探す。(パス, 同梱の写しから読んだか)。見つからなければ null</summary>
    public (string Path, bool Embedded)? Find(string id, string version, string? projectRoot)
    {
        if (GameAssets.Is(id)) return (GameAssets.Dir, false);
        // 組み込みのアセット: ツールの出力のディレクトリ
        if (BuiltinAssets.Is(id, version) && Directory.Exists(BuiltinAssets.Dir)) return (BuiltinAssets.Dir, false);
        var s = StorePath(id, version);
        if (File.Exists(s)) return (s, false);
        if (projectRoot != null)
        {
            var e = EmbeddedPath(projectRoot, id, version);
            if (File.Exists(e)) return (e, true);
        }
        return null;
    }

    public static string Sha256(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }

    /// <summary>Find で見つけたパックを読む（zip か、組み込みのアセットのディレクトリ）</summary>
    public static AssetPack Read(string path, string id, string version) =>
        GameAssets.Is(id) ? GameAssets.Read(id, version) : System.IO.Directory.Exists(path) ? ReadDirectory(path, id, version) : ReadPack(path);

    /// <summary>zip のパックを読む</summary>
    public static AssetPack ReadPack(string zipPath)
    {
        using var z = ZipFile.OpenRead(zipPath);
        var entry = z.GetEntry("pack.json") ?? throw new InvalidDataException(UiText.T("AssetStore.ReadPack.1", new { zipPath = zipPath }));
        JsonObject json;
        using (var s = entry.Open()) json = JsonNode.Parse(s)!.AsObject();
        return AssetPack.Create(json, json["id"]!.GetValue<string>(), json["version"]!.GetValue<string>(),
            z.Entries.Select(e => e.FullName).Where(n => !n.EndsWith('/')).ToList(), zipPath, null);
    }

    /// <summary>
    /// プロジェクトのローカルアセット（&lt;プロジェクト&gt;/assets/。zip にしないパック。id は local）を読む。
    /// 中の決まりは zip のパックと同じ（pack.json は任意。images/、objects/ などのディレクトリ）。assets/packs/（同梱の写し）は除く
    /// </summary>
    public static AssetPack ReadLocal(string projectRoot) => ReadLocal(new ProjectFiles(projectRoot));

    /// <summary>プロジェクトの assets/ を読む（まだ書いていない変更も）。アセットプロジェクトなら、その id と版を渡す</summary>
    public static AssetPack ReadLocal(ProjectFiles files, string id = AssetPack.LocalId, string version = "")
    {
        const string Dir = ProjectFiles.AssetDir + "/";
        var inner = files.AssetFiles().Where(f => f != ProjectFiles.AssetManifest).Select(f => f[Dir.Length..]).ToList();
        var known = inner.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var manifest = files.Exists(ProjectFiles.AssetManifest) ? JsonNode.Parse(files.ReadText(ProjectFiles.AssetManifest))!.AsObject() : new JsonObject();
        return AssetPack.Create(manifest, id, version, inner, null, files.FullPath(ProjectFiles.AssetDir)) with
        {
            Reader = f => known.Contains(ProjectFiles.Normalize(f)) ? files.Read(Dir + f) : null,
            Stamp = f => files.Stamp(Dir + f),
        };
    }

    /// <summary>
    /// アセットのディレクトリ（マップのローカルアセットの assets/、アセットプロジェクトの assets/）を、パックとして読む。
    /// 中の決まりはどちらも同じで、zip のパックとも同じ。packs/（マップに同梱したパックの写し）と pack.json はファイルの一覧から除く
    /// </summary>
    public static AssetPack ReadDirectory(string dir, string id, string version)
    {
        var mf = Path.Combine(dir, "pack.json");
        var json = File.Exists(mf) ? JsonNode.Parse(File.ReadAllText(mf))!.AsObject() : new JsonObject();
        return AssetPack.Create(json, id, version, DirectoryFiles(dir), null, dir);
    }

    /// <summary>アセットのディレクトリの中のファイル（ディレクトリからのパス。/ 区切り）。packs/ と pack.json は除く</summary>
    public static List<string> DirectoryFiles(string dir) =>
        Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/'))
                .Where(f => !f.StartsWith("packs/", StringComparison.OrdinalIgnoreCase) && f != "pack.json").Order(StringComparer.Ordinal).ToList()
            : new List<string>();
}

/// <summary>手元にあるアセットパック 1 つ（Path は zip か、組み込みのアセットのディレクトリ）</summary>
public sealed record StoredPack(AssetPackInfo Info, string Path)
{
    public AssetPack Read() => AssetStore.Read(Path, Info.Id, Info.Version);
}

/// <summary>
/// パックの中のアセット 1 つ。マップからは「パックの id/UID」の組で指す（UID はパックの中で一意）。
/// Key は目録の節の中のキー: UID で書いた目録なら UID、名前で書いた古い形なら名前（UID は節と名前から決める。Uids.Derived）。
/// objects/ に置いただけの画像の物は null。Def は定義（UID で書いた目録では name も入っている）
/// </summary>
public sealed record AssetItem(string Section, string Uid, string Name, string? Key, JsonObject Def);

/// <summary>
/// パックの目録（アセットの一覧と、目録そのもの）。zip のパック（ZipPath）か、ディレクトリのパック（Directory。ローカルアセット）。
/// ディレクトリの決まり（どちらも同じ）:
///   pack.json   目録（種類の定義: patterns / doors / pillars / objects / tasks）。
///               節の中のキーはアセットの UID で、定義に表示名 name を書く:
///               "patterns": { "a-7k2m9x": { "name": "wetTiles", "use": "floor", … } }
///               名前をキーにした古い形も読める（UID は、節と名前から Uids.Derived で決める。作り直しても変わらない）
///   images/     パターン・ドアのレールなどの画像
///   objects/    小物・コンソールの画像。目録の objects に書かなくても、置いた画像はそのまま物として使える
///               （名前は objects/ からのパスの拡張子を除いた物。例 objects/polus/panel_data.png → "polus/panel_data"。UID は名前から決める）
///   private/    非公開の素材。private/&lt;節&gt;/&lt;目録のキー&gt;/… は、そのアセットの定義だけが使える。
///               エディタの一覧・ビューアには出さず、マップ・建物からも指せない（ローカルアセットでも同じ）
/// </summary>
public sealed record AssetPack
{
    /// <summary>ローカルアセットのパックの id（参照は "local/UID"）</summary>
    public const string LocalId = "local";
    public const string ObjectsFolder = "objects/";
    /// <summary>描くスクリプト（JavaScript）</summary>
    public const string ScriptsFolder = "scripts/";
    public const string PrivateFolder = "private/";

    /// <summary>非公開の素材のパスか（private/ の下）</summary>
    public static bool IsPrivate(string path) => path.Replace('\\', '/').StartsWith(PrivateFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>アセット（節 section の、目録のキー key）の非公開の素材を置くディレクトリ（private/patterns/a-7k2m9x/）</summary>
    public static string PrivateDir(string section, string key) => $"{PrivateFolder}{section}/{key}/";

    /// <summary>名前で書いた目録のアセットの UID（節と、そろえた名前から決める）</summary>
    public static string DerivedUid(string section, string name) => Uids.Derived(Uids.Asset, $"{section}/{Names.Normalize(name)}");

    public string? ZipPath { get; init; }
    public string? Directory { get; init; }
    /// <summary>中身の読み方（編集中のアセットのように、まだファイルに書いていない物を読むとき）。あればこちらで読む</summary>
    public Func<string, byte[]?>? Reader { get; init; }
    /// <summary>ファイルの中身を見分ける印（中身の変わることがあるパックだけ）</summary>
    public Func<string, string>? Stamp { get; init; }
    /// <summary>ファイルの一覧（GameAssets の media）。Among Us のアセットのパックだけにある</summary>
    public JsonObject? Media { get; init; }
    /// <summary>ゲームの中のデータを使うパックか（Among Us のアセット）</summary>
    public bool IsGame => Media != null;
    /// <summary>この画像が、ゲームの中のどのスプライトか。ゲームの画像でなければ null</summary>
    public GameImage? Game(string inner) => Media?[inner] is JsonObject m && m["sprite"] is { } s ? new((string)s!, (int)m["native"]![0]!, (int)m["native"]![1]!, (string)m["map"]!) : null;
    public bool IsLocal => Directory != null;
    public JsonObject Manifest { get; init; } = new();
    public string Id { get; init; } = "";
    public string Version { get; init; } = "";
    /// <summary>アセット（節の順・目録の順。objects/ に置いただけの物は、objects の目録の物の後ろ）</summary>
    public IReadOnlyList<AssetItem> Items { get; init; } = Array.Empty<AssetItem>();
    /// <summary>すべてのファイル（パックの中のパス。目録は除く）</summary>
    public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();
    /// <summary>images/ と objects/ の中のファイル（パックの中のパス。公開の物だけ）</summary>
    public List<string> Images { get; init; } = new();
    /// <summary>private/ の中のファイル（非公開の素材。持ち主のアセットの定義だけが使う。一覧には出さない）</summary>
    public List<string> PrivateFiles { get; init; } = new();
    Dictionary<string, AssetItem> byUid = new(StringComparer.OrdinalIgnoreCase);

    public static AssetPack Create(JsonObject json, string id, string version, List<string> files, string? zip, string? dir)
    {
        var items = new List<AssetItem>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // UID で書いたアセットを先に数える（名前から決める UID が、それと重ならないように）
        foreach (var section in Sections)
            if (json[section] is JsonObject o)
                foreach (var (k, _) in o)
                    if (Uids.IsUid(k, Uids.Asset)) used.Add(k);
        string Derive(string section, string name)
        {
            var uid = DerivedUid(section, name);
            for (int i = 2; !used.Add(uid); i++) uid = Uids.Derived(Uids.Asset, $"{section}/{Names.Normalize(name)}#{i}");   // まれな重なり
            return uid;
        }
        foreach (var section in Sections)
        {
            if (json[section] is JsonObject o)
                foreach (var (k, v) in o)
                {
                    if (v is not JsonObject def) continue;
                    if (Uids.IsUid(k, Uids.Asset))
                        items.Add(new AssetItem(section, k, def["name"] is JsonValue n && n.TryGetValue<string>(out var nm) && nm.Trim() != "" ? nm : k, k, def));
                    else items.Add(new AssetItem(section, Derive(section, k), k, k, def));
                }
            if (section == "objects" && json[GameAssets.MediaSection] == null)
                foreach (var f in files.Where(f => f.StartsWith(ObjectsFolder, StringComparison.OrdinalIgnoreCase) && f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
                {
                    var name = f[ObjectsFolder.Length..^4];
                    if (items.Any(x => x.Section == "objects" && Names.Same(x.Name, name))) continue;
                    items.Add(new AssetItem("objects", Derive("objects", name), name, null, new JsonObject { ["image"] = f }));
                }
        }
        return new AssetPack
        {
            ZipPath = zip, Directory = dir, Manifest = json, Id = id, Version = version, Items = items, Files = files.Where(f => f != "pack.json").ToList(),
            Images = files.Where(f => f.StartsWith("images/", StringComparison.OrdinalIgnoreCase) || f.StartsWith(ObjectsFolder, StringComparison.OrdinalIgnoreCase)).ToList(),
            PrivateFiles = files.Where(IsPrivate).ToList(),
            byUid = items.ToDictionary(x => x.Uid, StringComparer.OrdinalIgnoreCase),
        };
    }

    /// <summary>マップの中の画像（置いた 3D モデルの、仕上げる前の画像）を、パックの画像と同じように読むための物。アセットは持たない</summary>
    public static AssetPack OfProject(ProjectFiles files) => new() { Id = "model", Key = files.Root, Reader = files.Read, Stamp = files.Stamp };

    /// <summary>
    /// アセットを探す。key が UID ならその UID（節も合う物）。名前なら、その節で名前の合う最初の物
    /// （名前で探すのは、パックの中の定義どうしの参照と、古い形の変換だけ。マップからは UID で指す）
    /// </summary>
    public AssetItem? Find(string section, string key)
    {
        if (Uids.IsUid(key, Uids.Asset)) return byUid.TryGetValue(key, out var it) && it.Section == section ? it : null;
        return Items.FirstOrDefault(x => x.Section == section && Names.Same(x.Name, key));
    }

    /// <summary>UID のアセット（節を問わない。無ければ null）</summary>
    public AssetItem? ByUid(string uid) => byUid.GetValueOrDefault(uid);

    /// <summary>種類の定義（Find の定義）。objects/ に置いただけの物は {"image": パス}</summary>
    public JsonObject? Type(string section, string key) => Find(section, key)?.Def;

    /// <summary>名前をキーにした古い形のアセットがあるか（あれば、エディタ・migrate-uids で UID の形に直す）</summary>
    public bool HasNameKeys => Items.Any(x => x.Key != null && !Uids.IsUid(x.Key, Uids.Asset));

    /// <summary>目録の、種類の定義を書く節</summary>
    public static readonly IReadOnlyList<string> Sections = AssetKind.Written.Select(k => k.Section).ToList();

    /// <summary>
    /// 定義が指す、無い非公開のメディア（private/ の下）。(節, アセットのキー, パス)。
    /// 非公開のメディアは、パックのどのアセットの定義からも使える（マップ・建物からは指せない。前は持ち主のアセットだけだった）
    /// </summary>
    public IEnumerable<(string Section, string Asset, string Path)> PrivateMissing()
    {
        foreach (var section in Sections)
        {
            if (Manifest[section] is not JsonObject o) continue;
            foreach (var (name, def) in o)
                foreach (var s in Strings(def).Where(IsPrivate))
                    if (!PrivateFiles.Any(f => string.Equals(f, s, StringComparison.OrdinalIgnoreCase))) yield return (section, name, s);
        }
    }

    static IEnumerable<string> Strings(JsonNode? n) => n switch
    {
        JsonObject o => o.SelectMany(kv => Strings(kv.Value)),
        JsonArray a => a.SelectMany(Strings),
        JsonValue v when v.TryGetValue<string>(out var s) => new[] { s },
        _ => Array.Empty<string>(),
    };

    /// <summary>パックの中のファイルの中身。無ければ null</summary>
    public byte[]? Read(string inner)
    {
        if (Reader != null) return Reader(inner);
        if (Directory != null)
        {
            var p = Path.GetFullPath(Path.Combine(Directory, inner));
            if (!p.StartsWith(Path.GetFullPath(Directory), StringComparison.OrdinalIgnoreCase) || !File.Exists(p)) return null;   // パックの外は読まない
            return File.ReadAllBytes(p);
        }
        using var z = ZipFile.OpenRead(ZipPath!);
        var e = z.GetEntry(inner);
        if (e == null) return null;
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>ファイルを見分ける鍵（読んだ画像を覚えておくとき用）。編集中のパックは、中身が変わるたびに別の鍵にする</summary>
    public string Key { get => key ?? ZipPath ?? Directory ?? Id; init => key = value; }
    readonly string? key;

    /// <summary>読んだ画像を覚えておくときの鍵（中身が変われば変わる）</summary>
    public string FileKey(string inner) => $"{Key}|{inner}|{Stamp?.Invoke(inner)}";

    /// <summary>パックの中の画像の大きさ（PNG の頭を読む）。無ければ null</summary>
    public (int Width, int Height)? ImageSize(string inner)
    {
        if (Media != null) return Media[inner] is JsonObject m ? GameAssets.Size(m) : null;
        var head = Read(inner);
        if (head == null || head.Length < 24 || head[1] != 'P' || head[2] != 'N' || head[3] != 'G') return null;
        int Be(int i) => head[i] << 24 | head[i + 1] << 16 | head[i + 2] << 8 | head[i + 3];
        return (Be(16), Be(20));
    }
}
