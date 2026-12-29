using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>ツールの結果（標準出力の JSON と終了コード）</summary>
public sealed record ToolResult(int ExitCode, JsonObject Output)
{
    public string? ErrorMessage => (string?)Output["error"]?["message"];

    /// <summary>結果の診断（ツールの JSON を、画面で使う形に戻す）</summary>
    public DiagnosticLog Diagnostics(string key = "diagnostics")
    {
        var log = new DiagnosticLog();
        log.AddRange((Output[key]?.AsArray() ?? []).Where(d => Enum.TryParse<DiagnosticCode>((string?)d!["name"], out _)).Select(d => new Diagnostic(
            Enum.Parse<DiagnosticCode>((string)d!["name"]!), (string?)d["file"] ?? "", (string?)d["pointer"],
            d["args"]!.AsObject().ToDictionary(a => a.Key, a => Value(a.Value)))));
        return log;
    }

    static object? Value(JsonNode? n) => n?.GetValueKind() switch
    {
        null or JsonValueKind.Null => null,
        JsonValueKind.Number => n.GetValue<double>(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => n.AsArray().Select(x => (string?)x ?? "").ToList(),
        _ => n.GetValue<string>(),
    };
}

/// <summary>横に置いた aumap-cli・aumap-render・aumap-game を、別のプロセスとして動かす</summary>
public static class Tools
{
    static readonly CancellationTokenSource closing = new();
    static int running;
    /// <summary>動いているツールの数（画面のテストが、マップを消す前に終わりを待つ）</summary>
    internal static int Running => Volatile.Read(ref running);

    public static Task<ToolResult> Cli(string? input, params string[] args) => Run("aumap-cli", input, args);
    public static Task<ToolResult> Render(string? input, params string[] args) => Run("aumap-render", input, args);
    /// <summary>progress は経過の 1 行ごとに呼ぶ（別のスレッドから）。cancel で、動かしたプロセスを止める</summary>
    public static async Task<ToolResult> Game(Action<string>? progress, CancellationToken cancel, params string[] args)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, closing.Token);
        return await Run("aumap-game", null, args, progress, stop.Token).ConfigureAwait(false);
    }

    /// <summary>エディタを終えるときに、抽出を止める（残ると、エディタの更新や削除ができない）。マップを書く aumap-cli は止めない</summary>
    public static void StopGame() => closing.Cancel();

    static async Task<ToolResult> Run(string tool, string? input, string[] args, Action<string>? progress = null, CancellationToken cancel = default)
    {
        Interlocked.Increment(ref running);
        try { return await Start(tool, input, args, progress, cancel).ConfigureAwait(false); }
        finally { Interlocked.Decrement(ref running); }
    }

    static async Task<ToolResult> Start(string tool, string? input, string[] args, Action<string>? progress, CancellationToken cancel)
    {
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, tool + ".exe"))
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        using var stop = cancel.Register(() => { try { p.Kill(); } catch (InvalidOperationException) { /* もう終わっている */ } });
        var error = ReadError(p.StandardError, progress);
        var output = p.StandardOutput.ReadToEndAsync();
        if (input != null) await p.StandardInput.WriteAsync(input).ConfigureAwait(false);
        p.StandardInput.Close();
        await p.WaitForExitAsync().ConfigureAwait(false);
        var text = await output.ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        try { return new ToolResult(p.ExitCode, JsonNode.Parse(text)!.AsObject()); }
        catch (JsonException) { throw new InvalidOperationException($"{tool} ({p.ExitCode}): {await error.ConfigureAwait(false)}{text}"); }
    }

    static async Task<string> ReadError(StreamReader reader, Action<string>? progress)
    {
        var all = new StringBuilder();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            all.AppendLine(line);
            progress?.Invoke(line);
        }
        return all.ToString();
    }
}
