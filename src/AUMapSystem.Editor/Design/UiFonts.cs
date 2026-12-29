using System.Globalization;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>
/// 画面の文字の書体。指定しないと、日本語の漢字が、先に出た別の言語の書体（中国語の Microsoft YaHei など）で描かれることがある。
/// そこで、今の言語（CurrentUICulture）に合った書体を既定にして、ほかの言語の書体は、その後ろの代わり（fallback）に並べる。
/// 翻訳のエディタの言語ごとの欄は、その言語の書体（ForLanguage）で描く
/// </summary>
public static class UiFonts
{
    /// <summary>言語ごとの書体の候補（先にある物から、手元にある物を使う）</summary>
    static readonly (string Culture, string[] Families)[] ByCulture =
    {
        ("ja", new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "MS UI Gothic" }),
        ("zh-Hans", new[] { "Microsoft YaHei UI", "Microsoft YaHei" }),
        ("zh-Hant", new[] { "Microsoft JhengHei UI", "Microsoft JhengHei" }),
        ("ko", new[] { "Malgun Gothic" }),
        ("", new[] { "Segoe UI" }),
    };

    /// <summary>書体のファイル（Windows の Fonts にあるか見る。名前 → ファイルの頭）</summary>
    static readonly Dictionary<string, string> Files = new()
    {
        ["Yu Gothic UI"] = "YuGothR", ["Meiryo UI"] = "meiryo", ["Meiryo"] = "meiryo", ["MS UI Gothic"] = "msgothic",
        ["Microsoft YaHei UI"] = "msyh", ["Microsoft YaHei"] = "msyh", ["Microsoft JhengHei UI"] = "msjh", ["Microsoft JhengHei"] = "msjh",
        ["Malgun Gothic"] = "malgun", ["Segoe UI"] = "segoeui",
    };

    static bool Installed(string family)
    {
        if (!Files.TryGetValue(family, out var stem)) return true;
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        return Directory.Exists(dir) && Directory.EnumerateFiles(dir, stem + ".*").Any();
    }

    static string Key(CultureInfo c)
    {
        var name = c.Name;
        if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            return name.Contains("Hant", StringComparison.OrdinalIgnoreCase) || name.EndsWith("TW") || name.EndsWith("HK") || name.EndsWith("MO") ? "zh-Hant" : "zh-Hans";
        return c.TwoLetterISOLanguageName;
    }

    static IEnumerable<string> Candidates(string culture) =>
        ByCulture.Where(x => x.Culture == culture).SelectMany(x => x.Families).Where(Installed);

    /// <summary>今の言語の書体を先に、ほかの言語の書体を後に（代わりの順）</summary>
    public static IReadOnlyList<string> Order(CultureInfo culture)
    {
        var first = Key(culture);
        var list = Candidates(first).ToList();
        if (first is not ("ja" or "zh-Hans" or "zh-Hant" or "ko")) list.InsertRange(0, Candidates(""));
        foreach (var c in new[] { "", "ja", "zh-Hans", "zh-Hant", "ko" })
            foreach (var f in Candidates(c))
                if (!list.Contains(f)) list.Add(f);
        return list;
    }

    /// <summary>アプリの既定の書体の設定（AppBuilder.With で渡す）</summary>
    public static Avalonia.Media.FontManagerOptions Options()
    {
        var order = Order(CultureInfo.CurrentUICulture);
        return new Avalonia.Media.FontManagerOptions
        {
            DefaultFamilyName = order.FirstOrDefault(),
            FontFallbacks = order.Skip(1).Select(f => new FontFallback { FontFamily = new FontFamily(f) }).ToArray(),
        };
    }

    /// <summary>ゲームの言語（SupportedLangs の名前）の文字を描く書体。CJK 以外は既定（null）</summary>
    public static FontFamily? ForLanguage(string languageId)
    {
        var culture = languageId switch
        {
            "Japanese" => "ja", "SChinese" => "zh-Hans", "TChinese" => "zh-Hant", "Korean" => "ko", _ => null,
        };
        if (culture == null) return null;
        var fams = Candidates(culture).ToList();
        return fams.Count > 0 ? new FontFamily(string.Join(", ", fams)) : null;
    }
}
