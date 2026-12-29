using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AUMapSystem.Editor;

/// <summary>
/// アセットパックのウィンドウ。左に、手元にある物と、マップが使用している物。右に、選んだアセットパックのバージョンとアセット。
/// 追加・削除・バージョンの変更は、押すたびにマップへ書く（主な画面の Ctrl+Z で元に戻せる）
/// </summary>
public sealed class PackWindow : Window
{
    /// <summary>一覧の 1 行: 同じ id のアセットパック。Versions は新しい順、Used はマップで使用しているバージョン（使用していなければ null）</summary>
    internal sealed record Row(string Id, string Name, IReadOnlyList<StoredPack> Versions, string? Used);

    /// <summary>出す使用箇所の数（残りは数だけ）</summary>
    const int MaxUses = 8;

    readonly MapSession session;
    internal readonly ListBox List = new() { Width = 280, Background = AppTheme.Panel };
    internal readonly PropertySheet Sheet = new(90) { Margin = new Thickness(12, 8) };
    internal readonly AssetListPanel Assets = new(null);
    internal readonly StatusBar Status = new();
    readonly AssetStore store = new();
    readonly Dictionary<string, AssetPack> contents = new();
    List<Row> rows = [];
    string? version;      // 選んだバージョン
    bool filling, busy;

    internal IReadOnlyList<Row> Rows => rows;
    internal Row? Current => (List.SelectedItem as ListBoxItem)?.Tag as Row;

    public PackWindow(MapSession session)
    {
        this.session = session;
        Title = UiText.T("pack.title");
        Width = 1180; Height = 680; MinWidth = 820; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var import = new Button { Content = UiText.T("pack.import"), Margin = new Thickness(6, 0) };
        import.Click += async (_, _) => { if (await PickZip() is { } path) await Import(path); };
        var main = new DockPanel();
        DockPanel.SetDock(Sheet, Dock.Top);
        main.Children.AddRange([Sheet, Assets]);
        Content = AppLayout.Shell(import, Status, List, null, main, null, 0);

        List.SelectionChanged += (_, _) => { if (filling) return; version = null; ShowPack(); };
        session.Said += Say;
        session.Reloaded += Refresh;
        Activated += (_, _) => Refresh();                    // ゲームからの取り込みなどで増えた物も出す
        Closed += (_, _) => { session.Said -= Say; session.Reloaded -= Refresh; };
        Refresh();
    }

    void Say(string text) => Status.Message.Text = text;

    void Refresh()
    {
        var used = session.Project.Map.Assets?.Packs ?? [];
        var next = store.List().GroupBy(p => p.Info.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Row(g.Key, NameOf(g.First().Info), g.ToList(), used.FirstOrDefault(u => Names.Same(u.Id, g.Key))?.Version)).ToList();
        // 手元に無い物。マップに同梱した写しがあれば、名前はそこから
        next.AddRange(used.Where(u => !next.Any(r => Names.Same(r.Id, u.Id))).Select(u => new Row(u.Id, Bundled(u.Id) is { } p ? NameOf(AssetPackInfo.FromJson(p.Manifest)) : u.Id, [], u.Version)));
        next = next.OrderBy(r => r.Used == null).ThenBy(r => r.Name, StringComparer.CurrentCulture).ToList();
        bool same = next.Count == rows.Count && next.Zip(rows).All(x => x.First.Id == x.Second.Id && x.First.Used == x.Second.Used && x.First.Versions.SequenceEqual(x.Second.Versions));
        if (!same) Fill(next, Current?.Id);
        ShowPack();
    }

    static string NameOf(AssetPackInfo info) => string.IsNullOrWhiteSpace(info.Name) ? info.Id : info.Name;
    AssetPack? Bundled(string id) => session.Project.Packs.SkipLast(1).FirstOrDefault(p => Names.Same(p.Id, id));

    void Fill(List<Row> next, string? select)
    {
        rows = next;
        filling = true;
        List.Items.Clear();
        foreach (var r in rows)
        {
            var text = new StackPanel { Spacing = 1, Children = { new TextBlock { Text = r.Name, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = r.Id, FontSize = 11, Foreground = AppTheme.Dim } } };
            if (r.Used != null) text.Children.Add(new TextBlock { Text = UiText.T("pack.used", new { version = r.Used }), FontSize = 11 });
            List.Items.Add(new ListBoxItem { Content = text, Tag = r });
        }
        List.SelectedIndex = Math.Max(0, rows.FindIndex(r => select != null && Names.Same(r.Id, select)));
        filling = false;
    }

    void ShowPack()
    {
        Sheet.Clear();
        if (Current is not { } row) return;
        // 使用中のバージョンが手元に無ければ、マップに同梱した写しを見せる
        if (version == null || !row.Versions.Any(v => v.Info.Version == version)) version = row.Used ?? row.Versions[0].Info.Version;
        var stored = row.Versions.FirstOrDefault(v => v.Info.Version == version);
        var pack = stored != null ? Read(stored) : Bundled(row.Id);
        Sheet.Title(row.Name, row.Id);
        var versions = row.Versions.Select(v => v.Info.Version).ToList();
        if (!versions.Contains(version)) versions.Insert(0, version);
        Sheet.Choice(UiText.T("pack.version"), versions.Select(v => new ChoiceItem(v, v == row.Used ? UiText.T("pack.version.used") : null)).ToList(), versions.IndexOf(version), i => { version = versions[i]; ShowPack(); });
        if (stored?.Info.Author is { Length: > 0 } author) Sheet.Row(UiText.T("pack.author"), author);
        if (pack == null) Sheet.Note(UiText.T("pack.missing"));
        var uses = Uses(row.Id);
        if (row.Used != null) Sheet.Row(UiText.T("pack.uses"), uses.Count == 0 ? UiText.T("pack.uses.none")
            : string.Join("、", uses.Take(MaxUses)) + (uses.Count > MaxUses ? UiText.T("pack.uses.more", new { count = uses.Count - MaxUses }) : ""), dim: uses.Count == 0);
        List<(string, Action, bool, string?)> buttons = [];
        if (row.Used == null) buttons.Add((UiText.T("pack.add"), () => _ = Use(row, version), !busy, null));
        else
        {
            if (row.Used != version) buttons.Add((UiText.T("pack.change", new { version }), () => _ = Use(row, version), !busy, null));
            buttons.Add((UiText.T("pack.remove"), () => _ = Remove(row), !busy && uses.Count == 0, null));
        }
        Sheet.Buttons(buttons.ToArray());
        Assets.Show(pack == null ? [] : [pack], session.Project);
    }

    /// <summary>このアセットパックのアセットの、マップでの使い道</summary>
    List<string> Uses(string id) => AssetCatalog.Usage(session.Project).Where(u => u.Key.StartsWith(Names.Normalize(id) + "/", StringComparison.Ordinal)).SelectMany(u => u.Value).Distinct().ToList();

    AssetPack? Read(StoredPack p)
    {
        if (contents.TryGetValue(p.Path, out var pack)) return pack;
        try { return contents[p.Path] = p.Read(); }
        catch (Exception e) when (e is IOException or InvalidDataException) { Say(e.Message); return null; }
    }

    // ---------------------------------------------------------------- 変える

    internal Task Use(Row row, string version) => Apply(
        row.Used == null ? UiText.T("op.label.addPack", new { name = row.Name }) : UiText.T("pack.changeLabel", new { name = row.Name, version }),
        Ops.Op("pack.add", ("id", row.Id), ("version", version)));

    internal Task Remove(Row row) => Apply(UiText.T("op.label.removePack", new { name = row.Name }), Ops.Op("pack.remove", ("id", row.Id)));

    async Task Apply(string label, System.Text.Json.Nodes.JsonObject op)
    {
        if (busy) return;
        busy = true;
        ShowPack();
        try { await session.Apply(label, op); }
        catch (Exception e) when (Faults.IsProcess(e)) { Say(e.Message); }
        finally { busy = false; ShowPack(); }
    }

    async Task<string?> PickZip() => (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
    {
        Title = UiText.T("pack.import"), FileTypeFilter = [new FilePickerFileType(UiText.T("AssetEditorWindow.ExportZip.2")) { Patterns = ["*.zip"] }],
    })).FirstOrDefault()?.TryGetLocalPath();

    /// <summary>zip を手元に取り込んで、一覧で選ぶ（マップには、まだ追加しない）</summary>
    internal async Task Import(string path)
    {
        try
        {
            var r = await Tools.Cli(null, "packs", "--import", path);
            if (r.ExitCode != ExitCodes.Ok) { Say(r.ErrorMessage ?? ""); return; }
            var (id, added) = ((string)r.Output["imported"]!["id"]!, (string)r.Output["imported"]!["version"]!);
            Refresh();
            List.SelectedIndex = rows.FindIndex(x => Names.Same(x.Id, id));
            version = added;
            ShowPack();
            Say(UiText.T("pack.imported", new { id, version = added }));
        }
        catch (Exception e) when (Faults.IsProcess(e)) { Say(e.Message); }
    }
}
