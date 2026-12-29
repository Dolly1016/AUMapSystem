using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>
/// 建物エディタのペイントの部品: 左のレイヤーの一覧と、右の上のブラシの設定。
/// 一覧は、上ほど上のレイヤー（後に適用する）。一番上はカスタムレイヤー（動かせない）、その下がマスク画像の調整レイヤー
/// （ドラッグで、同じマスク画像の中の順序を変える）
/// </summary>
public sealed class PaintTools
{
    const string Custom = "custom";
    const double MaxSize = 300;

    readonly BuildingWindow window;
    readonly BuildingEdit edit;
    readonly BuildingCanvas canvas;
    readonly BuildingDrawer drawer;
    readonly Action<string> say;
    readonly SortableTree tree = new();
    readonly Button add, settings;
    readonly ToggleButton brush = new(), eraser = new();
    readonly Slider size = new() { Minimum = 1, Maximum = MaxSize, Value = 24 }, hardness = new() { Minimum = 0, Maximum = 100, Value = PaintMaskLayer.DefaultHardness * 100 },
        opacity = new() { Minimum = 0, Maximum = 100, Value = 100 };
    /// <summary>一覧の行（"custom" か "マスク画像の ID/レイヤーの Key"）と、その調整レイヤー。Front は、前面マスクを塗る物</summary>
    readonly List<(string Key, Mask? Mask, MaskImage? Image, MaskImage.Layer? Layer, FrontMaskOwner? Front)> rows = new();
    string? selected;
    /// <summary>レイヤーを作っている（建物の画像を描いている）間は、次を受け付けない</summary>
    bool working;

    public StackPanel LayerPanel { get; } = new() { Spacing = 4, IsVisible = false };
    public StackPanel BrushPanel { get; } = new() { Spacing = 4, IsVisible = false, Margin = new Thickness(10, 8, 10, 0) };
    internal SortableTree Tree => tree;
    internal ContextMenu? LastMenu { get; private set; }
    internal Slider SizeSlider => size;

    public PaintTools(BuildingWindow window, BuildingEdit edit, BuildingCanvas canvas, BuildingDrawer drawer, Action<string> say)
    {
        (this.window, this.edit, this.canvas, this.drawer, this.say) = (window, edit, canvas, drawer, say);
        static string T(int n) => UiText.T($"BuildingEditorWindow.BuildingEditorWindow.{n}");

        add = Icons.Tool(Icons.Plus, T(15), OpenAddMenu, small: true);
        settings = Icons.Tool(Icons.Gear, T(16), () => _ = Configure(), small: true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { settings, add } };
        DockPanel.SetDock(buttons, Dock.Right);
        LayerPanel.Children.Add(new DockPanel { Children = { buttons, new TextBlock { Text = T(14), FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center } } });
        LayerPanel.Children.Add(new ScrollViewer { Content = tree, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 260 });
        tree.CanDrop = (key, target) => Row(key)?.Mask is { } mask && Row(target)?.Mask == mask;
        tree.Selected += Select;
        tree.Moved += Move;

        brush.Content = Icons.WithText(Icons.Brush, T(10));
        eraser.Content = Icons.WithText(Icons.Eraser, T(11));
        brush.Click += (_, _) => SetEraser(false);
        eraser.Click += (_, _) => SetEraser(true);
        BrushPanel.Children.Add(new TextBlock { Text = T(12), FontWeight = FontWeight.Bold });
        BrushPanel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { brush, eraser } });
        foreach (var (slider, label) in new[] { (size, T(7)), (hardness, T(8)), (opacity, T(9)) })
        {
            var number = new TextBlock { Width = 44, TextAlignment = TextAlignment.Right, Text = $"{slider.Value:0}" };
            slider.ValueChanged += (_, _) => { number.Text = $"{slider.Value:0}"; UpdateBrush(); };
            DockPanel.SetDock(number, Dock.Right);
            BrushPanel.Children.Add(new StackPanel { Children = { new DockPanel { Children = { number, new TextBlock { Text = label } } }, slider } });
        }
        SetEraser(false);
    }

    (string Key, Mask? Mask, MaskImage? Image, MaskImage.Layer? Layer, FrontMaskOwner? Front)? Row(string? key) => rows.FindIndex(r => r.Key == key) is var i and >= 0 ? rows[i] : null;
    static string KeyOf(string mask, int layer) => $"{mask}/{layer}";

    // ---------------------------------------------------------------- ブラシ

    public void SetEraser(bool erase)
    {
        (brush.IsChecked, eraser.IsChecked) = (!erase, erase);
        UpdateBrush();
    }

    public void ScaleBrush(double by) => size.Value = Math.Clamp(size.Value * by, 1, MaxSize);

    void UpdateBrush()
    {
        canvas.PaintBrush = new BrushSettings(Math.Round(size.Value, 1), Math.Round(hardness.Value / 100, 3), Math.Round(opacity.Value / 100, 3), eraser.IsChecked == true);
        canvas.InvalidateVisual();
    }

    // ---------------------------------------------------------------- 一覧

    public void ModeChanged()
    {
        Refresh();
        if (canvas.Mode == EditorMode.Paint && rows.Count == 0) say(UiText.T("BuildingEditorWindow.ModeChanged.1"));
    }

    /// <summary>一覧を作り直す（選んでいたレイヤーは選び直す。無くなっていたら、一番上の調整レイヤー）</summary>
    public void Refresh()
    {
        rows.Clear();
        foreach (var o in edit.FrontMasks)
            if (edit.Image(o.Mask!.Custom!) is { } front && front.Layers.LastOrDefault(FrontMaskImage.Marks) is { } marked) rows.Add((KeyOf(o.Mask.Custom!, marked.Key), null, front, marked, o));
        if (edit.Building.Artwork != null) rows.Add((Custom, null, null, null, null));
        foreach (var mask in edit.Building.Masks ?? new())
            if (edit.Image(mask) is { } image) rows.AddRange(image.Layers.Reverse().Where(l => l.Adjusts).Select(l => (KeyOf(mask.Id, l.Key), (Mask?)mask, (MaskImage?)image, (MaskImage.Layer?)l, (FrontMaskOwner?)null)));
        // 塗るレイヤーは、読み直しと取り消しの後の付け替えをキャンバスがしている
        if (selected != Custom) selected = canvas.PaintLayer is { } p ? KeyOf(p.Mask, p.Key) : null;
        if (Row(selected) == null) selected = (rows.OrderBy(r => r.Front != null).FirstOrDefault(r => r.Layer != null) is { Key: not null } first ? first : rows.FirstOrDefault()).Key;
        bool several = rows.Select(r => r.Mask?.Id).OfType<string>().Distinct().Count() > 1;
        var nodes = rows.Select(r => r.Front != null
            ? new SortNode { Key = r.Key, Label = UiText.T("frontMask.layer", new { name = r.Front.Label(edit.Project) }), Icon = Icons.Front }
            : r.Layer == null
            ? new SortNode { Key = r.Key, Label = UiText.T("BuildingEditorWindow.BuildLayers.1"), Sub = Path.GetFileName(edit.Building.Artwork!.Image), Icon = Icons.Pen }
            : new SortNode { Key = r.Key, Label = r.Layer.Name, Sub = several ? Path.GetFileName(r.Mask!.Image) : null, Icon = Icons.Adjust, Movable = true }).ToList();
        if (nodes.Count == 0) nodes.Add(new SortNode { Key = "empty", Label = UiText.T("LayerList.Show.1") });
        tree.Show(nodes, selected);
        Apply();
    }

    internal void Select(string? key)
    {
        selected = Row(key)?.Key;
        tree.Select(selected);
        Apply();
    }

    /// <summary>選んだ行に、キャンバスとボタンを合わせる</summary>
    void Apply()
    {
        var row = Row(selected);
        LayerPanel.IsVisible = canvas.Mode == EditorMode.Paint;
        BrushPanel.IsVisible = canvas.Mode == EditorMode.Paint && row?.Layer != null;
        settings.IsEnabled = row is { Front: null };
        if (canvas.PaintLayer is { } p && row?.Layer?.Key == p.Key && (row.Value.Front?.Mask!.Custom ?? row.Value.Mask?.Id) == p.Mask) return;
        canvas.SelectLayer(row?.Front?.Mask!.Custom ?? row?.Mask?.Id, row?.Layer);
    }

    /// <summary>オブジェクトか柵の前面マスクを、塗れるようにする（まだ無ければ作る）。target は、操作でその物を指す引数</summary>
    public async Task PaintFront(string key, JsonNode target)
    {
        FrontMaskOwner? Owner() => edit.FrontMasks.FirstOrDefault(o => key == "edge" ? target.GetValue<string>() is var s && o.Edges.Contains(int.Parse(s[1..])) : o.Selector.Key == key && JsonNode.DeepEquals(o.Selector.Value, target));
        if (Owner() == null)
        {
            if (working) return;
            var op = Op("frontMask.set", (key, target.DeepClone()), ("use", ObjectShapeUses.Custom));
            if (key != "object" && await Picture() is { } picture) op["picture"] = picture;   // 柵は、建物の画像を下に敷く
            if (!window.IsVisible || edit.Apply(UiText.T("frontMask.set.label"), op) == null) return;
        }
        window.SetMode(EditorMode.Paint);
        if (Owner() is { } owner && rows.Find(r => r.Front != null && Names.Same(r.Front.Mask!.Custom!, owner.Mask!.Custom!)) is { Key: { } row }) Select(row);
    }

    void Move(string key, string target, bool after)
    {
        if (Row(key) is not { Mask: { } mask, Image: { } image, Layer: { } layer } || Row(target)?.Layer is not { } to) return;
        var op = Op("maskLayer.order", ("mask", mask.Id), ("layer", BuildingCanvas.LayerSelector(image, layer)), (after ? "after" : "before", BuildingCanvas.LayerSelector(image, to)));
        if (edit.Apply(UiText.T("BuildingEditSession.MoveMaskLayer.1", new { name = layer.Name }), op) != null) say(UiText.T("BuildingEditorWindow.LayerMoved.1", new { label = layer.Name }));
    }

    // ---------------------------------------------------------------- 調整レイヤー

    void OpenAddMenu()
    {
        var adjust = new MenuItem { Header = UiText.T("BuildingEditorWindow.AddLayer.1") };
        var custom = new MenuItem { Header = UiText.T("BuildingEditorWindow.AddLayer.2"), IsEnabled = edit.Building.Artwork == null };
        adjust.Click += (_, _) => _ = Add();
        custom.Click += (_, _) => _ = Export();
        LastMenu = new ContextMenu { Items = { adjust, custom } };
        LastMenu.Open(add);
    }

    async Task Add()
    {
        var dialog = new MaskLayerWindow(edit.Project, edit.Building, null, UiText.T("BuildingEditorWindow.OpenLayerDialogForCheck.2"));
        await dialog.ShowDialog(window);
        if (dialog.Result is not { } s || working) return;
        var op = Op("maskLayer.add", ("dimension", s.Dimension), ("value", s.Value), ("targets", List(s.Targets!)));
        if (s.Regions != null) op["regions"] = List(s.Regions);
        // 選んでいるレイヤーと同じマスク画像に追加する。編集できるマスク画像が無ければ、建物の画像と同じ範囲で作る
        var mask = Row(selected)?.Mask ?? edit.Building.Masks?.FirstOrDefault(m => MaskImage.CanEdit(m.Image));
        if (mask != null) op["mask"] = mask.Id;
        else if (await Picture() is { } picture) op["picture"] = picture;
        if (!window.IsVisible || edit.Apply(UiText.T("BuildingEditSession.public.3", new { name = s.LayerName }), op) == null) return;
        var added = rows.Where(r => r.Layer != null && Names.Same(r.Layer.Name, s.LayerName) && (mask == null || r.Mask!.Id == mask.Id)).ToList();
        if (added.Count > 0) Select(added[0].Key);
        say(UiText.T("BuildingEditorWindow.AddAdjustLayer.1", new { layerName = s.LayerName }));
    }

    /// <summary>カスタムレイヤーを重ねない、今の建物の画像</summary>
    async Task<JsonObject?> Picture()
    {
        working = true;
        try { return await drawer.Plain(); }
        finally { working = false; }
    }

    async Task Configure()
    {
        if (selected == Custom) { await ConfigureCustom(); return; }
        if (Row(selected) is not { Mask: { } mask, Layer: { } layer }) return;
        var before = MaskLayerSettings.Of(mask, layer.Name);
        var dialog = new MaskLayerWindow(edit.Project, edit.Building, before, UiText.T("BuildingEditorWindow.ConfigureLayer.1", new { name = layer.Name }));
        await dialog.ShowDialog(window);
        // 開いている間に読み直していれば、選んでいるレイヤーは付け替わっている
        if (dialog.Result is not { } after || Row(selected) is not { Mask: { } m, Image: { } image, Layer: { } now } || !Names.Same(now.Name, layer.Name)) return;
        var set = new JsonObject();
        if (after.Dimension != before.Dimension) set["dimension"] = after.Dimension;
        if (after.Value != before.Value) set["value"] = after.Value;
        if (!after.Targets!.ToHashSet().SetEquals(before.Targets ?? [.. MaskTargets.All])) set["targets"] = List(after.Targets!);
        if (after.Regions == null != (before.Regions == null) || after.Regions != null && !after.Regions.ToHashSet().SetEquals(before.Regions!)) set["regions"] = after.Regions == null ? null : List(after.Regions);
        if (set.Count == 0) return;
        var op = Op("maskLayer.set", ("mask", m.Id), ("layer", BuildingCanvas.LayerSelector(image, now)), ("set", set));
        if (edit.Apply(UiText.T("BuildingEditSession.ConfigureMaskLayer.2", new { name = after.LayerName }), op) != null)
            say(UiText.T("BuildingEditorWindow.ConfigureLayer.2", new { layerName = after.LayerName }));
    }

    // ---------------------------------------------------------------- カスタムレイヤー

    async Task ConfigureCustom()
    {
        if (edit.Building.Artwork is not { } art) return;
        static string T(int n) => UiText.T($"BuildingEditorWindow.ConfigureCustomLayer.{n}");
        var title = UiText.T("BuildingEditorWindow.BuildLayers.1");
        var dialog = new Window { Title = title, Width = 460, Height = 200, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = AppTheme.Panel };
        var sheet = new PropertySheet(110) { Margin = new Thickness(14, 10) };
        Action Then(Action run) => () => { dialog.Close(); run(); };
        var files = edit.Project.Files;
        sheet.Title(title);
        sheet.Row("PSD", files.Exists(art.Image) ? art.Image : UiText.T("BuildingEditorWindow.ConfigureCustomLayer.3", new { image = art.Image }));
        // まだ保存していない書き出しがある間は、開いて描いても、保存したときの中身と食い違うので開けない
        sheet.Buttons((T(6), Then(() => _ = Export()), true, null), (T(8), Then(() => Open(files.FullPath(art.Image))), files.Exists(art.Image) && !files.Pending(art.Image), null),
            (T(9), Then(drawer.Request), true, null));
        sheet.Button(T(10), Then(() => edit.Apply(UiText.T("BuildingEditSession.RemoveArtwork.1"), Op("building.set", ("set", Of(("artwork", null)))))));
        dialog.Content = new ScrollViewer { Content = sheet };
        await dialog.ShowDialog(window);
    }

    async Task Export()
    {
        if (working) return;
        var picture = await Picture();
        if (!window.IsVisible) return;
        if (picture == null) { say(UiText.T("BuildingEditorWindow.ExportArtwork.1")); return; }
        bool created = edit.Building.Artwork == null;
        if (edit.Apply(UiText.T("BuildingEditSession.public.4"), Op("artwork.export", ("picture", picture))) == null) return;
        if (created) Select(Custom);
        say(created ? UiText.T("BuildingEditorWindow.AddAdjustLayer.1", new { layerName = UiText.T("BuildingEditorWindow.BuildLayers.1") }) : UiText.T("paint.artworkExported"));
    }

    void Open(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { say(UiText.T("BuildingEditorWindow.OpenArtwork.1", new { message = e.Message })); }
    }
}
