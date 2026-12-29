using System.Text.RegularExpressions;

namespace AUMapSystem.Core;

/// <summary>ID・名前の比べ方（DataModel.md の 6 章）: 小文字にして空白を除く</summary>
public static partial class Names
{
    public static string Normalize(string name) => Spaces().Replace(name, "").ToLowerInvariant();

    public static bool Same(string a, string b) => Normalize(a) == Normalize(b);

    /// <summary>種類の参照（"パック id/名前"）を分ける。"/" が無ければ null</summary>
    public static (string Pack, string Name)? SplitAssetRef(string reference)
    {
        int i = reference.IndexOf('/');
        return i <= 0 || i == reference.Length - 1 ? null : (reference[..i], reference[(i + 1)..]);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
