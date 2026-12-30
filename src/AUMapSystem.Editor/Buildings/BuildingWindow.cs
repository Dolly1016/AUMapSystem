using System.Text.RegularExpressions;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>建物エディタ。1 つの部屋の建物を、画像を見ながら編集する</summary>
public sealed class BuildingWindow : EditWindow
{
    readonly BuildingEdit edit;
    readonly BuildingCanvas canvas;
    readonly BuildingPanel panel;
    readonly BuildingDrawer drawer;
    readonly PaintTools paint;
    readonly GroupedList<ShapeFeature> features = new();
    readonly GroupedList<string> objects = new();
    readonly StackPanel featurePanel = new() { Spacing = 2, IsVisible = false }, objectPanel = new() { Spacing = 2, IsVisible = false };
    readonly Dictionary<EditorMode, RadioButton> modes = new();
    bool fitted;

    // 画面のテストから触る部品
    internal BuildingEdit Edit => edit;
    internal BuildingCanvas Canvas => canvas;
    internal BuildingDrawer Drawer => drawer;
    internal PaintTools Paint => paint;

    public string BuildingId => edit.Id;

    public BuildingWindow(MapSession session, string building) : this(session, new BuildingEdit(session.Project, building)) { }

    BuildingWindow(MapSession session, BuildingEdit edit) : base(session, edit)
    {
        this.edit = edit;
        canvas = new BuildingCanvas(edit);     // パネルより先に（編集の後、キャンバスが選択を直してから、パネルが作り直す）
        panel = new BuildingPanel(edit, canvas);
        drawer = new BuildingDrawer(edit);
        paint = new PaintTools(this, edit, canvas, drawer, m => status.Message.Text = m);

        panel.PaintFrontRequested += (key, target) => _ = paint.PaintFront(key, target);
        MakeLists();
        var side = new StackPanel { Margin = new Thickness(8), Spacing = 6, Width = 300, Children = { paint.LayerPanel, featurePanel, objectPanel } };
        DockPanel.SetDock(paint.BrushPanel, Dock.Top);
        var right = new DockPanel { Width = 320, Children = { paint.BrushPanel, panel } };
        Content = AppLayout.Shell(MakeTools(), status, side, right, canvas, errors, 200);
        SetMode(EditorMode.View);

        canvas.Message += m => status.Message.Text = m;
        canvas.SnapInfo += m => status.Detail.Text = m ?? "";
        canvas.CursorMoved += p => status.Position.Text = UiText.T("BuildingEditorWindow.BuildingEditorWindow.19", new { x = $"{p.X:0.00}", y = $"{p.Y:0.00}" });
        errors.Activated += d => Show(d.Pointer);
        drawer.Started += () => status.Message.Text = UiText.T("BuildingEditorWindow.Rebuild.1");
        drawer.Drawn += (picture, diagnostics, seconds) =>
        {
            canvas.Show(picture);
            ShowErrors(diagnostics);
            status.Message.Text = UiText.T("BuildingEditorWindow.Rebuild.2", new { totalSeconds = $"{seconds:0.0}" });
            if (!fitted) canvas.FitAll();
            fitted = true;
        };
        drawer.Failed += m => status.Fail($"{UiText.T("MainWindow.Generate.3")} — {m}");
        drawer.Drawn += (_, _, _) => status.Drew();
        Opened += (_, _) => { canvas.FitAll(); canvas.Focus(); };
        Closed += (_, _) => { canvas.Playing = false; drawer.Dispose(); };
        Begin();
        status.Message.Text = UiText.T("BuildingEditorWindow.BuildingEditorWindow.20");
    }

    protected override string Caption => UiText.T("BuildingEditorWindow.OnClosing.1");
    protected override string EditedName => edit.Building.DisplayName;
    protected override string TitleText(string dirty) => UiText.T("BuildingEditorWindow.UpdateTitle.1", new { displayName = edit.Building.DisplayName, dirty });
    protected override bool Operating => canvas.Painting;
    protected override void FocusView() => canvas.Focus();

    protected override void Edited()
    {
        FillLists();
        drawer.Request();
    }

    // ---------------------------------------------------------------- 画面の部品

    Control MakeTools()
    {
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(6, 0),
            Children =
            {
                Icons.Tool(Icons.Save, UiText.T("BuildingEditorWindow.BuildingEditorWindow.2"), () => _ = Save()),
                Icons.Tool(Icons.Undo, UiText.T("BuildingEditorWindow.BuildingEditorWindow.3"), Undo),
                Icons.Tool(Icons.Redo, UiText.T("BuildingEditorWindow.BuildingEditorWindow.4"), Redo),
                DesignTheme.Separator(),
                Icons.Tool(Icons.Fit, UiText.T("BuildingEditorWindow.BuildingEditorWindow.5"), canvas.FitAll),
                DesignTheme.Separator(),
            },
        };
        var play = new ToggleButton { Content = Icons.Line(Icons.Play, DesignTokens.Current.IconSize), Tag = "play" };
        play.Classes.Add("tool");
        ToolTip.SetTip(play, UiText.T("animation.play"));
        play.IsCheckedChanged += (_, _) => canvas.Playing = play.IsChecked == true;
        tools.Children.Add(play);
        tools.Children.Add(DesignTheme.Separator());
        foreach (var (mode, icon, key) in new[]
        {
            (EditorMode.View, Icons.ModeView, "BuildingEditorWindow._mView.1"), (EditorMode.Shape, Icons.ModeShape, "BuildingEditorWindow._mShape.1"),
            (EditorMode.Region, Icons.ModeRegion, "BuildingEditorWindow._mRegion.1"), (EditorMode.Paint, Icons.ModePaint, "BuildingEditorWindow._mPaint.1"),
            (EditorMode.Objects, Icons.ModeObject, "object.mode"),
        })
        {
            var button = new RadioButton { GroupName = "mode" };
            DesignTheme.AsMode(button, icon, UiText.T(key));
            button.IsCheckedChanged += (_, _) => { if (button.IsChecked == true) ModeChanged(mode); };
            modes[mode] = button;
            tools.Children.Add(button);
        }
        return tools;
    }

    public void SetMode(EditorMode mode) => modes[mode].IsChecked = true;

    void ModeChanged(EditorMode mode)
    {
        canvas.Mode = mode;
        featurePanel.IsVisible = mode == EditorMode.Shape;
        objectPanel.IsVisible = mode == EditorMode.Objects;
        paint.ModeChanged();
        canvas.Focus();
    }

    void MakeLists()
    {
        // 概形: 壁の装飾の一覧（辺ごとの設定は辺を選び、ほかはその装飾を選ぶ）
        featurePanel.Children.Add(new TextBlock { Text = UiText.T("BuildingEditorWindow.BuildingEditorWindow.17"), FontWeight = FontWeight.Bold });
        featurePanel.Children.Add(features);
        features.Selected += f =>
        {
            if (f.IsEdgeProperty) canvas.SelectEdge(f.Edges[0]);
            else canvas.SelectFeature(f.Kind, f.Index);
            canvas.Focus();
        };
        features.IsSelected = f => f.IsEdgeProperty
            ? canvas.SelectedEdges.Count == 1 && Names.Same(canvas.SelectedEdges[0], f.Edges[0]) : canvas.SelectedFeature == (f.Kind, f.Index);

        // オブジェクトの一覧と、追加のボタン（アセットを選んで、画面の中央に置く）
        var add = Icons.Tool(Icons.Plus, UiText.T("object.add"), async () =>
        {
            var (chosen, asset) = await AssetPickerWindow.Pick(this, edit.Project, AssetPurpose.ObjectType, null, false);
            if (chosen && asset != null) canvas.AddObject(asset);
            canvas.Focus();
        });
        DockPanel.SetDock(add, Dock.Right);
        var vent = Icons.Tool(Icons.Vent, UiText.T("vent.add"), () => { canvas.AddVent(); canvas.Focus(); });
        DockPanel.SetDock(vent, Dock.Right);
        var model = Icons.Tool(Icons.ModeObject, UiText.T("model.place"), async () =>
        {
            if (await ModelFiles.Pick(StorageProvider) is { } file) canvas.AddModel(file);
            canvas.Focus();
        });
        DockPanel.SetDock(model, Dock.Right);
        objectPanel.Children.Add(new DockPanel { Children = { add, model, vent, new TextBlock { Text = UiText.T("object.list"), FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center } } });
        objectPanel.Children.Add(objects);
        objects.Selected += key => { canvas.SelectObject(key); canvas.Focus(); };
        objects.IsSelected = key => canvas.SelectedObject is { } id && Names.Same(id, key);
        canvas.SelectionChanged += () => { features.Refresh(); objects.Refresh(); };
    }

    void FillLists()
    {
        paint.Refresh();
        var all = ShapeFeatures.List(edit.Building, edit.Project);
        features.Show(Enum.GetValues<FeatureKind>().Select(k => new GroupedSection<ShapeFeature>(ShapeFeatures.KindName(k),
            all.Where(f => f.Kind == k).Select(f => new GroupedItem<ShapeFeature>(f, f.Label)).ToList(), UiText.T("BuildingEditorWindow.ShowFeatures.2"))));
        var placed = edit.Building.Objects ?? new();
        objects.Show(new[] { ObjectLayers.Back, ObjectLayers.Just, ObjectLayers.Front }.Select(layer => new GroupedSection<string>(ObjectLayerChoices.Name(layer),
            placed.Where(o => (ObjectInfo.Of(edit.Project, o)?.Layer ?? ObjectLayers.Just) == layer)
                .Select(o => new GroupedItem<string>(o.Id, canvas.ObjectLabel(o), Icon: o.Console != null ? Icons.Hand : null)).ToList(), UiText.T("object.list.empty"))));
    }

    /// <summary>システムの構成要素を選ぶ</summary>
    public void Reveal(SystemPart part)
    {
        var b = edit.Building;
        int Partition() => b.Interior?.Partitions?.FindIndex(p => p.Doors?.Any(d => Names.Same(d.Id, part.Id!)) == true) ?? -1;
        switch (part.Kind)
        {
            case SystemPartKind.Door when b.Doors?.FindIndex(d => Names.Same(d.Id, part.Id!)) is { } i and >= 0: SetMode(EditorMode.Shape); canvas.SelectFeature(FeatureKind.Door, i); break;
            case SystemPartKind.Door when Partition() is var k and >= 0: SetMode(EditorMode.Region); canvas.SelectPartition(k); break;
            case SystemPartKind.Region:
                SetMode(EditorMode.Region);
                if (b.Interior?.Regions?.Items?.FirstOrDefault(r => part.Id != null && Names.Same(r.Id, part.Id)) is { } region) canvas.SelectRegion(region.Seed); else canvas.ClearSelection();
                break;
            case SystemPartKind.Partition: SetMode(EditorMode.Region); canvas.SelectPartition(int.Parse(part.Id!, System.Globalization.CultureInfo.InvariantCulture)); break;
            case SystemPartKind.Object: SetMode(EditorMode.Objects); canvas.SelectObject(part.Id); break;
        }
    }

    /// <summary>エラー一覧の行の場所（JSON Pointer）の物を選ぶ</summary>
    void Show(string? pointer)
    {
        bool At(string pattern, int count, out int index, out Match m)
        {
            m = Regex.Match(pointer ?? "", pattern);
            return int.TryParse(m.Groups[1].Value, out index) && index < count;
        }
        var b = edit.Building;
        if (At(@"^/outline/vertices/(\d+)", edit.Outline.Vertices.Count, out int i, out _)) { SetMode(EditorMode.Shape); canvas.SelectVertex(edit.Outline.Vertices[i].Id); }
        else if (At(@"^/doors/(\d+)", b.Doors?.Count ?? 0, out i, out _)) { SetMode(EditorMode.Shape); canvas.SelectFeature(FeatureKind.Door, i); }
        else if (At(@"^/windows/(\d+)", b.Windows?.Count ?? 0, out i, out _)) { SetMode(EditorMode.Shape); canvas.SelectFeature(FeatureKind.Window, i); }
        else if (At(@"^/ceilings/(\d+)", b.Ceilings?.Count ?? 0, out i, out _)) { SetMode(EditorMode.Shape); canvas.SelectCeiling(i); }
        else if (At(@"^/interior/pillars/(\d+)", b.Interior?.Pillars?.Count ?? 0, out i, out _)) { SetMode(EditorMode.Shape); canvas.SelectFeature(FeatureKind.Pillar, i); }
        else if (At(@"^/interior/partitions/(\d+)/windows/(\d+)", b.Interior?.Partitions?.Count ?? 0, out i, out var inner) && int.Parse(inner.Groups[2].Value) is var wk && wk < canvas.WindowsOf(i).Count)
        {
            SetMode(EditorMode.Region);
            canvas.SelectWindow(i, wk);
        }
        else if (At(@"^/interior/partitions/(\d+)(?:/points/(\d+))?", b.Interior?.Partitions?.Count ?? 0, out i, out var m))
        {
            SetMode(EditorMode.Region);
            canvas.SelectPartition(i, m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : null);
        }
        else if (At(@"^/interior/regions/items/(\d+)", b.Interior?.Regions?.Items?.Count ?? 0, out i, out _)) { SetMode(EditorMode.Region); canvas.SelectRegion(b.Interior!.Regions!.Items![i].Seed); }
        else if (At(@"^/objects/(\d+)", b.Objects?.Count ?? 0, out i, out _)) { SetMode(EditorMode.Objects); canvas.SelectObject(b.Objects![i].Id); }
    }

    protected override bool KeyPressed(KeyEventArgs e, bool ctrl)
    {
        switch (e.Key)
        {
            case Key.Delete: canvas.DeleteSelected(); break;
            case Key.D when ctrl: canvas.DuplicateSelected(); break;
            case Key.F when !ctrl: canvas.FitAll(); break;
            case Key.D1: SetMode(EditorMode.View); break;
            case Key.D2: SetMode(EditorMode.Shape); break;
            case Key.D3: SetMode(EditorMode.Region); break;
            case Key.D4: SetMode(EditorMode.Paint); break;
            case Key.D5: SetMode(EditorMode.Objects); break;
            case Key.B when !ctrl && canvas.Mode == EditorMode.Paint: paint.SetEraser(false); break;
            case Key.E when !ctrl && canvas.Mode == EditorMode.Paint: paint.SetEraser(true); break;
            case Key.OemOpenBrackets when canvas.Mode == EditorMode.Paint: paint.ScaleBrush(1 / 1.2); break;
            case Key.OemCloseBrackets when canvas.Mode == EditorMode.Paint: paint.ScaleBrush(1.2); break;
            default: return false;
        }
        return true;
    }
}
