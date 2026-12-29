using System.Text.Json.Nodes;
using AUMapSystem.Audio;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>アセットを変える操作（マップのローカルアセットと、アセットプロジェクトのどちらにも使える）</summary>
public abstract record AssetOperation : Operation
{
    public override bool ForAssetProject => true;
    string label = "";
    MapDraft? draft;
    protected override string LabelName(MapDraft draft) => label;

    public sealed override string? Apply(MapDraft draft)
    {
        this.draft = draft;
        (var added, label) = Edit(draft.Assets);
        return added;
    }

    /// <summary>assets を変えて、（追加した物の UID かパス, ラベルに出す名前）を返す</summary>
    protected abstract (string? Added, string Label) Edit(AssetDraft assets);

    protected static string LabelOf(string section, string name) => $"{(AssetKind.OfSection(section) is { } k ? k.Name : section)}「{name}」";

    /// <summary>set で書いたほかのアセット（ミニゲームの base、音）を、表示名でも書けるように、UID に直す</summary>
    protected void ResolveReferences(AssetDraft assets, string section, JsonObject def, JsonObject? set)
    {
        if (section == MinigameInfo.Section && set?["base"] is JsonValue v && v.TryGetValue<string>(out var b) && assets.Pack.ByUid(b) == null) def["base"] = draft!.Asset(section, b);
        SoundReferences.Resolve(draft!, assets.Pack, section, def, set);
    }

    /// <summary>set のキーを def に書く（null は消す）</summary>
    protected static void Merge(JsonObject def, JsonObject? set)
    {
        foreach (var (k, v) in set ?? [])
            if (v == null) def.Remove(k); else def[k] = v.DeepClone();
    }
}

[Operation("asset.add", "op.label.addAsset")]
public sealed record AddAsset : AssetOperation
{
    /// <summary>目録の節（AssetPack.Sections）</summary>
    public required string Section { get; init; }
    public required string Name { get; init; }
    public JsonObject? Set { get; init; }
    /// <summary>UID（消したアセットを、参照を保ったまま元に戻すとき。書かなければ新しく作る）</summary>
    public string? Uid { get; init; }

    protected override (string?, string) Edit(AssetDraft assets)
    {
        if (AssetKind.OfSection(Section) is not { } kind) throw new OperationException("op.error.assetSection", new { section = Section, sections = string.Join(", ", AssetPack.Sections) });
        if (Uid != null && (!Uids.IsUid(Uid, Uids.Asset) || assets.Pack.ByUid(Uid) != null)) throw new OperationException("op.error.badValue", new { path = "uid" });
        var def = kind.Template();
        Merge(def, Set);
        ResolveReferences(assets, Section, def, Set);
        def["name"] = assets.CheckName(kind, Name);
        var uid = Uid ?? Uids.New(Uids.Asset, assets.Pack.Items.Select(i => i.Uid));
        assets.Put(Section, uid, def);
        return (uid, LabelOf(Section, Name.Trim()));
    }
}

[Operation("asset.set", "op.label.set")]
public sealed record SetAsset : AssetOperation
{
    public required string Asset { get; init; }
    public required JsonObject Set { get; init; }

    protected override (string?, string) Edit(AssetDraft assets)
    {
        var item = assets.Asset(Asset);
        var def = (JsonObject)item.Def.DeepClone();
        def["name"] = item.Name;   // 置いただけの画像は、定義に名前が無い
        Merge(def, Set);
        ResolveReferences(assets, item.Section, def, Set);
        if (Set.ContainsKey("name"))
            def["name"] = assets.CheckName(AssetKind.OfSection(item.Section)!, Set["name"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null, item.Uid);
        assets.Put(item.Section, item.Uid, def);
        return (null, LabelOf(item.Section, item.Name));
    }
}

[Operation("asset.remove", "op.label.removeAsset")]
public sealed record RemoveAsset : AssetOperation
{
    public required string Asset { get; init; }

    protected override (string?, string) Edit(AssetDraft assets)
    {
        var item = assets.Asset(Asset);
        assets.Remove(item);
        return (null, LabelOf(item.Section, item.Name));
    }
}

/// <summary>画像（PNG）・スクリプト・音のファイルを読む操作</summary>
public abstract record MediaFileOperation : AssetOperation
{
    /// <summary>ファイル（プロジェクトのディレクトリからの相対パスか絶対パス）</summary>
    public required string File { get; init; }

    /// <summary>to は、置く先のパス。ファイルの種類が合わなければ断る</summary>
    protected byte[] Read(AssetDraft assets, string to)
    {
        byte[] bytes;
        try { bytes = System.IO.File.ReadAllBytes(assets.FullPath(File)); }
        catch (Exception e) when (Faults.IsFile(e) || e is ArgumentException) { throw new OperationException("op.error.imageFile", new { file = File, message = e.Message }); }
        if (SoundData.Known(to))
        {
            try { SoundData.Read(bytes); return bytes; }
            catch (InvalidDataException) { throw new OperationException("op.error.soundFormat", new { file = File }); }
        }
        ReadOnlySpan<byte> png = [0x89, (byte)'P', (byte)'N', (byte)'G'];
        return bytes.AsSpan().StartsWith(png) || File.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ? bytes : throw new OperationException("op.error.mediaFormat", new { file = File });
    }
}

[Operation("media.import", "op.label.addMedia")]
public sealed record ImportMedia : MediaFileOperation
{
    /// <summary>パックの中のパス。書かなければ images/（音は audio/）の下に、もとのファイルの名前で置く</summary>
    public string? Path { get; init; }

    protected override (string?, string) Edit(AssetDraft assets)
    {
        var inner = ProjectFiles.Normalize(Path ?? (SoundData.Known(File) ? SoundAssets.Folder : "images/") + System.IO.Path.GetFileName(File));
        bool folder = new[] { "images/", AssetPack.ObjectsFolder, AssetPack.PrivateFolder }.Any(f => inner.StartsWith(f, StringComparison.OrdinalIgnoreCase));
        bool script = inner.StartsWith(AssetPack.ScriptsFolder, StringComparison.OrdinalIgnoreCase) && inner.EndsWith(".js", StringComparison.OrdinalIgnoreCase);
        bool sound = inner.StartsWith(SoundAssets.Folder, StringComparison.OrdinalIgnoreCase) && SoundData.Known(inner);
        if (!folder && !script && !sound || inner.Split('/').Any(p => p is "" or "." or ".." || p.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) || !script && !sound && !inner.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new OperationException("op.error.mediaPath", new { path = inner });
        var bytes = Read(assets, inner);
        inner = assets.NewMedia(inner);
        assets.SetMedia(inner, bytes);
        return (inner, inner);
    }
}

[Operation("media.replace", "op.label.replaceMedia")]
public sealed record ReplaceMedia : MediaFileOperation
{
    public required string Media { get; init; }

    protected override (string?, string) Edit(AssetDraft assets)
    {
        var inner = assets.Media(Media);
        assets.SetMedia(inner, Read(assets, inner));
        return (null, inner);
    }
}

[Operation("media.remove", "op.label.removeMedia")]
public sealed record RemoveMedia : AssetOperation
{
    public required string Media { get; init; }

    protected override (string?, string) Edit(AssetDraft assets)
    {
        var inner = assets.Media(Media);
        assets.SetMedia(inner, null);
        return (null, inner);
    }
}

[Operation("media.publish", "op.label.publishMedia")]
public sealed record PublishMedia : AssetOperation
{
    public required string Media { get; init; }
    public required bool Public { get; init; }

    /// <summary>公開は images/、非公開は private/ の下の、同じ相対パス。objects/ の画像は、置くだけで物になるので変えられない</summary>
    protected override (string?, string) Edit(AssetDraft assets)
    {
        const string Images = "images/";
        var inner = assets.Media(Media);
        if (AssetPack.IsPrivate(inner) != Public) return (null, inner);
        var to = Public ? Images + inner[AssetPack.PrivateFolder.Length..]
            : inner.StartsWith(Images, StringComparison.OrdinalIgnoreCase) ? AssetPack.PrivateFolder + inner[Images.Length..] : throw new OperationException("op.error.mediaPublic", new { path = inner });
        assets.MoveMedia(inner, assets.NewMedia(to));
        return (null, inner);
    }
}

[Operation("assetPack.set", "AssetEditSession.SetInfo.1")]
public sealed record SetPackInfo : AssetOperation
{
    public required Patch<AssetPackInfo> Set { get; init; }

    protected override (string?, string) Edit(AssetDraft assets)
    {
        var now = Set.Apply(assets.Info ?? throw new OperationException("op.error.notAssetProject"));
        assets.SetInfo(now with { Id = now.Id ?? "", Version = now.Version ?? "1.0.0" });
        return (null, "");
    }
}
