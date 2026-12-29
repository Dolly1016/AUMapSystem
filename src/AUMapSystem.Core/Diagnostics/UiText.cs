using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// 画面の文章。Resources/Ui.&lt;言語&gt;.json の texts から、キーで引く（今は ja だけ）。
/// JSON は出力のディレクトリ（AUMapEditor.exe の横の Resources/）に写して、起動のたびに読む。文章を変えるときは JSON だけを書き換える。
/// 本文の {名前} は、args（無名の型。new { count = 3 }）の同じ名前の値で置き換える。キーが無ければ「⟦キー⟧」を出す（見落としに気付けるように）
/// </summary>
public static class UiText
{
    public const string Language = "ja";
    static Dictionary<string, string>? texts;

    /// <summary>文章ファイルのパス（出力のディレクトリの Resources/Ui.&lt;言語&gt;.json）</summary>
    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Resources", $"Ui.{Language}.json");

    /// <summary>文章ファイルを読む（texts のキー → 本文）</summary>
    public static Dictionary<string, string> Load(string path)
    {
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        return json["texts"]!.AsObject().ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<string>());
    }

    static Dictionary<string, string> Texts
    {
        get
        {
            if (texts != null) return texts;
            try { texts = Load(FilePath); }
            catch (Exception e) when (Faults.IsUnreadable(e)) { texts = new(); }   // 読めなければ、どの文章も「⟦キー⟧」で出る
            return texts;
        }
    }

    public static bool Has(string key) => Texts.ContainsKey(key);

    /// <summary>キーの文章。キーが無ければ null</summary>
    public static string? Find(string key) => Texts.GetValueOrDefault(key);

    /// <summary>キーの文章（args の値を {名前} に差し込む）</summary>
    public static string T(string key, object? args = null)
    {
        if (!Texts.TryGetValue(key, out var s)) return $"⟦{key}⟧";
        if (args == null) return s;
        foreach (var p in args.GetType().GetProperties())
            s = s.Replace("{" + p.Name + "}", p.GetValue(args)?.ToString() ?? "");
        return s;
    }
}
