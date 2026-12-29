using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace AUMapSystem.Editor;

// ミニゲーム: もとになるゲームのミニゲームと置き換える画像か、プラグインの型
public sealed partial class AssetSheet
{
    void Minigame(AssetEntry e, JsonObject def)
    {
        // ゲームから取り込んだ物（目録に sprites がある）は、このツールで変えない
        bool plugin = def["plugin"] is JsonValue v && v.TryGetValue<bool>(out var on) && on;
        if (def["sprites"] == null)
        {
            sheet.Choice(UiText.T("minigame.kind"), [UiText.T("minigame.kind.base"), UiText.T("minigame.kind.plugin")], plugin ? 1 : 0, i =>
                Set(e, i == 1 ? [("base", null), ("images", null), ("plugin", true)] : [("plugin", null), ("class", null)]));
            if (plugin) { Text(e, def, "minigame.class", "class", "MyPlugin.MyMinigame"); return; }
            // もとを替えると、前のミニゲームの画像は使えない
            sheet.AssetField(UiText.T("minigame.base"), def["base"].Text(), null, AssetPurpose.MinigameType, edit.Project, r => Set(e, ("base", r), ("images", null)), allowNone: false);
        }
        if (edit.Pack.ByUid(e.Uid!) is not { } item || MinigameInfo.Of(edit.Project.Packs, edit.Pack, item) is not { } g) return;
        sheet.Row(UiText.T("minigame.class.game"), g.Class);
        sheet.Section(UiText.T("minigame.images", new { n = g.Images.Count }));
        sheet.Button(UiText.T("minigame.export"), () => _ = ExportImages(e.Name, g), g.Images.Count > 0);
        foreach (var image in g.Images) MinigameImageRow(e, def, image);
    }

    void MinigameImageRow(AssetEntry e, JsonObject def, MinigameImage image)
    {
        // file が null なら、もとの画像に戻す
        (string, JsonNode?)[] With(string? file)
        {
            var images = (def["images"] as JsonObject)?.DeepClone() as JsonObject ?? new JsonObject();
            if (file == null) images.Remove(image.Sprite); else images[image.Sprite] = file;
            return [("images", images.Count == 0 ? null : images)];
        }
        var own = (def["images"] as JsonObject)?[image.Sprite]?.GetValue<string>();
        var (_, change, remove) = ImageParts(e, own, "minigame/" + image.Sprite, file => With(file), () => Set(e, With(null)));
        remove.IsEnabled = own != null;
        change.IsVisible = remove.IsVisible = def["sprites"] == null;
        var thumb = Thumbnail(AssetImages.Get(image.Pack, image.Inner), 56);
        DockPanel.SetDock(thumb, Dock.Left);
        var text = new StackPanel
        {
            Spacing = 3, Margin = new Avalonia.Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new SelectableTextBlock { Text = UiText.T("minigame.image.size", new { sprite = image.Sprite, width = image.Width, height = image.Height }) },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { change, remove } },
            },
        };
        sheet.Children.Add(new DockPanel { Margin = new Avalonia.Thickness(0, 3), Children = { thumb, text } });
    }

    /// <summary>今の画像を、スプライトの名前のファイルに書き出す（手を入れて、取り込み直すため）</summary>
    async Task ExportImages(string name, MinigameInfo g)
    {
        var to = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiText.T("minigame.export") });
        if (to.FirstOrDefault()?.TryGetLocalPath() is not { } parent) return;
        try { window.Say(UiText.T("minigame.exported", new { n = g.Images.Count, dir = WriteImages(parent, name, g) })); }
        catch (Exception x) when (Faults.IsFile(x)) { Failed?.Invoke(x.Message); }
    }

    /// <summary>parent の中に、まだ無い名前のディレクトリを作って書く（ほかのファイルを上書きしない）</summary>
    internal static string WriteImages(string parent, string name, MinigameInfo g)
    {
        static string Clean(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dir = Path.Combine(parent, Clean(name));
        for (int i = 2; Directory.Exists(dir) || File.Exists(dir); i++) dir = Path.Combine(parent, $"{Clean(name)} {i}");
        Directory.CreateDirectory(dir);
        foreach (var i in g.Images)
            if (i.Pack.Read(i.Inner) is { } bytes) File.WriteAllBytes(Path.Combine(dir, Clean(i.Sprite) + ".png"), bytes);
        return dir;
    }
}
