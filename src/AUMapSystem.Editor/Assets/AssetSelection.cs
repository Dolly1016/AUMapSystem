using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>削除の操作 1 つと、記録のラベル・終わったときの知らせ</summary>
public sealed record AssetRemoval(string Label, JsonObject Op, string Done);

/// <summary>アセットのウィンドウで選んでいる物。選んだ物で変わることは、どれもここに聞く</summary>
public abstract record AssetSelection
{
    /// <summary>右の欄に出す</summary>
    internal abstract void Show(AssetSheet sheet);

    /// <summary>まだあればこれ、無くなっていれば代わりに選ぶ物</summary>
    public virtual AssetSelection InPlace(AssetEdit edit) => this;

    /// <summary>木から削除できる物か</summary>
    public virtual bool Removable => false;
    /// <summary>削除の操作（削除できないか、もう無ければ null）</summary>
    public virtual AssetRemoval? Removal(AssetEdit edit) => null;

    /// <summary>選んでいるアセットの UID（アセットでなければ null）</summary>
    public virtual string? AssetUid => null;
    /// <summary>メディアの画像の中を選んでいるか</summary>
    public virtual bool InImages => false;

    /// <summary>アセットパックの情報</summary>
    public sealed record Pack : AssetSelection
    {
        internal override void Show(AssetSheet sheet) => sheet.ShowPack();
    }

    /// <summary>メディア（種類ごと）</summary>
    public sealed record Media : AssetSelection
    {
        internal override void Show(AssetSheet sheet) => sheet.ShowMedia();
    }

    /// <summary>メディアの画像の、ディレクトリ（Rel は images/ からのパス。全体なら空、ほかは / で終わる）</summary>
    public sealed record Images(string Rel = "") : AssetSelection
    {
        public override bool InImages => true;
        internal override void Show(AssetSheet sheet) => sheet.ShowImages(Rel);
    }

    public sealed record File(string Path) : AssetSelection
    {
        public override bool InImages => true;
        public override bool Removable => true;
        internal override void Show(AssetSheet sheet) => sheet.ShowFile(Path);
        public override AssetSelection InPlace(AssetEdit edit) => edit.Pack.Files.Contains(Path) ? this : new Images();
        public override AssetRemoval? Removal(AssetEdit edit) => new(UiText.T("AssetEditSession.RemoveFile.1", new { inner = Path }), Ops.Op("media.remove", ("media", Path)), UiText.T("AssetEditorWindow.RemoveSelected.2", new { path = Path }));
    }

    public sealed record Category(AssetCategory Of) : AssetSelection
    {
        internal override void Show(AssetSheet sheet) => sheet.ShowCategory(Of);
    }

    /// <summary>アセットの種類の中の、表示名の / で区切ったまとまり（Prefix は、全体なら空、ほかは / で終わる）</summary>
    public sealed record Group(AssetGroup Of, string Prefix = "") : AssetSelection
    {
        internal override void Show(AssetSheet sheet) => sheet.ShowGroup(Of, Prefix);
    }

    public sealed record Asset(string Uid) : AssetSelection
    {
        public override string? AssetUid => Uid;
        public override bool Removable => true;
        internal override void Show(AssetSheet sheet) => sheet.ShowAsset(Uid);
        public override AssetSelection InPlace(AssetEdit edit) => edit.Entry(Uid) != null ? this : new Category(AssetCategory.Building);
        public override AssetRemoval? Removal(AssetEdit edit) => edit.Entry(Uid) is not { } e ? null
            : new(UiText.T("AssetEditSession.RemoveAsset.1", new { kind = AssetGroup.Of(e).Label, name = e.Name }), Ops.Op("asset.remove", ("asset", e.Uid)), UiText.T("AssetEditorWindow.RemoveSelected.1", new { name = e.Name }));
    }
}
