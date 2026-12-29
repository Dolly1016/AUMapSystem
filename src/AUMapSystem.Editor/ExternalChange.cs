using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace AUMapSystem.Editor;

public enum ExternalChangeChoice { Hold, Overwrite, Discard }

/// <summary>保留する編集。Before は編集を始めたとき、Mine は編集した後、External は外部で変更された後の中身</summary>
public sealed record HeldEdit(string Kind, string Id, string Name, string File, IReadOnlyList<(string Label, JsonArray Ops)> Edits,
    JsonNode? Before, JsonNode? Mine, JsonNode? External, IReadOnlyList<ChangeRecord> ExternalChanges);

/// <summary>
/// 保存していない編集があるのに、同じ物が外部（AI エージェント・aumap-cli・手）で変更されたときの調整。編集を溜めるウィンドウは、すべてこれを使う。
///   Ask       保留・外部の変更を破棄して上書き・現在の編集を破棄 のどれにするかを聞く
///   Write     保留する編集を、AI エージェントが読める JSON に書き出す（&lt;マップ&gt;/.aumap-held/）
///   ShowHeld  書き出したファイルのパスを出す。コピーすると、取り込んだ後は削除してよいことも添える
/// </summary>
public static class ExternalChange
{
    public const string HeldDir = ".aumap-held";
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>since より後の変更のうち、files のどれかを書いた物（手で変えた物は記録に無い）</summary>
    public static List<ChangeRecord> Changes(string root, int since, params IEnumerable<string> files) =>
        ProjectStore.History(root).Where(r => r.Number > since && r.Files.Any(f => files.Any(x => string.Equals(f.Path, ProjectFiles.Normalize(x), StringComparison.OrdinalIgnoreCase)))).ToList();

    /// <summary>どうするかを聞く。選ばずに閉じたら、何も失わない「保留」</summary>
    public static async Task<ExternalChangeChoice> Ask(Window owner, string title, IReadOnlyList<ChangeRecord> changes)
    {
        bool editor = changes.Count > 0 && changes.All(c => c.Author == MapSession.Author);
        return (ExternalChangeChoice)await AppLayout.Ask(owner, title, UiText.T(editor ? "externalChange.askEditor" : "externalChange.ask"), 0,
            UiText.T("externalChange.hold"), UiText.T("externalChange.overwrite"), UiText.T("externalChange.discard"));
    }

    /// <summary>書き出して、そのファイルの絶対パスを返す</summary>
    public static string Write(MapProject project, HeldEdit held)
    {
        var dir = Path.Combine(project.Root, HeldDir);
        Directory.CreateDirectory(dir);
        var ignore = Path.Combine(dir, ".gitignore");
        if (!File.Exists(ignore)) File.WriteAllText(ignore, "*\n");
        var stem = $"{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{string.Concat(held.Name.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'))}";
        var path = Path.Combine(dir, stem + ".json");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{stem}-{i}.json");
        var node = new JsonObject
        {
            ["about"] = UiText.T("heldEdit.about"),
            ["map"] = project.AumapPath,
            ["target"] = new JsonObject { ["kind"] = held.Kind, ["id"] = held.Id, ["name"] = held.Name, ["file"] = held.File },
            ["time"] = DateTimeOffset.Now,
            ["edits"] = new JsonArray(held.Edits.Select(e => (JsonNode)new JsonObject { ["label"] = e.Label, ["ops"] = e.Ops.DeepClone() }).ToArray()),
            ["externalChanges"] = new JsonArray(held.ExternalChanges.Select(c => (JsonNode)new JsonObject
            {
                ["number"] = c.Number, ["time"] = c.Time, ["author"] = c.Author, ["label"] = c.Label, ["ops"] = c.Ops?.DeepClone(),
            }).ToArray()),
            ["before"] = held.Before?.DeepClone(),
            ["mine"] = held.Mine?.DeepClone(),
            ["external"] = held.External?.DeepClone(),
        };
        File.WriteAllText(path, node.ToJsonString(Json) + "\n");
        return path;
    }

    /// <summary>保留したことと、書き出したファイルのパスを出す</summary>
    public static async Task ShowHeld(Window owner, string title, string path)
    {
        var window = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var copy = new Button { Content = UiText.T("externalChange.copyPath") };
        copy.Click += async (_, _) =>
        {
            if (window.Clipboard is not { } clipboard) return;
            await clipboard.SetTextAsync(UiText.T("externalChange.copiedPath", new { path }));
            copy.Content = UiText.T("externalChange.copied");
        };
        var close = new Button { Content = UiText.T("externalChange.close") };
        close.Click += (_, _) => window.Close();
        window.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(16), Spacing = 16,
            Children =
            {
                new TextBlock { Text = UiText.T("externalChange.held") },
                new SelectableTextBlock { Text = path, MaxWidth = 640, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { copy, close } },
            },
        };
        await window.ShowDialog(owner);
    }
}
