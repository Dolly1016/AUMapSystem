using AUMapSystem.Imaging;
using AUMapSystem.Core;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;
using AssetsTools.NET;

namespace AUMapSystem.Game;

/// <summary>
/// アセットバンドルの中身を読む（ShipReader・RoomSprites で共通）: アセットの木（typetree）・テクスチャ・スプライト。
/// 読んだ物は覚えておく（アトラスは何度も使う）。使い終わったら Dispose でバンドルを閉じる
/// </summary>
public sealed class BundleAssets : IDisposable
{
    readonly AssetsManager _am = new();
    public AssetsFileInstance Inst { get; }
    readonly Dictionary<long, AssetTypeValueField?> _fields = new();
    readonly Dictionary<long, (int W, int H, byte[] Rgba)> _textures = new();
    readonly Dictionary<long, SpriteImage?> _sprites = new();
    readonly Action<string> _log;

    public BundleAssets(string bundlePath, Action<string> log)
    {
        _log = log;
        var bun = _am.LoadBundleFile(bundlePath, true);
        Inst = _am.LoadAssetsFileFromBundle(bun, 0, false);
    }

    public void Dispose() => _am.UnloadAll(true);

    public AssetTypeValueField? Field(long pathId)
    {
        if (pathId == 0) return null;
        if (_fields.TryGetValue(pathId, out var f)) return f;
        var info = Inst.file.GetAssetInfo(pathId);
        return _fields[pathId] = info == null ? null : _am.GetBaseField(Inst, info);
    }

    /// <summary>種類 type のアセットの pathId</summary>
    public IEnumerable<long> OfType(AssetClassID type) => Inst.file.GetAssetsOfType(type).Select(i => i.PathId);

    public int TypeOf(long pathId) => Inst.file.GetAssetInfo(pathId) is { } i ? i.TypeId : -1;

    /// <summary>参照（PPtr）の pathId。別のファイルへの参照は読まない（0）</summary>
    public static long Ptr(AssetTypeValueField f) => f["m_FileID"].AsInt == 0 ? f["m_PathID"].AsLong : 0;

    /// <summary>バンドルの中の別のデータ（音など）の一部。source は archive:/…/ファイルの名前</summary>
    public byte[] Data(string source, long offset, int size)
    {
        var bundle = Inst.parentBundle.file;
        var file = bundle.BlockAndDirInfo.DirectoryInfos.First(d => d.Name == source[(source.LastIndexOf('/') + 1)..]);
        bundle.DataReader.Position = file.Offset + offset;
        return bundle.DataReader.ReadBytes(size);
    }

    /// <summary>スプライトを描いた画像（描けなければ null。理由は log）</summary>
    public SpriteImage? Sprite(long id)
    {
        if (_sprites.TryGetValue(id, out var s)) return s;
        try { return _sprites[id] = SpriteMesh.Render(Field(id)!, Texture); }
        catch (Exception e) { _log(UiText.T("gameImport.spriteFailed", new { name = Field(id)?["m_Name"].AsString, error = e.Message })); return _sprites[id] = null; }
    }

    /// <summary>テクスチャ 1 枚の画像（上の行から）</summary>
    public SpriteImage? Picture(long id)
    {
        if (Field(id) is not { } f) return null;
        var (w, h, rgba) = Texture(id);
        var image = new Rgba8Image(w, h);
        for (int y = 0; y < h; y++) Array.Copy(rgba, (h - 1 - y) * w * 4, image.Data, y * w * 4, w * 4);
        return new SpriteImage(f["m_Name"].AsString, image, 100, 0.5f, 0.5f, 1);
    }

    /// <summary>テクスチャを RGBA（下の行から）にする</summary>
    (int W, int H, byte[] Rgba) Texture(long id)
    {
        if (_textures.TryGetValue(id, out var t)) return t;
        var tf = TextureFile.ReadTextureFile(Field(id) ?? throw new InvalidDataException("texture"));
        var raw = tf.FillPictureData(Inst);   // バンドルの中の別のデータ（.resS）にあるときも読む
        var rgba = raw == null ? null : tf.DecodeTextureRaw(raw, false);
        if (rgba == null || rgba.Length < tf.m_Width * tf.m_Height * 4)
            throw new InvalidDataException($"{tf.m_Name} ({tf.m_TextureFormat})");
        return _textures[id] = (tf.m_Width, tf.m_Height, rgba);
    }
}
