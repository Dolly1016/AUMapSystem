using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AUMapSystem.Editor;

/// <summary>主な画面: 上にメニュー、左に建物のヒエラルキー、中央にマップのビューとエラー一覧、右にインスペクタ、下に状態</summary>
public sealed class MainWindow : Window
{
    const double MaxPpu = 100;

    readonly MapCanvas canvas = new();
    /// <summary>景色とパララックスを動かして見る</summary>
    readonly ToggleButton play = new()
    {
        Content = Icons.Line(Icons.Play, DesignTokens.Current.IconSize), Tag = "play", Background = AppTheme.Panel, Margin = new Thickness(8),
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
    };
    internal ToggleButton PlayButton => play;
    readonly MapTree tree = new();
    readonly SystemTree systems = new();
    readonly TabControl side;
    readonly InspectorPanel inspector = new();
    readonly ErrorListPanel errors = new();
    readonly AssetListPanel assets;
    readonly StatusBar status = new();
    readonly Menu menu;
    readonly MenuItem recent = new() { Header = UiText.T("MainWindow._recentMenu.1") };
    readonly HashSet<string> overlays = new();
    readonly DispatcherTimer viewSettled;
    MapSession? session;

    // 画面のテストから触る部品
    internal MapSession? Session => session;
    internal MapCanvas Canvas => canvas;
    internal MapTree Tree => tree;
    internal SystemTree Systems => systems;
    internal TabControl Side => side;
    internal InspectorPanel Inspector => inspector;
    internal AssetListPanel Assets => assets;
    internal string StatusMessage => status.Message.Text ?? "";

    public MainWindow(string? path) : this()
    {
        Opened += (_, _) => { if (path != null) Open(path); };
    }

    /// <summary>読み終えたマップを開く（session は、このウィンドウが閉じるときに片付ける）</summary>
    public MainWindow(MapSession session) : this()
    {
        Opened += (_, _) => Show(session);
    }

    MainWindow()
    {
        Title = "AUMapEditor";
        Width = 1400; Height = 900;
        menu = MakeMenu();
        var packs = new Button { Content = UiText.T("pack.menu"), Padding = new Thickness(10, 2) };
        packs.Click += (_, _) => OpenPacks();
        assets = new AssetListPanel(AssetKind.Pattern, packs);
        side = new TabControl
        {
            Width = 320, Padding = new Thickness(8),
            Items = { new TabItem { Header = UiText.T("side.hierarchy"), Content = tree }, new TabItem { Header = UiText.T("side.systems"), Content = systems } },
        };
        side.SelectionChanged += (_, e) => { if (e.Source == side) Select(canvas.Selected); };
        systems.Picked += PickSystem;
        systems.OpenRequested += OpenPart;
        systems.SettingsRequested += OpenSettings;
        play.Classes.Add("tool");
        ToolTip.SetTip(play, UiText.T("scenery.play"));
        play.IsCheckedChanged += (_, _) => { if (session != null) session.Playing = play.IsChecked == true; };
        Content = AppLayout.Shell(menu, status, side, inspector, new Panel { Children = { canvas, play } }, errors, 220, assets);
        FillRecent();

        viewSettled = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Look());
        viewSettled.Stop();
        canvas.ViewChanged += () => { viewSettled.Stop(); viewSettled.Start(); };
        canvas.CursorMoved += w => status.Position.Text = $"x {w.X:0.00}  y {w.Y:0.00}";
        canvas.Picked += Select;
        tree.Picked += Select;
        tree.Requested += (label, op) => _ = session?.Apply(label, op);
        tree.AddBuildingRequested += () => _ = AddBuilding();
        tree.AddBackgroundRequested += () => _ = AddBackground();
        tree.AddObjectRequested += () => _ = AddObject();
        tree.AddModelRequested += () => _ = AddModel();
        tree.AddVentRequested += () => _ = AddVent();
        tree.AddTransportRequested += kind => _ = AddTransport(kind);
        canvas.TransportMoved += (id, op) => _ = session?.Apply(UiText.T("transport.edit.label", new { name = TransportName(id) }), op);
        tree.AddSceneryRequested += kind => _ = AddScenery(kind);
        tree.AddUnderlayRequested += () => _ = AddUnderlay();
        tree.DuplicateRequested += id => _ = Duplicate(id);
        tree.CorridorRequested += (from, to) => _ = AddCorridor(new LinkEnd { Building = from }, new LinkEnd { Building = to });
        canvas.UnderlayMoved += (id, at) => _ = session?.Apply(UiText.T("underlay.editLabel", new { name = id }), Ops.Op("underlay.set", ("underlay", id), ("set", Ops.Of(("at", At(at))))));
        keys.Add((new KeyGesture(Key.D, KeyModifiers.Control), () => _ = Duplicate(canvas.Selected)));
        tree.HiddenChanged += (k, hide) => { session?.SetHidden(k, hide); canvas.InvalidateVisual(); };
        tree.List.DraggedOut += (k, e) => canvas.Ghost = Placing(k, e) is { } at ? Outline(k)!.Vertices.Select(v => v.At.Place(at)).ToList() : null;
        tree.List.DroppedOut += (k, e) =>
        {
            canvas.Ghost = null;
            if (Placing(k, e) is not { } at) return;
            Select(k);
            _ = session!.Apply(UiText.T("add.placeLabel", new { name = tree.List.LabelOf(k) }), Ops.Op("building.place", ("building", k), ("at", At(at))));
        };
        canvas.DoorLinked += (from, to) => LinkMenu(from, to).Open(canvas);
        canvas.DoorMenuRequested += door => DoorMenu(door).Open(canvas);
        inspector.Edited += (edit, label, op) => saving = SaveField(saving, edit, label, op);
        inspector.MergeRequested += tree.Merge;
        inspector.Trying += op => session?.Try(op);
        inspector.OpenRequested += k => { if (session?.Project.Buildings.ContainsKey(k) == true || session?.Project.RoomBuilding(k) != null) EditBuilding(k); else EditMesh(k); };
        tree.EditRequested += k => EditBuilding(k);
        tree.MeshRequested += k => EditMesh(k);
        canvas.DoubleTapped += (_, _) => { if (canvas.Selected is { } k && session?.Project.Buildings.ContainsKey(k) == true) EditBuilding(k); };
        canvas.BuildingMoved += (id, at) => _ = session?.Apply(UiText.T("map.moveLabel", new { name = Named.BuildingLabel(session.Project, id) }),
            new JsonObject { ["op"] = "building.move", ["building"] = id, ["to"] = At(at) });
        canvas.SpawnMoved += (key, at) =>
        {
            bool meeting = key == Spawns.MeetingKey;
            _ = session?.Apply(UiText.T("spawn.editLabel", new { name = UiText.T(meeting ? "spawn.meeting" : "spawn.initial") }),
                SetSpawn(meeting ? "meeting" : "center", at));
        };
        canvas.Message += text => status.Message.Text = text;
        canvas.ObjectChanged += (label, op) => _ = ChangeObject(label, op);
        inspector.DeleteRequested += tree.DeleteObject;
        keys.Add((new KeyGesture(Key.Delete), () => tree.DeleteObject(canvas.Selected)));
        errors.Activated += d =>
        {
            if (session != null && d.File == session.Project.AumapFile && Regex.Match(d.Pointer ?? "", @"^/objects/(\d+)") is { Success: true } m)
            {
                Select(session.Project.Map.Objects?.ElementAtOrDefault(int.Parse(m.Groups[1].Value))?.Id);
                return;
            }
            if (session != null && d.File == session.Project.AumapFile && Regex.Match(d.Pointer ?? "", @"^/transports/(\d+)") is { Success: true } x)
            {
                Select(session.Project.Map.Transports?.ElementAtOrDefault(int.Parse(x.Groups[1].Value))?.Id);
                return;
            }
            if (session != null && d.File == session.Project.AumapFile && Regex.Match(d.Pointer ?? "", @"^/scenery/(\d+)") is { Success: true } sky)
            {
                Select(session.Project.Map.Scenery?.ElementAtOrDefault(int.Parse(sky.Groups[1].Value))?.Id);
                return;
            }
            if (session?.Project.Buildings.Values.FirstOrDefault(b => Names.Same(b.Placement.File, d.File)) is not { } lb) return;
            Select(lb.Placement.Id);
        };
        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // ほかのウィンドウで開いた物も、最近開いた物に出す
        Activated += (_, _) => { if (!menu.IsOpen) FillRecent(); };
        AppWindows.Track(this);
        Closed += (_, _) => { canvas.Play = null; session?.Dispose(); };
    }

    static JsonObject SetSpawn(string field, WorldPoint at) => Ops.Op("map.set", ("set", Ops.Of(("spawn", Ops.Of((field, At(at)))))));
    static JsonArray At(WorldPoint p) => new(Math.Round(p.X, 4), Math.Round(p.Y, 4));

    // ---------------------------------------------------------------- システム

    /// <summary>システムか、その構成要素を選ぶ: ビューに位置を出し、見えていなければ見えるようにする。移動装置は、ヒエラルキーで選んだときと同じ</summary>
    void PickSystem(MapSystem s, SystemPart? part)
    {
        ShowSystem(s, part);
        var points = (part != null ? [part] : s.Parts).Select(x => x.At).OfType<WorldPoint>().ToList();
        if (points.Count > 0) canvas.Reveal(new ViewRect(points.Min(p => p.X) - 2, points.Min(p => p.Y) - 2, points.Max(p => p.X) + 2, points.Max(p => p.Y) + 2));
    }

    void ShowSystem(MapSystem s, SystemPart? part)
    {
        bool transport = s.Kind == MapSystems.Transport;
        canvas.Selected = transport ? s.Id : null;
        tree.Select(canvas.Selected);
        canvas.Marks = (s.Parts.Select(x => x.At).OfType<WorldPoint>().ToList(), part?.At);
        if (transport) inspector.Show(session!.Project, s.Id);
        else inspector.ShowSystem(session!.Project, s, part, OpenPart, SystemTree.HasSettings(s.Kind) ? () => OpenSettings(s) : null);
    }

    void OpenPart(SystemPart part) { if (part.Building != null) EditBuilding(part.Building)?.Reveal(part); }

    void OpenSettings(MapSystem? s)
    {
        if (OpenDevices() is not { } window || s == null) return;
        DeviceSelection? chosen = s.Kind switch
        {
            MapSystems.Sabotage => new DeviceSelection.Sabotage(s.Id),
            MapSystems.Task => new DeviceSelection.Task(s.Id.Split('/')[0], int.Parse(s.Id.Split('/')[1])),
            _ => new DeviceSelection.Vent(new ObjectRef { Building = s.Parts[0].Building, Object = s.Parts[0].Id! }),
        };
        if (chosen.Exists(window.Edit)) window.Select(chosen);
    }

    /// <summary>ヒエラルキー・ビュー・インスペクタで、同じ物を選ぶ</summary>
    void Select(string? key)
    {
        systems.Clear();
        canvas.Marks = ([], null);
        canvas.Selected = key;
        tree.Select(key);
        inspector.Show(session?.Project, key);
    }

    // ---------------------------------------------------------------- インスペクタ

    Task saving = Task.CompletedTask;

    /// <summary>欄の編集を、前の編集を書き終えてから適用する。書けなければ、欄を今の値に戻す</summary>
    async Task SaveField(Task previous, FieldEdit edit, string label, Func<MapProject, JsonObject> op)
    {
        await previous;
        if (session is not { } s) return;
        try { if (await edit.Save(this, s, label, op) == ApplyOutcome.Done || session != s) return; }
        catch (Exception e) when (Faults.IsProcess(e)) { status.Message.Text = e.Message; }
        s.Try(null);
        inspector.Show(s.Project, canvas.Selected);
    }

    // ---------------------------------------------------------------- 追加・配置

    internal async Task AddBuilding(Action<FormDialog, RoomSizeView>? opened = null)
    {
        if (session is not { } s) return;
        var dialog = AddDialog.Building(s, out var size);
        opened?.Invoke(dialog.Form, size);
        if (!await dialog.Form.Ask(this) || session != s) return;
        var op = dialog.Op();
        double width = size.RoomWidth!.Value, depth = size.RoomDepth!.Value;
        var at = BuildingSpot.Find(s.Project, width, depth, canvas.Visible);
        op["position"] = At(at);
        // 最初の建物なら、初期スポーン地点をその中央に移す
        bool first = !s.Project.Buildings.Values.Any(b => b.Building.Outline.IsRoom);
        JsonObject[] ops = first ? [op, SetSpawn("center", new WorldPoint(at.X + width / 2, at.Y + depth / 2))] : [op];
        if (await s.Add(op["name"] is { } name ? UiText.T("op.label.addBuilding", new { name }) : UiText.T("hierarchy.add.building"), ops) is not { } id) return;
        canvas.Reveal(BuildingSpot.WithWalls(at, width, depth));
        Select(id);
        EditBuilding(id);   // 追加した建物を、そのまま建物エディタで開く
    }

    internal async Task AddBackground(Action<FormDialog>? opened = null)
    {
        if (session is not { } s) return;
        var dialog = AddDialog.Background(s.Project, canvas.View.Center);
        opened?.Invoke(dialog.Form);
        if (!await dialog.Form.Ask(this) || session != s) return;
        var op = dialog.Op();
        if (await s.Add(UiText.T("add.backgroundLabel", new { name = (string)op["set"]!["id"]! }), op) is { } id) Select(id);
    }

    /// <summary>屋外に、アセットを選んでオブジェクトを追加する（ビューの中央）</summary>
    internal async Task AddObject(string? asset = null)
    {
        if (session is not { } s) return;
        if (asset == null) (_, asset) = await AssetPickerWindow.Pick(this, s.Project, AssetPurpose.ObjectType, null, false);
        if (asset != null && session == s) await Place(s, "object.add.label", ("op", "object.add"), ("object", asset));
    }

    /// <summary>屋外に、3D モデルのファイルを選んで置く（ビューの中央）</summary>
    internal async Task AddModel(string? file = null)
    {
        if (session is not { } s) return;
        file ??= await ModelFiles.Pick(StorageProvider);
        if (file != null && session == s) await Place(s, "model.place.label", ("op", "model.place"), ("file", file));
    }

    /// <summary>屋外に、ベントを追加する（ビューの中央）</summary>
    internal async Task AddVent() { if (session is { } s) await Place(s, "vent.add.label", ("op", "vent.add")); }

    string TransportName(string id) => session?.Project.Map.Transports?.FirstOrDefault(t => Names.Same(t.Id, id)) is { } t ? Named.TransportLabel(t) : id;

    /// <summary>はしご・ジップライン・移動足場を追加する（ビューの中央）</summary>
    internal async Task AddTransport(string kind)
    {
        if (session is not { } s) return;
        var c = PointSnap.OnGrid(canvas.View.Center.X, canvas.View.Center.Y, false);
        var (from, to) = TransportHandles.Default(kind, new WorldPoint(c.X, c.Y));
        JsonObject End(WorldPoint p) => TransportHandles.End(s.Project, p, canvas.BuildingAt);
        if (await s.Add(UiText.T("transport.add." + kind), Ops.Op("transport.add", ("kind", kind), ("from", End(from)), ("to", End(to)))) is not { } id) return;
        Select(id);
        canvas.Focus();
    }

    /// <summary>雲・星・雪を追加する</summary>
    internal async Task AddScenery(string kind)
    {
        if (session is { } s && await s.Add(UiText.T("scenery.add"), Ops.Op("scenery.add", ("kind", kind))) is { } id) Select(id);
    }

    /// <summary>参考画像を追加する</summary>
    internal async Task AddUnderlay(string? file = null)
    {
        if (session is not { } s) return;
        file ??= (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }] })).FirstOrDefault()?.TryGetLocalPath();
        if (file == null || session != s) return;
        var c = canvas.View.Center;
        if (await s.Add(UiText.T("underlay.add"), Ops.Op("underlay.add", ("file", file), ("set", Ops.Of(("at", At(new WorldPoint(Math.Round(c.X - UnderlaySpec.DefaultWidth / 2), Math.Round(c.Y - 5)))))))) is { } id) Select(id);
    }

    /// <summary>建物か、屋外のオブジェクトか、移動装置を複製して選ぶ。建物は、もとの建物に近い空いた所に置く</summary>
    internal async Task Duplicate(string? key)
    {
        if (session is not { } s || key == null) return;
        JsonObject op;
        if (s.Project.Map.Objects?.FirstOrDefault(o => Names.Same(o.Id, key)) is { } o)
            op = Ops.Op("object.duplicate", ("object", o.Id), ("at", Ops.Value(new RoomPoint(o.At.X + 1, o.At.Y))));
        else if (s.Project.Map.Transports?.Any(t => Names.Same(t.Id, key)) == true) op = Ops.Op("transport.duplicate", ("transport", key), ("by", new JsonArray(1, 0)));
        else if (s.Project.RoomBuilding(key) is { } lb && lb.Building.Outline.AsVertices() is { } outline)
        {
            op = Ops.Op("building.duplicate", ("building", key));
            if (s.Project.Buildings.ContainsKey(key))
            {
                double x0 = outline.Vertices.Min(v => v.At.X), y0 = outline.Vertices.Min(v => v.At.Y), w = outline.Vertices.Max(v => v.At.X) - x0, h = outline.Vertices.Max(v => v.At.Y) - y0;
                var (x, y) = (lb.Origin.X + x0, lb.Origin.Y + y0);
                var spot = BuildingSpot.Find(s.Project, w, h, new ViewRect(x, y, x + w, y + h));
                op["at"] = At(new WorldPoint(spot.X - x0, spot.Y - y0));
            }
        }
        else return;
        if (await s.Add(UiText.T("duplicate.menu"), op) is not { } id) return;
        Select(id);
        FitIfHidden(id);
    }

    void FitIfHidden(string id)
    {
        if (session!.Project.Buildings.GetValueOrDefault(id) is not { } lb || lb.Building.Outline.AsVertices() is not { } o) return;
        var ps = o.Vertices.Select(v => v.At.Place(lb.Origin)).ToList();
        canvas.Reveal(new ViewRect(ps.Min(p => p.X) - 1, ps.Min(p => p.Y) - 1, ps.Max(p => p.X) + 1, ps.Max(p => p.Y) + 1));
    }

    async Task Place(MapSession s, string labelKey, params (string, JsonNode?)[] op)
    {
        var c = canvas.View.Center;
        if (await s.Add(UiText.T(labelKey), Ops.Of([.. op, ("at", Ops.Value(PointSnap.OnGrid(c.X, c.Y, false)))])) is not { } id) return;
        Select(id);
        canvas.Focus();
    }

    /// <summary>ビューで、屋外のオブジェクトを変えた。建物に移したら、その建物を選ぶ</summary>
    async Task ChangeObject(string labelKey, JsonObject op)
    {
        if (session is not { } s) return;
        var to = (string?)op["to"];
        var name = ObjectHost.Outdoor(s.Project).Find((string)op["object"]!) is { } o ? Named.ObjectLabel(s.Project, o) : "";
        if (!await s.Apply(UiText.T(labelKey), op) || to == null) return;
        Select(to);
        status.Message.Text = UiText.T("object.transferred", new { name, to = Named.BuildingLabel(s.Project, to) });
    }

    VertexOutline? Outline(string unplaced) => session?.Project.Unplaced.FirstOrDefault(u => Names.Same(u.Building.Id, unplaced))?.Building.Outline.AsVertices();
    WorldPoint? Placing(string unplaced, PointerEventArgs e) => Outline(unplaced) is { } o ? canvas.PlaceAt(o, e.GetPosition(canvas)) : null;

    // ---------------------------------------------------------------- ドア

    static MenuItem Entry(string key, bool enabled, Action run)
    {
        var item = new MenuItem { Header = UiText.T(key), IsEnabled = enabled };
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>ドアからドアへドラッグした: 始めた方の建物を依存させるか、通路を作る</summary>
    internal ContextMenu LinkMenu(DoorRef from, DoorRef to)
    {
        var p = session!.Project;
        var link = new AttachCandidate(from.Door, to.Building, to.Door);
        return new ContextMenu
        {
            Items =
            {
                Entry("map.link.attach", DoorLinks.Candidates(p, from.Building).Any(c => Names.Same(c.Door, link.Door) && Names.Same(c.Parent, link.Parent) && Names.Same(c.ParentDoor, link.ParentDoor)), () => tree.Attach(from.Building, link)),
                Entry("map.link.corridor", true, () => _ = AddCorridor(new LinkEnd { Building = from.Building, Door = from.Door }, new LinkEnd { Building = to.Building, Door = to.Door })),
            },
        };
    }

    /// <summary>2 つの建物をつなぐ通路を作って、選ぶ</summary>
    async Task AddCorridor(LinkEnd from, LinkEnd to)
    {
        if (session is not { } s) return;
        var name = $"{Named.BuildingLabel(s.Project, from.Building)}_{Named.BuildingLabel(s.Project, to.Building)}";
        if (await s.Add(UiText.T("add.corridorLabel", new { name }), Ops.Op("corridor.add", ("name", name), ("ends", Ops.Value(new[] { from, to })))) is { } id) Select(id);
    }

    internal ContextMenu DoorMenu(DoorRef door)
    {
        var link = session!.Project.Layout.ConnectionOf(door.Building, door.Door);
        return new ContextMenu { Items = { Entry("map.door.detach", link != null, () => tree.Detach(link!.Child)) } };
    }

    // ---------------------------------------------------------------- メニュー

    readonly List<(KeyGesture Gesture, Action Run)> keys = new();

    /// <summary>画面のキー操作。入力欄に入力している間は、入力欄に任せる</summary>
    void OnKey(object? sender, KeyEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true) != null) return;
        if (keys.FirstOrDefault(k => k.Gesture.Matches(e)).Run is not { } run) return;
        run();
        e.Handled = true;
    }

    MenuItem Item(string key, Action run, KeyGesture? gesture = null)
    {
        if (gesture != null) keys.Add((gesture, run));
        var item = new MenuItem { Header = UiText.T(key), InputGesture = gesture };
        item.Click += (_, _) => run();
        return item;
    }

    MenuItem Overlay(string key, string name)
    {
        var item = new MenuItem { Header = UiText.T(key), ToggleType = MenuItemToggleType.CheckBox };
        item.Click += (_, _) => { if (!overlays.Remove(name)) overlays.Add(name); item.IsChecked = overlays.Contains(name); Look(); };
        return item;
    }

    Menu MakeMenu() => new()
    {
        Items =
        {
            new MenuItem { Header = UiText.T("MainWindow.MainWindow.16"), Items =
            {
                Item("MainWindow.MainWindow.14", () => AppWindows.Start()), new Separator(),
                Item("MainWindow.MainWindow.1", OpenDialog, new KeyGesture(Key.O, KeyModifiers.Control)), recent,
                Item("MainWindow.MainWindow.2", () => session?.Reload(), new KeyGesture(Key.F5)), new Separator(), Item("MainWindow.MainWindow.3", Close),
            } },
            new MenuItem { Header = UiText.T("MainWindow.MainWindow.17"), Items =
            {
                Item("MainWindow.MainWindow.6", () => _ = session?.Undo(), new KeyGesture(Key.Z, KeyModifiers.Control)),
                Item("MainWindow.MainWindow.8", () => _ = session?.Redo(), new KeyGesture(Key.Y, KeyModifiers.Control)),
                new Separator(), Item("MainWindow.MainWindow.5", () => EditBuilding(canvas.Selected), new KeyGesture(Key.E, KeyModifiers.Control)),
                Item("HierarchyPanel.BuildingMenu.1", () => tree.MoveCurrent(-1), new KeyGesture(Key.Up, KeyModifiers.Control)), Item("HierarchyPanel.BuildingMenu.2", () => tree.MoveCurrent(1), new KeyGesture(Key.Down, KeyModifiers.Control)),
            } },
            new MenuItem { Header = UiText.T("MainWindow.MainWindow.20"), Items =
            {
                Item("MainWindow.MainWindow.10", () => OpenRooms()), Item("MainWindow.MainWindow.11", () => OpenMinimap()), new Separator(), Item("MainWindow.MainWindow.12", () => OpenTranslations()),
            } },
            new MenuItem { Header = UiText.T("menu.game"), Items = { Item("devices.menu", () => OpenDevices()) } },
            new MenuItem { Header = UiText.T("MainWindow.MainWindow.21"), Items = { Item("MainWindow.MainWindow.13", () => OpenAssets()), Item("pack.menu", () => OpenPacks()), new Separator(), Item("gameImport.menu", OpenGameImport) } },
            new MenuItem { Header = UiText.T("MainWindow.MainWindow.22"), Items =
            {
                Overlay("RoomAssignWindow.RoomAssignWindow.1", "rooms"), Overlay("MainWindow.MainWindow.25", "doors"), Overlay("MainWindow.MainWindow.26", "colliders"),
                new Separator(), Item("MainWindow.MainWindow.15", FitAll, new KeyGesture(Key.F)),
            } },
        },
    };

    void FillRecent()
    {
        void Add(string path)
        {
            var item = new MenuItem { Header = path };
            // 押した項目は、開くと一覧から消える。先にメニューを閉じないと、開いたままになる
            item.Click += (_, _) => { menu.Close(); Dispatcher.UIThread.Post(() => Open(path)); };
            recent.Items.Add(item);
        }
        recent.Items.Clear();
        foreach (var p in Settings.Shared.RecentMaps) Add(p);
        if (recent.Items.Count > 0 && Settings.Shared.RecentAssets.Count > 0) recent.Items.Add(new Separator());
        foreach (var p in Settings.Shared.RecentAssets) Add(p);
    }

    // ---------------------------------------------------------------- 開く

    async void OpenDialog()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [new FilePickerFileType("AUMap") { Patterns = ["*" + MapProject.Extension, "*" + AssetProject.Extension] }] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) Open(path);
    }

    /// <summary>建物エディタを開く（もう開いていれば、そのウィンドウを前に出す）</summary>
    internal BuildingWindow? EditBuilding(string? id)
    {
        if (session == null) return null;
        if (id == null) { status.Message.Text = UiText.T("MainWindow.OpenEditor.1"); return null; }
        if (session.Project.RoomBuilding(id) == null)
        {
            status.Message.Text = session.Project.Buildings.ContainsKey(id) ? UiText.T("MainWindow.OpenEditor.3") : UiText.T("MainWindow.OpenEditor.1");
            return null;
        }
        if (OwnedWindows.OfType<BuildingWindow>().FirstOrDefault(w => Names.Same(w.BuildingId, id)) is { } open) { open.Activate(); return open; }
        var window = new BuildingWindow(session, id);
        window.Gone += name => status.Message.Text = UiText.T("MainWindow.OpenEditor.2", new { id = name });
        window.Show(this);
        return window;
    }

    /// <summary>背景のメッシュエディタを開く（もう開いていれば、そのウィンドウを前に出す）</summary>
    internal MeshWindow? EditMesh(string background)
    {
        if (session?.Project.Map.Backgrounds?.Any(b => Names.Same(b.Id, background)) != true) return null;
        if (OwnedWindows.OfType<MeshWindow>().FirstOrDefault(w => Names.Same(w.BackgroundId, background)) is { } open) { open.Activate(); return open; }
        var window = new MeshWindow(session, background);
        window.Gone += name => status.Message.Text = UiText.T("meshEditor.gone", new { name });
        window.Show(this);
        return window;
    }

    internal RoomAssignWindow? OpenRooms() => OpenWindow(s => new RoomAssignWindow(s));
    internal MinimapWindow? OpenMinimap() => OpenWindow(s => new MinimapWindow(s));
    internal DevicesWindow? OpenDevices() => OpenWindow(s => new DevicesWindow(s));
    internal TranslationWindow? OpenTranslations() => OpenWindow(s => new TranslationWindow(s));
    /// <summary>マップのローカルアセットを開く</summary>
    internal AssetWindow? OpenAssets()
    {
        var window = OpenWindow(s => new AssetWindow(s), out bool opened);
        if (opened) window!.OpenRequested += Open;
        return window;
    }

    /// <summary>アセットプロジェクトを、マップとは別のウィンドウで開く（もう開いていれば、前に出す）</summary>
    internal AssetWindow? OpenAssetProject(string path)
    {
        var window = AppWindows.OpenAssetProject(path, out var error);
        if (error != null) status.Message.Text = error;
        FillRecent();
        return window;
    }

    /// <summary>マップが使用するアセットパックを追加・削除するウィンドウを開く（もう開いていれば、前に出す）</summary>
    internal PackWindow? OpenPacks()
    {
        if (session == null) return null;
        if (OwnedWindows.OfType<PackWindow>().FirstOrDefault() is { } open) { open.Activate(); return open; }
        var window = new PackWindow(session);
        window.Show(this);
        return window;
    }

    /// <summary>ゲームからメディアを取り込むウィンドウを開く（もう開いていれば、前に出す）</summary>
    void OpenGameImport()
    {
        if (OwnedWindows.OfType<GameImportWindow>().FirstOrDefault() is { } open) open.Activate();
        else new GameImportWindow().Show(this);
    }

    /// <summary>マップに 1 つのウィンドウを開く（もう開いていれば、前に出す）</summary>
    T? OpenWindow<T>(Func<MapSession, T> make) where T : EditWindow => OpenWindow(make, out _);
    T? OpenWindow<T>(Func<MapSession, T> make, out bool opened) where T : EditWindow
    {
        opened = false;
        if (session == null) return null;
        if (OwnedWindows.OfType<T>().FirstOrDefault() is { } open) { open.Activate(); return open; }
        var window = make(session);
        window.Show(this);
        opened = true;
        return window;
    }

    async void Open(string path)
    {
        if (MapProject.IsAssetFile(path)) { OpenAssetProject(path); return; }
        foreach (var w in OwnedWindows.OfType<EditWindow>().ToList())
            if (!await w.CloseAsking()) return;
        if (AppWindows.Session(path, out var error) is not { } next) { status.Message.Text = error; return; }
        FillRecent();
        Show(next);
    }

    void Show(MapSession next)
    {
        foreach (var w in OwnedWindows.OfType<PackWindow>().ToList()) w.Close();
        canvas.Play = null;
        session?.Dispose();
        session = next;
        Title = $"{Path.GetFileName(next.AumapPath)} - AUMapEditor";
        bool fitted = false;
        next.Said += text => status.Message.Text = text;
        next.Reloaded += ShowProject;
        next.Drawn += () =>
        {
            canvas.Show(next.Picture, next.Detail);
            canvas.Play = next.Play;
            ShowSystems();
            ShowErrors();
            if (fitted || next.Picture == null) return;
            fitted = true;
            canvas.Fit(next.Home);
        };
        ShowProject();
        status.Message.Text = UiText.T("MainWindow.StatusText.2", new { id = next.Project.Map.Id, buildingsCount = next.Project.Buildings.Count, root = next.Project.Root });
        next.Start();
    }

    void ShowProject()
    {
        var p = session!.Project;
        canvas.Show(p, session.Hidden);
        tree.Show(p, session.Hidden);
        assets.Show(p.Packs, p);
        ShowSystems();
        if (systems.Current != null) { ShowErrors(); return; }
        // 選んでいた物が無くなっていれば、選択をやめる
        var key = canvas.Selected;
        Select(key != null && (Spawns.IsKey(key) || p.Buildings.ContainsKey(key) || p.RoomBuilding(key) != null || p.Map.Backgrounds?.Any(b => b.Id == key) == true || p.Map.Underlays?.Any(u => Names.Same(u.Id, key)) == true || p.Map.Scenery?.Any(x => Names.Same(x.Id, key)) == true || p.Map.Transports?.Any(t => Names.Same(t.Id, key)) == true || p.Map.Objects?.Any(o => Names.Same(o.Id, key)) == true) ? key : null);
        ShowErrors();
    }

    /// <summary>システムの一覧を作り直す。選んでいた物があれば、選んだままにする</summary>
    void ShowSystems()
    {
        systems.Show(session!.Project, session.Doors);
        if (systems.Current is { } now) ShowSystem(now.System, now.Part);
    }

    void ShowErrors()
    {
        errors.Names = Named.Labels(session!.Project);
        errors.Show(session.Diagnostics);
        inspector.SetOverlaps(session.Diagnostics.Items.Where(d => d.Code == DiagnosticCode.CorridorOverlap).Select(d => ((string)d.Args["corridor"]!, (string)d.Args["other"]!)).ToList());
    }

    void Look()
    {
        viewSettled.Stop();
        if (session?.Picture == null || canvas.Bounds.Width < 1) return;
        session.Look(canvas.Visible, Math.Min(MaxPpu, canvas.View.Scale * RenderScaling), overlays.ToList());
    }

    void FitAll()
    {
        if (session == null) return;
        var outline = session.Project.Buildings.Values.Where(b => b.Building.Outline.IsRoom).SelectMany(b => b.Building.Outline.NeedVertices().Vertices.Select(v => v.At.Place(b.Origin)))
            .Concat((session.Project.Map.Objects ?? new()).Select(o => new WorldPoint(o.At.X, o.At.Y)))
            .Concat(PlacedTransport.All(session.Project).SelectMany(t => new[] { t.From, t.To })).ToList();
        if (outline.Count > 0) canvas.Fit(outline.Min(p => p.X) - 1, outline.Min(p => p.Y) - 1, outline.Max(p => p.X) + 1, outline.Max(p => p.Y) + 1);
    }
}
