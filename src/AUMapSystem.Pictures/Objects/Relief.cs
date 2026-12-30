namespace AUMapSystem.Draw;

/// <summary>金属や樹脂の物の、決まった凹凸</summary>
static class Relief
{
    /// <summary>箱の面の縁の内側に、もう 1 本の細い線</summary>
    public static void Frame(Brush brush, Face face)
    {
        const double In = 0.08, Out = 1 - In;
        foreach (var side in new List<double[]>[] { [[In, In], [Out, In]], [[Out, In], [Out, Out]], [[Out, Out], [In, Out]], [[In, Out], [In, In]] })
        {
            using var line = Curve.Of(side, false, face.At);
            brush.Crease(line, 1.9f, Tones.Seam(face.Color));
        }
    }

    /// <summary>筒の上の縁の、明るい帯</summary>
    public static void Lip(Brush brush, Face face)
    {
        float wide = Math.Min(face.Tall * 0.12f, 7), at = wide * 0.6f / face.Tall;
        // 見る向きを変えても端で切れないように、1 周する
        using var line = Curve.Of([[-0.5, at], [0, at], [0.5, at], [1, at], [1.5, at]], false, face.At);
        brush.Outline(line, wide, Tones.Sheen(face.Color));
    }
}
