namespace AUMapSystem.Draw;

/// <summary>描く形 1 つと、画像の上の位置まで決まった面</summary>
sealed record Piece(Skin Skin, int Seed, IReadOnlyList<Face> Faces);
