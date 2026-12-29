namespace AUMapSystem.Core;

/// <summary>
/// データの結び付けに使う UID（DataModel.md の「UID と表示名」）。作るのは、いつもこのクラスで。
/// 形は「種類の頭文字 + '-' + 6 文字の乱数」（例 b-7k2m9x）。乱数の文字は、見間違えやすい 0・1・i・l・o を除いた英小文字と数字。
///   b  建物      d  ドア      v  頂点      r  ゲームの部屋      o  オブジェクト      t  移動装置      a  アセット（パックの中で一意。マップからは「パックの id/UID」の組で指す）
/// 表示名（name）は別に持ち、画面にはそちらを出す。UID は名前を変えても変わらない
/// </summary>
public static class Uids
{
    public const char Building = 'b';
    public const char Door = 'd';
    public const char Vertex = 'v';
    public const char Room = 'r';
    public const char Asset = 'a';
    /// <summary>建物に置いたオブジェクト</summary>
    public const char Object = 'o';
    /// <summary>はしご・ジップライン・移動足場</summary>
    public const char Transport = 't';
    /// <summary>景色（雲・星・雪）</summary>
    public const char Scenery = 's';

    const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";
    const int Length = 6;

    /// <summary>種類 kind の新しい UID。taken が true を返す（使われている）物は避ける</summary>
    public static string New(char kind, Func<string, bool>? taken = null)
    {
        while (true)
        {
            var chars = new char[Length];
            for (int i = 0; i < Length; i++) chars[i] = Alphabet[Random.Shared.Next(Alphabet.Length)];
            var uid = $"{kind}-{new string(chars)}";
            if (taken == null || !taken(uid)) return uid;
        }
    }

    /// <summary>種類 kind の新しい UID（used にある物を避ける。大文字小文字を区別しない）</summary>
    public static string New(char kind, IEnumerable<string> used)
    {
        var set = used.Select(Names.Normalize).ToHashSet();
        return New(kind, u => set.Contains(Names.Normalize(u)));
    }

    /// <summary>
    /// 鍵から決まる UID。名前で書いたパック（UID の無い古い形・ツールで作り直すパック）のアセットに使う。
    /// 同じ鍵からはいつも同じ UID になるので、パックを作り直しても、マップからの参照が変わらない
    /// </summary>
    public static string Derived(char kind, string key)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        var chars = new char[Length];
        for (int i = 0; i < Length; i++) chars[i] = Alphabet[hash[i] % Alphabet.Length];
        return $"{kind}-{new string(chars)}";
    }

    /// <summary>UID の形か（種類を問わない。kind を渡すとその種類か）</summary>
    public static bool IsUid(string? s, char? kind = null) =>
        s != null && s.Length == Length + 2 && s[1] == '-' && (kind == null || s[0] == kind) && s.Skip(2).All(c => Alphabet.Contains(c));
}
