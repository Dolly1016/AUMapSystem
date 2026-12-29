using AUMapSystem.Core;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace AUMapSystem.Editor;

/// <summary>
/// 調整レイヤーの設定: 適用先（床・内壁・外壁・領域の境界の壁・柱）、上書きするバリエーションと値、領域（建物全体か、選んだ領域・部屋）
/// </summary>
public sealed class MaskLayerWindow : Window
{
    static readonly (string Id, string Label)[] Faces = MaskTargets.All.Select((id, i) => (id, T($"readonly.{i + 1}"))).ToArray();
    static string T(string key) => UiText.T("MaskLayerSettingsWindow." + key);

    readonly MapProject project;
    readonly Building building;
    readonly MaskLayerSettings? current;
    readonly PropertySheet sheet = new(110) { Margin = new Thickness(14, 10) };
    readonly Button ok = new() { Content = "OK", Padding = new Thickness(16, 4) };
    readonly HashSet<string> faces;
    readonly HashSet<string> regions;
    bool everywhere;
    string dimension, value;

    /// <summary>結果（OK で閉じたときだけ）</summary>
    public MaskLayerSettings? Result { get; private set; }

    // 画面のテストから触る部品
    internal bool CanFinish => ok.IsEnabled;
    internal void SetFaces(params string[] chosen)
    {
        faces.Clear();
        faces.UnionWith(chosen);
        Refresh();
    }

    public MaskLayerWindow(MapProject project, Building building, MaskLayerSettings? current, string title)
    {
        (this.project, this.building, this.current) = (project, building, current);
        Title = title;
        Width = 460; Height = 600; MinWidth = 380; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = AppTheme.Panel;
        faces = new(current == null ? ["floor"] : current.Targets ?? [.. MaskTargets.All]);
        everywhere = current?.Regions == null;
        regions = new(current?.Regions ?? [], StringComparer.OrdinalIgnoreCase);
        (dimension, value) = (current?.Dimension ?? "", current?.Value ?? "");

        var cancel = new Button { Content = T("MaskLayerSettingsWindow.1"), Padding = new Thickness(12, 4) };
        ok.Click += (_, _) => Finish();
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8), Children = { cancel, ok } };
        DockPanel.SetDock(buttons, Dock.Bottom);
        Content = new DockPanel { Children = { buttons, new ScrollViewer { Content = sheet } } };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Enter && !AppLayout.IsTyping(this)) { Finish(); e.Handled = true; }
        };
        Refresh();
    }

    void Finish()
    {
        if (!ok.IsEnabled) return;
        Result = new MaskLayerSettings { Dimension = dimension, Value = value, Targets = MaskTargets.All.Where(faces.Contains).ToList(), Regions = everywhere ? null : regions.ToList() };
        Close();
    }

    /// <summary>選べるバリエーションと値。今の設定がパターンに無くても、選択肢に残す（開いて閉じるだけで変わらないように）</summary>
    List<(string Dimension, List<string> Values)> Choices()
    {
        var list = MaskVariants.List(project, building, faces);
        if (current == null) return list;
        int i = list.FindIndex(d => Names.Same(d.Dimension, current.Dimension!));
        if (i < 0) list.Add((current.Dimension!, [current.Value!]));
        else if (!list[i].Values.Any(v => Names.Same(v, current.Value!))) list[i].Values.Add(current.Value!);
        return list;
    }

    void Refresh()
    {
        var choices = Choices();
        int d = choices.FindIndex(x => Names.Same(x.Dimension, dimension));
        if (d < 0 && choices.Count > 0) (d, value) = (0, "");
        dimension = d < 0 ? "" : choices[d].Dimension;
        var values = d < 0 ? [] : choices[d].Values;
        int v = Math.Max(values.FindIndex(x => Names.Same(x, value)), values.Count > 0 ? 0 : -1);
        value = v < 0 ? "" : values[v];

        sheet.Clear();
        sheet.Title($"{(dimension != "" ? dimension : "?")}={(value != "" ? value : "?")}");
        sheet.Section(T("Refresh.2"));
        foreach (var (id, label) in Faces) sheet.Check(label, faces.Contains(id), null, on => { if (on) faces.Add(id); else faces.Remove(id); Refresh(); });
        if (faces.Count == 0) sheet.Hint(T("Refresh.3"));

        sheet.Section(T("Refresh.4"));
        // 選べる物が無くても、欄は出したまま押せなくする（欄が無いと、何があるはずなのか分からない）
        sheet.Choice(T("Refresh.6"), choices.Select(x => x.Dimension).ToList(), d, i => { (dimension, value) = (choices[i].Dimension, ""); Refresh(); }).IsEnabled = d >= 0;
        sheet.Choice(T("Refresh.7"), values, v, i => { value = values[i]; Refresh(); }).IsEnabled = v >= 0;
        if (d < 0) sheet.Hint(T("Refresh.5"));
        ok.IsEnabled = dimension != "" && value != "" && faces.Count > 0;

        sheet.Section(T("Refresh.8"));
        sheet.Check(T("Refresh.9"), everywhere, null, on => { everywhere = on; Refresh(); });
        if (everywhere) return;
        void Region(string label, string id) => sheet.Check(label, regions.Contains(id), null, on => { if (on) regions.Add(id); else regions.Remove(id); });
        var all = building.Interior?.Regions;
        foreach (var item in all?.Items ?? new()) Region(UiText.T("MaskLayerSettingsWindow.Refresh.10", new { id = item.Id }), item.Id);
        foreach (var room in (all?.Items ?? new()).Select(i => i.Room.Value).Prepend(all?.Default?.Room.Value).OfType<string>().Distinct())
            Region(UiText.T("MaskLayerSettingsWindow.Refresh.11", new { r = Named.RoomLabel(project, room) }), room);
    }
}
