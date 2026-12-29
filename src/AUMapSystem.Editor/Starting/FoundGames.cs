using AUMapSystem.Core;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>Steam か Epic Games のライブラリで見つけた Among Us</summary>
/// <param name="Store">steam か epic</param>
public sealed record FoundGame(string Store, string Path);

/// <summary>
/// ライブラリで見つけた Among Us を使うか尋ねる欄。いくつかあれば選んでもらう（Steam を先に出し、選んでおく）。見つからなければ何も出さない。
/// 初回のセットアップと、場所を決めるウィンドウで使う
/// </summary>
public sealed class FoundGames : StackPanel
{
    /// <summary>ライブラリから探す処理（aumap-game find）</summary>
    public delegate Task<IReadOnlyList<FoundGame>> Finder();

    readonly Finder find;
    internal readonly Button Use = new() { Content = UiText.T("foundGames.use"), Padding = new Avalonia.Thickness(16, 6) };
    string? selected;

    /// <summary>使うことにした Among Us のディレクトリ</summary>
    public event Action<string>? Chosen;

    /// <summary>find は、画面のテストで差し替える</summary>
    public FoundGames(Finder? find)
    {
        this.find = find ?? Search;
        IsVisible = false;
        Spacing = 10;
        Use.Classes.Add("accent");
        Use.Click += (_, _) => { if (selected != null) Chosen?.Invoke(selected); };
    }

    static async Task<IReadOnlyList<FoundGame>> Search()
    {
        try { return (await Tools.Game(null, default, "find")).Output["found"]?.AsArray().Select(g => new FoundGame((string)g!["store"]!, (string)g["path"]!)).ToList() ?? []; }
        catch (Exception e) when (Faults.IsProcess(e)) { return []; }
    }

    /// <summary>探して、見つかれば尋ねる</summary>
    /// <param name="other">自分で指定するボタン。尋ねるときは、「これを使う」だけを目立たせる</param>
    public async Task Ask(Button other)
    {
        var games = await find();
        if (games.Count == 0) return;
        static string Store(FoundGame g) => UiText.T("foundGames." + g.Store);
        selected = games[0].Path;
        Children.Clear();
        var stores = string.Join(UiText.T("foundGames.and"), games.Select(Store).Distinct());
        Children.Add(new TextBlock { Text = UiText.T(games.Count == 1 ? "foundGames.one" : "foundGames.many", new { stores }), TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        foreach (var g in games)
        {
            var text = new StackPanel { Children = { new TextBlock { Text = Store(g) }, new TextBlock { Text = g.Path, Foreground = AppTheme.Dim, TextWrapping = TextWrapping.Wrap } } };
            if (games.Count == 1) { Children.Add(text); continue; }
            var choice = new RadioButton { Content = text, IsChecked = g.Path == selected, Tag = g.Path };
            choice.IsCheckedChanged += (_, _) => { if (choice.IsChecked == true) selected = g.Path; };
            Children.Add(choice);
        }
        Use.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(Use);
        other.Classes.Remove("accent");
        IsVisible = true;
    }
}
