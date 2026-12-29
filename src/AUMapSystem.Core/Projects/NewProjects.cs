using System.Text.RegularExpressions;


namespace AUMapSystem.Core;

/// <summary>
/// 新しいプロジェクトの入力の問題。Key は問題の種類（nameEmpty・nameBadChars・locationEmpty・locationMissing・folderNotEmpty・mapIdInvalid）、
/// Value は文章に差し込む値。文章は画面の側（Ui.ja.json の newProject.problem.&lt;Key&gt;）
/// </summary>
public sealed record NewProjectProblem(string Key, string? Value = null);

/// <summary>
/// 新しいプロジェクトを作る（スタート画面の「新規作成する」）。どちらも &lt;場所&gt;/&lt;名前&gt;/ のディレクトリを作り、その中に置く:
///   マップ      &lt;名前&gt;.aumap（建物も使うパックも無いマップ）と map/buildings/
///   アセット    &lt;名前&gt;.auasset と assets/（CreateAssets）
/// </summary>
public static class NewProjects
{
    static readonly Regex IdPattern = new(@"^[A-Za-z][A-Za-z0-9_.-]*$");
    static readonly char[] BadNameChars = Path.GetInvalidFileNameChars();

    /// <summary>名前から、id の候補（英数字だけの lowerCamelCase。英字で始まらなければ頭に "my" を付ける）</summary>
    public static string SuggestId(string name)
    {
        var words = Regex.Split(name, @"[^A-Za-z0-9]+").Where(w => w.Length > 0).ToList();
        if (words.Count == 0) return "";
        var id = string.Concat(words.Select((w, i) => i == 0 ? char.ToLowerInvariant(w[0]) + w[1..] : char.ToUpperInvariant(w[0]) + w[1..]));
        return char.IsLetter(id[0]) ? id : "my" + char.ToUpperInvariant(id[0]) + id[1..];
    }

    /// <summary>プロジェクトのディレクトリ（&lt;場所&gt;/&lt;名前&gt;）</summary>
    public static string Folder(string location, string name) => Path.Combine(location, name.Trim());

    /// <summary>
    /// 名前・場所の問題（無ければ空）。名前はファイル名に使える文字だけ。場所は在るディレクトリ。
    /// プロジェクトのディレクトリが在れば、空のときだけ使う
    /// </summary>
    public static List<NewProjectProblem> LocationProblems(string name, string location)
    {
        var outp = new List<NewProjectProblem>();
        var n = name.Trim();
        if (n.Length == 0) outp.Add(new("nameEmpty"));
        else if (n.IndexOfAny(BadNameChars) >= 0 || n is "." or "..") outp.Add(new("nameBadChars", n));
        if (string.IsNullOrWhiteSpace(location)) outp.Add(new("locationEmpty"));
        else if (!Directory.Exists(location)) outp.Add(new("locationMissing", location));
        else if (n.Length > 0 && outp.Count == 0 && Directory.Exists(Folder(location, n)) && Directory.EnumerateFileSystemEntries(Folder(location, n)).Any())
            outp.Add(new("folderNotEmpty", Folder(location, n)));
        return outp;
    }

    /// <summary>マップの id の問題（無ければ null）</summary>
    public static NewProjectProblem? MapIdProblem(string id) => IdPattern.IsMatch(id) ? null : new("mapIdInvalid", id);

    /// <summary>
    /// 新しいマップのプロジェクトを作る（&lt;場所&gt;/&lt;名前&gt;/&lt;名前&gt;.aumap と map/buildings/）。作った .aumap のパス。
    /// 表示名は英語の訳に書く（ほかの言語は翻訳のエディタで）。使うパックは組み込みのアセット（aumapDefault）で、マップ・建物のアセットテーマもそのテーマにする。標準のパターンは書かない（テーマから決まる）
    /// </summary>
    public static string CreateMap(string location, string name, string id, string displayName)
    {
        var problems = LocationProblems(name, location);
        if (id.Trim().Length > 0 && MapIdProblem(id.Trim()) is { } bad) problems.Add(bad);   // id は作るときには決めなくてよい
        if (problems.Count > 0) throw new InvalidOperationException(string.Join(", ", problems.Select(p => p.Value != null ? UiText.T("NewProjects.CreateMap.1", new { key = p.Key, valueValue = p.Value }) : p.Key)));
        var dir = Folder(location, name);
        Directory.CreateDirectory(System.IO.Path.Combine(dir, "map", "buildings"));
        var map = new MapDocument
        {
            Id = id,
            Definition = new MapDefinitionSpec { DisplayName = new Dictionary<string, string> { ["English"] = string.IsNullOrWhiteSpace(displayName) ? name.Trim() : displayName.Trim() } },
            // アセットを何も指定していないので、組み込みのアセットと、その 2 つのテーマを使う
            Assets = new AssetRefs { Packs = new() { BuiltinAssets.Ref, GameAssets.Ref } },
            Style = new MapStyle { Wall = new WallStyle(), Themes = BuiltinAssets.Themes },
            Spawn = new SpawnSpec { Center = new WorldPoint(0, 0) },
        };
        var path = System.IO.Path.Combine(dir, name.Trim() + ".aumap");
        File.WriteAllText(path, ModelJson.Write(map));
        return path;
    }

    /// <summary>新しいアセットプロジェクトを作る（&lt;場所&gt;/&lt;名前&gt;/&lt;名前&gt;.auasset と assets/）。作った .auasset のパス。問題は、先に LocationProblems と AssetPackInfo.Validate で調べる</summary>
    public static string CreateAssets(string location, string name, AssetPackInfo info)
    {
        var dir = Folder(location, name);
        Directory.CreateDirectory(dir);
        return AssetProject.Create(Path.Combine(dir, name.Trim() + AssetProject.Extension), info).Path;
    }
}
