using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>コマンドの使い方の誤り（終了コード 2）</summary>
public sealed class UsageException(string message) : Exception(message);

/// <summary>コマンドの終了コード（aumap-cli・aumap-render で共通）</summary>
public static class ExitCodes
{
    public const int Ok = 0;
    /// <summary>できなかった（診断にエラーがある・操作を適用できない）</summary>
    public const int Failed = 1;
    /// <summary>使い方の誤り</summary>
    public const int Usage = 2;
    /// <summary>ほかの変更とぶつかった（読んだ後に変わっていた・ほかの処理が書いている）</summary>
    public const int Conflict = 3;
}

/// <summary>
/// コマンドの引数。「--名前 値」と「--名前」（値なし）を先に宣言し、宣言に無い物は使い方の誤りにする（打ち間違いを黙って無視しない）
/// </summary>
public sealed class CommandLine
{
    readonly Dictionary<string, List<string?>> options = new();
    public IReadOnlyList<string> Positional { get; }

    public CommandLine(IEnumerable<string> args, string[] values, string[] flags)
    {
        var rest = new List<string>();
        var list = args.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i];
            if (!a.StartsWith("--")) { rest.Add(a); continue; }
            if (flags.Contains(a)) options[a] = [null];
            else if (!values.Contains(a)) throw new UsageException($"知らない引数です: {a}");
            else if (i + 1 >= list.Count) throw new UsageException($"{a} の値がありません");
            else if (options.TryGetValue(a, out var given)) given.Add(list[++i]);
            else options[a] = [list[++i]];
        }
        Positional = rest;
    }

    public bool Has(string name) => options.ContainsKey(name);
    /// <summary>値（いくつも書いてあれば、最後の物）</summary>
    public string? Value(string name) => options.GetValueOrDefault(name)?[^1];
    /// <summary>いくつも書ける引数の値</summary>
    public IEnumerable<string> Values(string name) => options.GetValueOrDefault(name)?.OfType<string>() ?? [];
    public string Required(int index, string what) => index < Positional.Count ? Positional[index] : throw new UsageException($"{what}を指定してください");
    public void AtMost(int count) { if (Positional.Count > count) throw new UsageException($"余分な引数です: {Positional[count]}"); }

    /// <summary>引数で渡された入力の中身。「-」なら標準入力（UTF-8）から読む</summary>
    public static string ReadInput(string source)
    {
        if (source != "-") return File.Exists(source) ? File.ReadAllText(source) : throw new UsageException($"ファイルがありません: {source}");
        using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        return reader.ReadToEnd();
    }

    /// <summary>マップ（.aumap のファイルか、それが 1 つだけあるディレクトリ）のパス</summary>
    public string Map(int index = 0) => FindMap(Required(index, "マップ（.aumap）"));

    /// <summary>マップか、アセットプロジェクト（.auasset のファイルか、それが 1 つだけあるディレクトリ）のパス</summary>
    public string Project(int index = 0) => Find(Required(index, "マップ（.aumap）かアセットプロジェクト（.auasset）"), MapProject.Extension, AssetProject.Extension);

    public static string FindMap(string path) => Find(path, MapProject.Extension);

    static string Find(string path, params string[] extensions)
    {
        var kinds = string.Join("・", extensions);
        if (Directory.Exists(path))
        {
            var found = extensions.SelectMany(x => Directory.GetFiles(path, "*" + x)).ToList();
            return found.Count == 1 ? Path.GetFullPath(found[0]) : throw new UsageException(found.Count == 0 ? $"{kinds} がありません: {path}" : $"{kinds} がいくつもあります: {path}");
        }
        if (!File.Exists(path)) throw new UsageException($"ファイルがありません: {path}");
        if (!extensions.Any(x => path.EndsWith(x, StringComparison.OrdinalIgnoreCase))) throw new UsageException($"{kinds} のファイルではありません: {path}");
        return Path.GetFullPath(path);
    }
}

/// <summary>コマンドの出力。標準出力に JSON を 1 つだけ書く</summary>
public static class CommandOutput
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>コマンドを実行する。使い方の誤り・例外を、終了コードと JSON にする。--help なら、使い方だけを書く</summary>
    public static int Run(string[] args, Func<int> command, string usage)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length > 0 && args[0] == "help" || args.Any(a => a is "--help" or "-h")) { Console.WriteLine(usage); return ExitCodes.Ok; }
        if (args is ["--version"]) { Console.WriteLine(typeof(CommandOutput).Assembly.GetName().Version?.ToString(3)); return ExitCodes.Ok; }
        try { return command(); }
        catch (UsageException e)
        {
            Print(Error("usage", e.Message));
            Console.Error.WriteLine(usage);
            return ExitCodes.Usage;
        }
        catch (Exception e) when (Faults.IsFile(e) || e is JsonException or DiagnosticException)
        {
            Print(Error("failed", e.Message));
            return ExitCodes.Failed;
        }
    }

    public static JsonObject Error(string kind, string message) => new() { ["ok"] = false, ["error"] = new JsonObject { ["kind"] = kind, ["message"] = message } };

    public static void Print(JsonNode node) => Console.WriteLine(node.ToJsonString(Options));

    /// <summary>診断の一覧（本文の UID は表示名で）</summary>
    public static JsonArray Diagnostics(DiagnosticLog log, MapProject? project) =>
        new(log.WithNames(Named.Labels(project)).Items.Zip(log.Items, (named, raw) => (JsonNode)new JsonObject
        {
            ["severity"] = named.Severity.ToString().ToLowerInvariant(), ["code"] = named.Id, ["name"] = named.Code.ToString(), ["message"] = named.Message,
            ["file"] = named.File, ["pointer"] = named.Pointer,
            ["args"] = new JsonObject(raw.Args.Select(kv => KeyValuePair.Create(kv.Key, Scalar(kv.Value)))),
        }).ToArray());

    static JsonNode? Scalar(object? v) => v switch
    {
        null => null, double x => x, float x => x, int x => x, bool x => x,
        IEnumerable<string> list => new JsonArray(list.Select(s => (JsonNode?)s).ToArray()),
        _ => v.ToString(),
    };
}
