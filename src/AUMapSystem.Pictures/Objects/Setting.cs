namespace AUMapSystem.Draw;

/// <summary>形を作るときに、どの形にも共通な事</summary>
/// <param name="Hand">手描きらしさ（0〜1）。形の崩し方と、線の揺れに効く</param>
sealed record Setting(Side Light, float Hand, Random Random)
{
    /// <summary>1 を中心に、手描きらしさに合わせてばらつく倍率。hand が 0 なら 1</summary>
    /// <param name="span">hand が 0.4 のときの、ばらつきの幅</param>
    public float About(float span) => 1 + Off(span);
    /// <summary>0 を中心にばらつく量</summary>
    public float Off(float span) => (Random.NextSingle() * 2 - 1) * span * Hand / 0.4f;
}
