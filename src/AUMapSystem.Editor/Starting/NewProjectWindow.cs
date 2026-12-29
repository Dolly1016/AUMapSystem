using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AUMapSystem.Editor;

/// <summary>
/// 新しいプロジェクトを作るウィンドウ。左でマップかアセットかを選び、右に名前・場所と、選んだ物の設定を入力する。
/// 入力の問題は、入力するたびに右の下に出し、問題があれば「作成」を押せない。作るのは aumap-cli new
/// </summary>
public sealed class NewProjectWindow : Window
{
    public enum Kind { Map, Assets }

    readonly StackPanel kinds = new() { Spacing = 6 };
    readonly StackPanel form = new() { Spacing = 4, Margin = new Thickness(4, 0, 12, 0) };
    readonly TextBlock problems = new() { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };
    readonly Button create = new() { Content = UiText.T("newProject.create"), Padding = new Thickness(20, 5) };
    TextBlock target = new();
    TextBox? idBox, displayBox;
    Kind kind;
    string name = "NewMap", location, id = "", display = "", author = "";
    /// <summary>id を自分で書いた（書くまでは、名前から決める）</summary>
    bool idEdited;
    bool creating;

    /// <summary>作ったプロジェクト（.aumap か .auasset のパス）。作らずに閉じたら null</summary>
    public string? Result { get; private set; }
    internal string Problems => problems.Text ?? "";

    public NewProjectWindow(string location)
    {
        this.location = location;
        Title = UiText.T("newProject.title");
        Width = 900; Height = 560; MinWidth = 760; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Background = AppTheme.Panel;

        var cancel = new Button { Content = UiText.T("newProject.cancel"), Padding = new Thickness(14, 5) };
        cancel.Click += (_, _) => Close();
        create.Classes.Add("accent");
        create.Click += (_, _) => _ = Create();
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { cancel, create } };
        var trouble = new Border { Child = problems, Margin = new Thickness(4, 8, 12, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(trouble, Dock.Bottom);
        var right = new DockPanel { Children = { bottom, trouble, new ScrollViewer { Content = form } } };

        var heading = new TextBlock { Text = UiText.T("newProject.kinds"), FontSize = 18, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(heading, Dock.Top);
        var list = AppTheme.Framed(kinds);
        list.Width = 260;
        var left = new DockPanel { Margin = new Thickness(0, 0, 20, 0), Children = { heading, list } };
        DockPanel.SetDock(left, Dock.Left);
        Content = new DockPanel { Margin = new Thickness(24, 20), Children = { left, right } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        // 作っている間は閉じない（作ったプロジェクトを、開かずに置き去りにしない）
        Closing += (_, e) => e.Cancel = creating;
        Select(Kind.Map);
    }

    // ---------------------------------------------------------------- 種類

    internal void Select(Kind k)
    {
        // 名前を変えていなければ、種類に合った既定の名前にする
        if (name is "NewMap" or "NewAssets") name = k == Kind.Map ? "NewMap" : "NewAssets";
        kind = k;
        kinds.Children.Clear();
        kinds.Children.Add(Tile(Kind.Map, "newProject.kind.map"));
        kinds.Children.Add(Tile(Kind.Assets, "newProject.kind.assets"));
        BuildForm();
    }

    Button Tile(Kind k, string key)
    {
        bool on = kind == k;
        var b = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 10), Tag = k,
            BorderThickness = new Thickness(2), BorderBrush = on ? AppTheme.Accent : Brushes.Transparent, Background = on ? AppTheme.RowSelected : null,
            Content = new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    new TextBlock { Text = UiText.T(key), FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = UiText.T(key + ".sub"), Foreground = AppTheme.Dim, TextWrapping = TextWrapping.Wrap },
                },
            },
        };
        b.Click += (_, _) => Select(k);
        return b;
    }

    // ---------------------------------------------------------------- 設定

    void BuildForm()
    {
        form.Children.Clear();
        idBox = displayBox = null;
        target = new TextBlock { Foreground = AppTheme.Dim, TextWrapping = TextWrapping.Wrap };
        var sheet = new PropertySheet(100);
        form.Children.Add(sheet);
        var pack = kind == Kind.Assets;
        sheet.Title(UiText.T(pack ? "newProject.heading.assets" : "newProject.heading.map"));

        sheet.Section(UiText.T("newProject.section.project"));
        Live(sheet.TextField(UiText.T("newProject.name"), name, UiText.T("newProject.name.placeholder"), _ => { }), t =>
        {
            name = t;
            if (!idEdited && idBox != null) idBox.Text = NewProjects.SuggestId(t);
            if (kind == Kind.Map && displayBox != null) displayBox.PlaceholderText = t;   // 書かなければ、この名前になる
        });
        var place = Live(new TextBox { Text = location, MinHeight = 26, Padding = new Thickness(6, 2) }, t => location = t);
        var browse = new Button { Content = UiText.T("newProject.location.browse"), Padding = new Thickness(10, 2), Margin = new Thickness(6, 0, 0, 0) };
        browse.Click += async (_, _) =>
        {
            var from = Directory.Exists(location) ? await StorageProvider.TryGetFolderFromPathAsync(location) : null;
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiText.T("newProject.location.pickerTitle"), AllowMultiple = false, SuggestedStartLocation = from });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is { } p) place.Text = p;
        };
        DockPanel.SetDock(browse, Dock.Right);
        sheet.Field(UiText.T("newProject.location"), new DockPanel { Children = { browse, place } });
        sheet.MarkRequired(UiText.T("newProject.name"));
        sheet.MarkRequired(UiText.T("newProject.location"));
        sheet.Field(UiText.T("newProject.target"), target);

        sheet.Section(UiText.T(pack ? "newProject.section.pack" : "newProject.section.map"));
        if (!idEdited) id = NewProjects.SuggestId(name);
        idBox = Live(sheet.TextField(UiText.T(pack ? "newProject.pack.id" : "newProject.map.id"), id, UiText.T(pack ? "newProject.pack.id.placeholder" : "newProject.map.id.placeholder"), _ => { }), t =>
        {
            id = t;
            if (idBox!.IsFocused) idEdited = true;
        });
        displayBox = Live(sheet.TextField(UiText.T(pack ? "newProject.pack.displayName" : "newProject.map.displayName"), display, pack ? UiText.T("newProject.pack.displayName.placeholder") : name, _ => { }), t => display = t);
        if (pack) Live(sheet.TextField(UiText.T("newProject.pack.author"), author, null, _ => { }), t => author = t);
        Check();
    }

    /// <summary>入力欄を、入力するたびに反映する</summary>
    TextBox Live(TextBox box, Action<string> set)
    {
        box.TextChanged += (_, _) => { set(box.Text ?? ""); Check(); };
        return box;
    }

    /// <summary>作成先と、入力の問題を出し直す</summary>
    void Check()
    {
        var extension = kind == Kind.Map ? MapProject.Extension : AssetProject.Extension;
        target.Text = name.Trim().Length > 0 && location.Trim().Length > 0 ? Path.Combine(NewProjects.Folder(location.Trim(), name), name.Trim() + extension) : UiText.T("newProject.target.none");
        static string Text(NewProjectProblem p) => UiText.T($"newProject.problem.{p.Key}", new { value = p.Value });
        var found = NewProjects.LocationProblems(name, location.Trim()).Select(Text).ToList();
        if (kind == Kind.Assets)
        {
            var log = new DiagnosticLog();
            new AssetPackInfo(id.Trim(), AssetPackInfo.FirstVersion).Validate(log, extension);
            found.AddRange(log.Items.Select(x => x.Message));
        }
        else if (id.Trim().Length > 0 && NewProjects.MapIdProblem(id.Trim()) is { } bad) found.Add(Text(bad));
        problems.Text = string.Join("\n", found);
        create.IsEnabled = found.Count == 0 && !creating;
    }

    async Task Create()
    {
        creating = true;
        create.IsEnabled = false;
        string? failed = null;
        try
        {
            List<string> args = ["new", location.Trim(), "--kind", kind == Kind.Map ? "map" : "assets", "--name", name.Trim(), "--id", id.Trim()];
            if (display.Trim().Length > 0) args.AddRange(["--display-name", display.Trim()]);
            if (kind == Kind.Assets && author.Trim().Length > 0) args.AddRange(["--author", author.Trim()]);
            var result = await Tools.Cli(null, args.ToArray());
            if (result.ExitCode == ExitCodes.Ok) Result = (string)result.Output["path"]!;
            else failed = result.ErrorMessage;
        }
        catch (Exception e) when (Faults.IsProcess(e)) { failed = e.Message; }
        creating = false;
        if (Result != null) { Close(); return; }
        Check();
        problems.Text = UiText.T("newProject.createFailed", new { error = failed });
    }
}
