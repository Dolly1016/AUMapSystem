using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AUMapSystem.Core;

/// <summary>
/// 診断を表す。
/// </summary>
public sealed record Diagnostic(DiagnosticCode Code, string File, string? Pointer, IReadOnlyDictionary<string, object?> Args)
{
    /// <summary>
    /// 診断の重大さ。
    /// </summary>
    public Severity Severity => DiagnosticText.SeverityOf(Code);

    /// <summary>
    /// 編集の操作を断るエラーか（作っている途中に出るエラーは、断らない）
    /// </summary>
    public bool RefusesEdit => Severity == Severity.Error && !DiagnosticText.IsUnfinished(Code);

    /// <summary>
    /// 表示用のコード。
    /// </summary>
    public string Id => DiagnosticText.IdOf(Code);

    /// <summary>
    /// 本文（既定の言語）。
    /// </summary>
    public string Message => DiagnosticText.Format(this);

    public override string ToString() =>
        $"{Severity.ToString().ToLowerInvariant()} {Id} {Code}: {Message}（{File}{(Pointer != null ? "#" + Pointer : "")}）";

    /// <summary>
    /// 引数のうち、UID（names の鍵）の値を表示名にした写し（画面・ツールの出力で、本文を名前で読めるように）。
    /// データの結び付けは UID なので、診断を作るときは UID のまま渡し、出すときにこれで直す
    /// </summary>
    public Diagnostic WithNames(IReadOnlyDictionary<string, string> names)
    {
        if (!Args.Values.Any(v => v is string s && names.ContainsKey(s))) return this;
        return this with { Args = Args.ToDictionary(kv => kv.Key, kv => kv.Value is string s && names.TryGetValue(s, out var n) ? (object?)n : kv.Value) };
    }
}

/// <summary>見つけた診断を順に溜めるログ。</summary>
public sealed class DiagnosticLog
{
    readonly List<Diagnostic> _items = new();
    public IReadOnlyList<Diagnostic> Items => _items;
    public bool HasErrors => _items.Any(d => d.Severity == Severity.Error);
    public int Count(Severity s) => _items.Count(d => d.Severity == s);

    /// <summary>
    /// 診断を追加する。
    /// </summary>
    public Diagnostic Add(DiagnosticCode code, string file, string? pointer = null, object? args = null)
    {
        var d = new Diagnostic(code, file, pointer, DiagnosticArgs.From(args));
        _items.Add(d);
        return d;
    }

    public Diagnostic Add(DiagnosticException e, string file, string? pointer = null) => Add(e.Code, file, pointer, e.Args);

    public void AddRange(IEnumerable<Diagnostic> items) => _items.AddRange(items);

    /// <summary>UID を表示名にしたログの写し（Diagnostic.WithNames）</summary>
    public DiagnosticLog WithNames(IReadOnlyDictionary<string, string> names)
    {
        var outp = new DiagnosticLog();
        outp.AddRange(_items.Select(d => d.WithNames(names)));
        return outp;
    }
}

/// <summary>診断を投げる例外</summary>
public sealed class DiagnosticException(DiagnosticCode code, object? args = null)
    : Exception($"{DiagnosticText.IdOf(code)} {code}")
{
    public DiagnosticCode Code { get; } = code;
    public IReadOnlyDictionary<string, object?> Args { get; } = DiagnosticArgs.From(args);
    public override string Message => DiagnosticText.Format(Code, Args);
}

/// <summary>差し込む値を辞書にする</summary>
public static class DiagnosticArgs
{
    static readonly IReadOnlyDictionary<string, object?> Empty = new Dictionary<string, object?>();

    public static IReadOnlyDictionary<string, object?> From(object? args)
    {
        switch (args)
        {
            case null: return Empty;
            case IReadOnlyDictionary<string, object?> d: return d;
            case IDictionary<string, object?> d: return new Dictionary<string, object?>(d);
        }
        var o = new Dictionary<string, object?>();
        foreach (var p in args.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)) o[p.Name] = p.GetValue(args);
        return o;
    }
}

/// <summary>
/// 診断の文章。
/// ひな形の {名前} に値を差し込む。{名前:0.00} で数の書式を指定できる。値の無い {名前} はそのまま残す
/// </summary>
public static partial class DiagnosticText
{
    public const string DefaultLanguage = "ja";

    public sealed record Entry(string Title, string Message, string Detail);

    static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, Entry>> Cache = new();

    public static string IdOf(DiagnosticCode code) => $"AUM{(int)code:D4}";

    public static Severity SeverityOf(DiagnosticCode code) => About(code).Severity;

    /// <summary>作っている途中に出るエラーか</summary>
    public static bool IsUnfinished(DiagnosticCode code) => About(code).Unfinished;

    static DiagnosticAttribute About(DiagnosticCode code) =>
        typeof(DiagnosticCode).GetField(code.ToString())?.GetCustomAttribute<DiagnosticAttribute>()
        ?? throw new InvalidOperationException($"{code} に重さ（[Diagnostic]）がありません");

    public static IReadOnlyDictionary<string, Entry> Entries(string language = DefaultLanguage) => Cache.GetOrAdd(language, Load);

    static IReadOnlyDictionary<string, Entry> Load(string language)
    {
        var asm = typeof(DiagnosticText).Assembly;
        using var s = asm.GetManifestResourceStream($"AUMapSystem.Core.Messages.{language}.json")
                      ?? throw new InvalidOperationException($"診断の文章のリソース（{language}）がありません");
        using var doc = JsonDocument.Parse(s);
        var outp = new Dictionary<string, Entry>();
        foreach (var p in doc.RootElement.GetProperty("messages").EnumerateObject())
            outp[p.Name] = new Entry(p.Value.GetProperty("title").GetString() ?? "", p.Value.GetProperty("message").GetString() ?? "",
                                     p.Value.TryGetProperty("detail", out var dt) ? dt.GetString() ?? "" : "");
        return outp;
    }

    public static Entry? Find(DiagnosticCode code, string language = DefaultLanguage) =>
        Entries(language).TryGetValue(code.ToString(), out var e) ? e : null;

    public static string Title(DiagnosticCode code, string language = DefaultLanguage) => Find(code, language)?.Title ?? code.ToString();

    public static string Detail(DiagnosticCode code, string language = DefaultLanguage) => Find(code, language)?.Detail ?? "";

    public static string Format(Diagnostic d, string language = DefaultLanguage) => Format(d.Code, d.Args, language);

    public static string Format(DiagnosticCode code, IReadOnlyDictionary<string, object?> args, string language = DefaultLanguage)
    {
        var e = Find(code, language);
        if (e == null) return $"{code} " + string.Join(", ", args.Select(kv => $"{kv.Key}={kv.Value}"));
        return Placeholder().Replace(e.Message, m =>
        {
            var name = m.Groups[1].Value;
            if (!args.TryGetValue(name, out var v)) return m.Value;
            var fmt = m.Groups[2].Success ? m.Groups[2].Value : null;
            return v switch
            {
                null => "null",
                IFormattable f => f.ToString(fmt, CultureInfo.InvariantCulture),
                IEnumerable<string> list => string.Join(", ", list),
                _ => v.ToString() ?? "",
            };
        });
    }

    /// <summary>ひな形に出てくる差し込みの名前</summary>
    public static IEnumerable<string> PlaceholderNames(string template) => Placeholder().Matches(template).Select(m => m.Groups[1].Value).Distinct();

    [GeneratedRegex(@"\{(\w+)(?::([^}]+))?\}")]
    private static partial Regex Placeholder();
}
