using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Operations;

namespace AUMapSystem.Editor;

/// <summary>アセット（マップのローカルアセットか、アセットプロジェクト）の、まだ保存していない編集</summary>
public sealed class AssetEdit : PendingEdit
{
    /// <summary>この編集で変えた、もとからあるファイルの、編集を始めたときの中身（パックの中のパス）</summary>
    readonly Dictionary<string, byte[]> before = new(StringComparer.OrdinalIgnoreCase);
    (MapProject Of, List<AssetEntry> Entries)? listed;

    public AssetEdit(MapProject project) : base("assets", project) => Reset(project);

    public AssetPack Pack => Project.OwnAssets;
    /// <summary>アセットパックの情報（ローカルアセットなら null）</summary>
    public AssetPackInfo? Info => Project.PackInfo;

    /// <summary>アセットの一覧（画像を除く）</summary>
    public IReadOnlyList<AssetEntry> Entries
    {
        get
        {
            if (listed is not { } l || !ReferenceEquals(l.Of, Project)) listed = l = (Project, AssetCatalog.List([Pack], Project.Packs).Where(e => e.Kind != AssetKind.Image).ToList());
            return l.Entries;
        }
    }
    public AssetEntry? Entry(string uid) => Entries.FirstOrDefault(e => string.Equals(e.Uid, uid, StringComparison.OrdinalIgnoreCase));

    /// <summary>今の中身の検査</summary>
    public DiagnosticLog Validate()
    {
        var log = new DiagnosticLog();
        Info?.Validate(log, Project.AumapFile);
        PackValidator.Validate(Pack, log, ProjectFiles.AssetManifest);
        return log;
    }

    // ---------------------------------------------------------------- 編集

    protected override bool Adds(string op) => op is "asset.add" or "media.import";
    /// <summary>名前をキーにした古い形の目録は、編集を始めるときに UID の形にする（保存するときの操作も、同じように直す）</summary>
    protected override MapProject Open(MapProject project) => Normal(project);
    protected override void Opened() => before.Clear();
    protected override void Updated()
    {
        foreach (var f in Origin.OwnAssets.Files.Where(f => !before.ContainsKey(f) && Touched(f)))
            if (Origin.OwnAssets.Read(f) is { } bytes) before[f] = bytes;
    }

    static MapProject Normal(MapProject project)
    {
        var draft = new MapDraft(project);
        return draft.Assets.Changes.Count == 0 ? project : draft.Project;
    }

    /// <summary>アセットのデータを変える（値が null のキーは消す）</summary>
    public bool Set(AssetEntry e, params (string Key, JsonNode? Value)[] set) =>
        Apply(UiText.T("op.label.set", new { name = e.Name }), SetOp(e, set)) != null;
    public static JsonObject SetOp(AssetEntry e, params (string Key, JsonNode? Value)[] set) => Ops.Op("asset.set", ("asset", e.Uid), ("set", Ops.Of(set)));

    /// <summary>ファイルを取り込む操作（path はパックの中のパス）。元のファイルが後で変わっても、選んだときの中身を取り込む</summary>
    public JsonObject Import(string source, string path) => Ops.Op("media.import", ("file", Copy(source)), ("path", path));
    public JsonObject Replace(string media, string source) => Ops.Op("media.replace", ("media", media), ("file", Copy(source)));

    string Copy(string source) => Keep(File.ReadAllBytes(source), source);
    string Keep(byte[] bytes, string name)
    {
        var file = NewFile(Path.GetExtension(name));
        var full = Origin.Files.FullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
        return file;
    }

    // ---------------------------------------------------------------- 外部の変更

    static string In(string inner) => $"{ProjectFiles.AssetDir}/{inner}";

    /// <summary>もとからあるファイルを、この編集で変えたか</summary>
    bool Touched(string inner) => Settled.Files.Pending(In(inner)) && (!Origin.Files.Pending(In(inner)) || Settled.Files.Stamp(In(inner)) != Origin.Files.Stamp(In(inner)));

    static bool Same(AssetItem? a, AssetItem? b) => a == null ? b == null : b != null && a.Name == b.Name && JsonNode.DeepEquals(a.Def, b.Def);

    /// <summary>この編集で変えて、next でも変わっている物: アセット・ファイル・アセットパックの情報</summary>
    (List<AssetItem> Items, List<string> Files, bool Info) Both(MapProject next)
    {
        next = Normal(next);
        var (from, mine, other) = (Origin.OwnAssets, Settled.OwnAssets, next.OwnAssets);
        return (from.Items.Where(i => !Same(i, mine.ByUid(i.Uid)) && !Same(i, other.ByUid(i.Uid))).ToList(),
            before.Where(b => Touched(b.Key) && other.Read(b.Key)?.AsSpan().SequenceEqual(b.Value) != true).Select(b => b.Key).ToList(),
            Origin.PackInfo != Settled.PackInfo && Origin.PackInfo != next.PackInfo);
    }

    public override bool Conflicts(MapProject next) => Both(next) is var (items, files, info) && (items.Count > 0 || files.Count > 0 || info);

    protected override JsonArray Restore(MapProject next)
    {
        var (items, files, info) = Both(next);
        var other = Normal(next).OwnAssets;
        var back = new JsonArray();
        foreach (var f in files)
            back.Add(other.Files.Contains(f, StringComparer.OrdinalIgnoreCase)
                ? Ops.Op("media.replace", ("media", f), ("file", Keep(before[f], f))) : Ops.Op("media.import", ("file", Keep(before[f], f)), ("path", f)));
        foreach (var i in items)
        {
            // もとの定義に無いキーは消す
            var now = other.ByUid(i.Uid)?.Def ?? AssetKind.OfSection(i.Section)!.Template();
            var set = new JsonObject(now.Where(kv => i.Def[kv.Key] == null).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)null)).Concat(i.Def.Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone()))))
            {
                ["name"] = i.Name,
            };
            back.Add(other.ByUid(i.Uid) != null ? Ops.Op("asset.set", ("asset", i.Uid), ("set", set)) : Ops.Op("asset.add", ("section", i.Section), ("name", i.Name), ("uid", i.Uid), ("set", set)));
        }
        if (info) back.Add(Ops.Op("assetPack.set", ("set", InfoOf(Origin))));
        return back;
    }

    static JsonNode? InfoOf(MapProject p) => p.PackInfo is { } i ? Ops.Of(("id", i.Id), ("version", i.Version), ("name", i.Name), ("author", i.Author)) : null;

    public override IReadOnlyList<string> WrittenFiles =>
        [ProjectFiles.AssetManifest, .. Origin.IsAssetProject ? new[] { Origin.AumapFile } : [], .. before.Keys.Select(In)];

    public override HeldEdit Held(MapProject external, IReadOnlyList<ChangeRecord> changes)
    {
        static JsonNode State(MapProject p) => Ops.Of(("info", InfoOf(p)), ("manifest", p.OwnAssets.Manifest.DeepClone()), ("files", Ops.List(p.OwnAssets.Files)));
        return new("assets", Pack.Id, Pack.Id, ProjectFiles.AssetManifest, Edits, State(Origin), State(Settled), State(external), changes);
    }
}
