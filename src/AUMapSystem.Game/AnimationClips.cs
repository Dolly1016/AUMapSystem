using AssetsTools.NET;

namespace AUMapSystem.Game;

/// <summary>
/// アニメーション（AnimationClip）の、画像を差し替えるカーブ（SpriteRenderer.m_Sprite の PPtr のカーブ）の最後のコマの画像を求める（ドアの開き切った画像・閉じ切った画像）。
/// ゲームの AnimationClip は Mecanim の形（m_PPtrCurves は空）で、画像の並びは m_ClipBindingConstant.pptrCurveMapping、
/// どの画像を出すかは m_MuscleClip の streamed のカーブの値（並びの番号）にある。
/// streamed のデータは、コマごとに「時刻（float）・キーの数・キー（カーブの番号・係数 4 つ）…」で、最後に時刻が無限大の番兵のコマが付く。
/// 段々の（PPtr の）カーブの値は係数の 4 つ目
/// </summary>
public static class AnimationClips
{
    /// <summary>最後のコマの画像の pathId（読めなければ並びの最後の画像。並びが無ければ 0）</summary>
    public static long LastSprite(AssetTypeValueField clip)
    {
        var mapping = Items(clip["m_ClipBindingConstant"]["pptrCurveMapping"]).Select(BundleAssets.Ptr).ToList();
        if (mapping.Count == 0) return 0;
        // 画像のカーブの番号: バインディングはカーブと同じ順。前のバインディングのカーブの数を足す
        // （Transform の位置・拡大・オイラー角は 3 本、回転は 4 本、ほかは 1 本）。PPtr のカーブが 1 つのときだけ読む
        var bindings = Items(clip["m_ClipBindingConstant"]["genericBindings"]).ToList();
        int pptr = bindings.FindIndex(b => b["isPPtrCurve"].AsByte != 0);
        if (pptr < 0 || bindings.Count(b => b["isPPtrCurve"].AsByte != 0) != 1) return mapping[^1];
        int curve = bindings.Take(pptr).Sum(b => b["typeID"].AsInt == 4 ? b["attribute"].AsUInt switch { 2 => 4, 1 or 3 or 4 => 3, _ => 1 } : 1);
        // PPtr のカーブは streamed のデータに入る（curveCount は数のカーブだけを数え、0 のままのことがある。ゲームのドアの実測）
        var streamed = Items(clip["m_MuscleClip"]["m_Clip"]["data"]["m_StreamedClip"]["data"]).Select(x => x.AsUInt).ToArray();
        int i = LastStreamedValue(streamed, curve) is { } v ? (int)Math.Round(v) : -1;
        return i >= 0 && i < mapping.Count ? mapping[i] : mapping[^1];
    }

    /// <summary>streamed のデータ（uint の並び）の、カーブ curve の最後のキーの値（無ければ null）</summary>
    public static float? LastStreamedValue(uint[] data, int curve)
    {
        float? last = null;
        int at = 0;
        while (at + 2 <= data.Length)
        {
            float time = BitConverter.UInt32BitsToSingle(data[at]);
            int keys = (int)data[at + 1];
            at += 2;
            for (int k = 0; k < keys && at + 5 <= data.Length; k++, at += 5)
                if ((int)data[at] == curve && !float.IsInfinity(time)) last = BitConverter.UInt32BitsToSingle(data[at + 4]);
        }
        return last;
    }

    static IEnumerable<AssetTypeValueField> Items(AssetTypeValueField f) => f["Array"].IsDummy ? f.Children : f["Array"].Children;
}
