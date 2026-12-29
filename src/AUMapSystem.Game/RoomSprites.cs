using AUMapSystem.Imaging;
using AssetsTools.NET.Extra;

namespace AUMapSystem.Game;

/// <summary>
/// 部屋の画像: マップのアセットバンドルの Sprite のうち、名前が names にある物を描いて返す（名前 → 画像。見つからない名前は入らない）。
/// 画像はスプライトの矩形（m_Rect）の大きさで、メッシュの外は透明（SpriteMesh）。床・壁のメディアを切り出す元（surface_spec.json の src）
/// </summary>
public static class RoomSprites
{
    public static Dictionary<string, Rgba8Image> Read(string bundlePath, IReadOnlySet<string> names, Action<string> log)
    {
        var outp = new Dictionary<string, Rgba8Image>(StringComparer.Ordinal);
        using var b = new BundleAssets(bundlePath, log);
        var last = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var id in b.OfType(AssetClassID.Sprite))
        {
            var name = b.Field(id)?["m_Name"].AsString;
            // 同じ名前のスプライトが複数あれば、バンドルの中で後ろの物（切り出しの範囲は、その画像の画素で書いてある）
            if (name == null || !names.Contains(name)) continue;
            last[name] = id;
        }
        foreach (var (name, id) in last)
            if (b.Sprite(id) is { } sp) outp[name] = sp.Image;
        return outp;
    }
}
