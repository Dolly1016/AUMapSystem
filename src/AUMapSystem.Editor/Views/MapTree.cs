using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia.Controls;
using Avalonia.Input;

namespace AUMapSystem.Editor;

/// <summary>
/// 建物のヒエラルキー: 部屋の建物（上ほど手前。接続した建物には接続先を添える）・通路・背景・屋外のオブジェクト・スポーン地点・未配置の建物。
/// 見出しの ＋ で追加し、目のボタンでビューから隠す。未配置の建物は、ビューへドラッグして置く（List の DraggedOut・DroppedOut）。
/// 変えたいときは、操作を Requested で知らせる（見出し、aumap-cli の操作）
/// </summary>
public sealed class MapTree : DockPanel
{
    readonly SortableTree tree = new();
    internal SortableTree List => tree;
    MapProject? project;

    public event Action<string?>? Picked;
    public event Action<string, JsonObject>? Requested;
    /// <summary>建物の編集を頼まれた（メニューか、行のダブルクリック）</summary>
    public event Action<string>? EditRequested;
    /// <summary>背景のメッシュの編集を頼まれた（メニューか、行のダブルクリック）</summary>
    public event Action<string>? MeshRequested;
    /// <summary>見出しの ＋（建物・背景・屋外のオブジェクトの追加）</summary>
    public event Action? AddBuildingRequested, AddBackgroundRequested, AddObjectRequested, AddModelRequested, AddVentRequested, AddUnderlayRequested;
    /// <summary>建物の複製</summary>
    public event Action<string>? DuplicateRequested;
    /// <summary>移動装置の ＋ で、種類を選んだ</summary>
    public event Action<string>? AddTransportRequested;
    /// <summary>2 つの建物をつなぐ通路を作る</summary>
    public event Action<string, string>? CorridorRequested;
    /// <summary>目のボタン（物、隠すか）</summary>
    public event Action<string, bool>? HiddenChanged;

    public MapTree()
    {
        Children.Add(tree);
        tree.Selected += k => Picked?.Invoke(k);
        tree.Activated += k => { if (project?.Buildings.ContainsKey(k) == true || project?.RoomBuilding(k) != null) EditRequested?.Invoke(k); else if (IsBackground(k)) MeshRequested?.Invoke(k); };
        tree.VisibilityChanged += (k, visible) => HiddenChanged?.Invoke(k, !visible);
        tree.CanDrop = (key, target) => project != null && project.Layout.Parent.GetValueOrDefault(key) == project.Layout.Parent.GetValueOrDefault(target);
        tree.Moved += (key, target, after) =>
        {
            var o = IsBackground(key) ? new JsonObject { ["op"] = "background.order", ["background"] = key } : IsScenery(key) ? new JsonObject { ["op"] = "scenery.order", ["scenery"] = key } : new JsonObject { ["op"] = "building.order", ["building"] = key };
            o[after ? "after" : "before"] = target;
            Requested?.Invoke(UiText.T("hierarchy.reorderLabel", new { name = LabelOf(key) }), o);
        };
    }

    bool IsBackground(string key) => project?.Map.Backgrounds?.Any(b => b.Id == key) == true;
    bool IsScenery(string key) => SceneryOf(key) != null;
    ScenerySpec? SceneryOf(string key) => project?.Map.Scenery?.FirstOrDefault(s => s.Id == key);
    string LabelOf(string key) => project!.Buildings.ContainsKey(key) ? Named.BuildingLabel(project, key) : SceneryOf(key) is { } s ? Named.SceneryLabel(s) : key;

    public void Select(string? key) => tree.Select(key);

    public void Show(MapProject? p, IReadOnlySet<string>? hidden = null)
    {
        project = p;
        bool Visible(string key) => hidden?.Contains(key) != true;
        var keep = tree.Current;
        if (p == null) { tree.Show([], null); return; }
        var rooms = p.Layout.DrawOrder;
        var corridors = p.Buildings.Values.Where(b => !b.Building.Outline.IsRoom);
        tree.Show(
        [
            Group("rooms", "HierarchyPanel.HierarchyPanel.3", rooms.Select(id => Room(id, Visible(id))), () => AddBuildingRequested?.Invoke(), "hierarchy.add.building"),
            Group("corridors", "HierarchyPanel.SetProject.2", corridors.Select(c => new SortNode
            {
                Key = c.Placement.Id, Label = c.Building.DisplayName, Icon = Icons.Corridor, Visible = Visible(c.Placement.Id),
                Menu = CorridorMenu(c),
            })),
            Group("backgrounds", "HierarchyPanel.SetProject.3", (p.Map.Backgrounds ?? []).Select(b => new SortNode
            {
                Key = b.Id, Label = b.Id, Icon = Icons.Layers, Movable = true, Visible = Visible(b.Id), Menu = MeshMenu(b.Id),
            }), () => AddBackgroundRequested?.Invoke(), "hierarchy.add.background"),
            new SortNode
            {
                Key = "scenery:", Label = UiText.T("scenery.title"), AddTip = UiText.T("scenery.add"), Add = plus => SceneryMenu().Open(plus),
                Children = (p.Map.Scenery ?? []).Select(s => new SortNode
                {
                    Key = s.Id, Label = Named.SceneryLabel(s), Movable = true, Visible = Visible(s.Id),
                    Icon = s.Kind switch { SceneryKinds.Stars => Icons.Star, SceneryKinds.Snow => Icons.Snow, _ => Icons.Cloud },
                    Menu = Menu((UiText.T("hierarchy.menu.delete"), (UiText.T("op.label.removeScenery", new { name = Named.SceneryLabel(s) }), Ops.Op("scenery.remove", ("scenery", s.Id))))),
                }).ToList(),
            },
            Group("underlays", "underlay.title", (p.Map.Underlays ?? []).Select(u => new SortNode
            {
                Key = u.Id, Label = u.Id, Icon = Icons.ModePaint, Visible = Visible(u.Id),
                Menu = Menu((UiText.T("hierarchy.menu.delete"), (UiText.T("op.label.removeUnderlay", new { name = u.Id }), Ops.Op("underlay.remove", ("underlay", u.Id))))),
            }), () => AddUnderlayRequested?.Invoke(), "underlay.add"),
            new SortNode
            {
                Key = "objects:", Label = UiText.T("hierarchy.objects"), AddTip = UiText.T("hierarchy.add.object"), Add = plus => AddMenu().Open(plus),
                Children = (p.Map.Objects ?? []).Select(o => new SortNode
                {
                    Key = o.Id, Label = Named.ObjectLabel(p, o), Icon = o.Device == Devices.Vent ? Icons.Vent : o.Console != null ? Icons.Hand : Icons.ModeObject, Visible = Visible(o.Id),
                    Menu = Menu((UiText.T("hierarchy.menu.delete"), RemoveObject(o))),
                }).ToList(),
            },
            new SortNode
            {
                Key = "transports:", Label = UiText.T("transport.title"), AddTip = UiText.T("transport.add"), Add = plus => TransportMenu().Open(plus),
                Children = (p.Map.Transports ?? []).Select(t => new SortNode
                {
                    Key = t.Id, Label = Named.TransportLabel(t), Icon = TransportIcon(t.Kind), Visible = Visible(t.Id), Menu = Menu((UiText.T("hierarchy.menu.delete"), RemoveTransport(t))),
                }).ToList(),
            },
            Group("spawns", "hierarchy.spawns", [
                new SortNode { Key = Spawns.InitialKey, Label = UiText.T("spawn.initial"), Icon = Icons.Spawn, Visible = Visible(Spawns.InitialKey) },
                new SortNode { Key = Spawns.MeetingKey, Label = UiText.T("spawn.meeting"), Icon = Icons.Spawn, Visible = Visible(Spawns.MeetingKey) },
            ]),
            Group("unplaced", "hierarchy.unplaced", p.Unplaced.Select(u => new SortNode
            {
                Key = u.Building.Id, Label = u.Building.DisplayName, Icon = Icons.Building, Draggable = true,
                Menu = WithCopy(u.Building.Id, u.Building.DisplayName, WithEdit(u.Building.Id, Menu((UiText.T("hierarchy.menu.delete"), Remove(u.Building.Id, u.Building.DisplayName))))),
            })),
        ], keep);
    }

    /// <summary>屋外のオブジェクトの ＋ のメニュー</summary>
    internal ContextMenu AddMenu()
    {
        var menu = new ContextMenu();
        foreach (var (textKey, run) in new[] { ("object.add", () => AddObjectRequested?.Invoke()), ("model.place", () => AddModelRequested?.Invoke()), ("vent.add", (Action)(() => AddVentRequested?.Invoke())) })
        {
            var item = new MenuItem { Header = UiText.T(textKey) };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        return menu;
    }

    internal static string TransportIcon(string kind) => kind switch { TransportKinds.Ladder => Icons.Ladder, TransportKinds.Zipline => Icons.Zipline, _ => Icons.Platform };

    /// <summary>景色の ＋ のメニュー</summary>
    internal ContextMenu SceneryMenu()
    {
        var menu = new ContextMenu();
        foreach (var kind in SceneryKinds.All)
        {
            var item = new MenuItem { Header = kind.Label };
            item.Click += (_, _) => AddSceneryRequested?.Invoke(kind.Id);
            menu.Items.Add(item);
        }
        return menu;
    }

    /// <summary>景色を追加する（種類）</summary>
    public event Action<string>? AddSceneryRequested;

    /// <summary>移動装置の ＋ のメニュー</summary>
    internal ContextMenu TransportMenu()
    {
        var menu = new ContextMenu();
        foreach (var kind in TransportKinds.All)
        {
            var item = new MenuItem { Header = UiText.T("transport.add." + kind.Id) };
            item.Click += (_, _) => AddTransportRequested?.Invoke(kind.Id);
            menu.Items.Add(item);
        }
        return menu;
    }

    static (string, JsonObject) RemoveTransport(TransportSpec t) => (UiText.T("op.label.removeTransport", new { name = Named.TransportLabel(t) }), Ops.Op("transport.remove", ("transport", t.Id)));

    static (string, JsonObject) RemoveObject(PlacedObject o) => (UiText.T("object.delete.label"), new JsonObject { ["op"] = "object.remove", ["object"] = o.Id });

    /// <summary>屋外のオブジェクトか移動装置を削除する</summary>
    public void DeleteObject(string? id)
    {
        if (project?.Map.Transports?.FirstOrDefault(t => id != null && Names.Same(t.Id, id)) is { } transport)
        {
            var (text, remove) = RemoveTransport(transport);
            Requested?.Invoke(text, remove);
            return;
        }
        if (project?.Map.Objects?.FirstOrDefault(o => id != null && Names.Same(o.Id, id)) is not { } o) return;
        var (label, op) = RemoveObject(o);
        Requested?.Invoke(label, op);
    }

    static SortNode Group(string key, string textKey, IEnumerable<SortNode> children, Action? add = null, string? addTip = null) => new()
    {
        Key = key + ":", Label = UiText.T(textKey), Children = children.ToList(), Add = add == null ? null : _ => add(), AddTip = addTip == null ? null : UiText.T(addTip),
    };

    SortNode Room(string id, bool visible)
    {
        var parent = project!.Layout.Parent.GetValueOrDefault(id);
        var name = LabelOf(id);
        var unplace = (UiText.T("hierarchy.menu.unplace"), (UiText.T("hierarchy.unplaceLabel", new { name }), Op("building.unplace", id)));
        var detach = (UiText.T("HierarchyPanel.BuildingMenu.7"), (UiText.T("HierarchyPanel.BuildingMenu.8", new { id = name }), Op("building.detach", id)));
        var menu = WithEdit(id, parent == null ? Menu(unplace) : Menu(detach, unplace));
        menu.Items.Insert(1, Step("HierarchyPanel.BuildingMenu.1", id, -1));
        menu.Items.Insert(2, Step("HierarchyPanel.BuildingMenu.2", id, 1));
        menu.Items.Insert(3, AttachMenu(id));
        menu.Items.Insert(4, LinkMenu(id));
        WithCopy(id, name, menu);
        return new SortNode
        {
            Key = id, Label = name, Icon = Icons.Building, Movable = true, Visible = visible, Sub = parent == null ? null : "→ " + LabelOf(parent),
            Menu = menu,
        };
    }

    /// <summary>編集の次に、複製と、反転・回転を入れる</summary>
    ContextMenu WithCopy(string id, string name, ContextMenu menu)
    {
        var duplicate = new MenuItem { Header = UiText.T("duplicate.menu"), InputGesture = new KeyGesture(Key.D, KeyModifiers.Control) };
        duplicate.Click += (_, _) => DuplicateRequested?.Invoke(id);
        menu.Items.Insert(1, duplicate);
        menu.Items.Insert(2, TurnMenu(id, name));
        return menu;
    }

    MenuItem TurnMenu(string id, string name)
    {
        MenuItem Item(string key, string op, (string, JsonNode?) argument)
        {
            var item = new MenuItem { Header = UiText.T(key) };
            item.Click += (_, _) => Requested?.Invoke(UiText.T("turn.label", new { name, action = UiText.T(key) }), Ops.Op(op, ("building", id), argument));
            return item;
        }
        return new MenuItem
        {
            Header = UiText.T("turn.menu"),
            Items =
            {
                Item("turn.horizontal", "building.flip", ("axis", RoomTurn.Horizontal)), Item("turn.vertical", "building.flip", ("axis", RoomTurn.Vertical)), new Separator(),
                Item("turn.right", "building.rotate", ("degrees", 90)), Item("turn.left", "building.rotate", ("degrees", 270)), Item("turn.half", "building.rotate", ("degrees", 180)),
            },
        };
    }

    /// <summary>手前（-1）か奥（1）へ 1 つ動かしたときの相手（同じ接続先を持つ物どうし。端なら null）</summary>
    string? Neighbor(string id, int step)
    {
        if (project?.Buildings.GetValueOrDefault(id)?.Building.Outline.IsRoom != true) return null;
        var siblings = project.Layout.DrawOrder.Where(x => project.Layout.Parent.GetValueOrDefault(x) == project.Layout.Parent.GetValueOrDefault(id)).ToList();
        return siblings.ElementAtOrDefault(siblings.IndexOf(id) + step);
    }

    /// <summary>選んだ建物を、手前（-1）か奥（1）へ 1 つ動かす</summary>
    public void MoveCurrent(int step) { if (tree.Current is { } id) Move(id, step); }

    void Move(string id, int step)
    {
        if (Neighbor(id, step) is not { } other) return;
        var op = Op("building.order", id);
        op[step < 0 ? "before" : "after"] = other;
        Requested?.Invoke(UiText.T("HierarchyPanel.MoveId.3", new { id = LabelOf(id), dir = UiText.T(step < 0 ? "HierarchyPanel.MoveId.1" : "HierarchyPanel.MoveId.2") }), op);
    }

    MenuItem Step(string textKey, string id, int step)
    {
        var item = new MenuItem { Header = UiText.T(textKey), IsEnabled = Neighbor(id, step) != null, InputGesture = new KeyGesture(step < 0 ? Key.Up : Key.Down, KeyModifiers.Control) };
        item.Click += (_, _) => Move(id, step);
        return item;
    }

    /// <summary>通路のメニュー: まとめる相手の一覧と、削除</summary>
    ContextMenu CorridorMenu(LoadedBuilding corridor)
    {
        var id = corridor.Placement.Id;
        var item = new MenuItem { Header = UiText.T("hierarchy.menu.mergeCorridor") };
        foreach (var other in project!.Buildings.Values.Where(b => !b.Building.Outline.IsRoom && b != corridor))
        {
            var to = new MenuItem { Header = MergeText(other.Building.DisplayName) };
            to.Click += (_, _) => Merge(id, other.Placement.Id);
            item.Items.Add(to);
        }
        item.IsEnabled = item.Items.Count > 0;
        var menu = Menu((UiText.T("hierarchy.menu.deleteCorridor"), Remove(id, corridor.Building.DisplayName)));
        menu.Items.Insert(0, item);
        return menu;
    }

    internal static string MergeText(string other) => UiText.T("corridor.mergeWith", new { other });

    /// <summary>通路 other を、通路 id にまとめる（id が残る）</summary>
    public void Merge(string id, string other) =>
        Requested?.Invoke(UiText.T("op.label.mergeCorridors", new { name = $"{LabelOf(id)}・{LabelOf(other)}" }), new JsonObject { ["op"] = "corridor.merge", ["corridors"] = new JsonArray(id, other) });

    /// <summary>つなげる相手のドアの一覧</summary>
    MenuItem AttachMenu(string id)
    {
        var item = new MenuItem { Header = UiText.T("HierarchyPanel.BuildingMenu.3") };
        foreach (var c in DoorLinks.Candidates(project!, id))
        {
            var parent = project!.Buildings[c.Parent].Building;
            var to = new MenuItem { Header = UiText.T("HierarchyPanel.BuildingMenu.5", new { door = Named.DoorLabel(project.Buildings[id].Building, c.Door), parent = LabelOf(c.Parent), parentDoor = Named.DoorLabel(parent, c.ParentDoor) }) };
            to.Click += (_, _) => Attach(id, c);
            item.Items.Add(to);
        }
        item.IsEnabled = item.Items.Count > 0;
        return item;
    }

    /// <summary>通路でつなぐ相手の一覧</summary>
    MenuItem LinkMenu(string id)
    {
        var item = new MenuItem { Header = UiText.T("map.link.corridor") };
        foreach (var other in project!.Layout.DrawOrder.Where(b => !Names.Same(b, id)))
        {
            var to = new MenuItem { Header = UiText.T("corridor.to", new { other = LabelOf(other) }) };
            to.Click += (_, _) => CorridorRequested?.Invoke(id, other);
            item.Items.Add(to);
        }
        item.IsEnabled = item.Items.Count > 0;
        return item;
    }

    /// <summary>建物 id を、ドアで相手につなぐ</summary>
    public void Attach(string id, AttachCandidate c)
    {
        var op = Op("building.attach", id);
        op["door"] = c.Door;
        op["to"] = new JsonObject { ["building"] = c.Parent, ["door"] = c.ParentDoor };
        Requested?.Invoke(UiText.T("HierarchyPanel.BuildingMenu.6", new { id = LabelOf(id), parent = LabelOf(c.Parent) }), op);
    }

    /// <summary>接続を外す</summary>
    public void Detach(string id) => Requested?.Invoke(UiText.T("HierarchyPanel.BuildingMenu.8", new { id = LabelOf(id) }), Op("building.detach", id));

    /// <summary>メニューの先頭に「建物を編集」を入れる</summary>
    ContextMenu WithEdit(string id, ContextMenu menu)
    {
        var item = new MenuItem { Header = UiText.T("HierarchyPanel.BuildingMenu.9") };
        item.Click += (_, _) => EditRequested?.Invoke(id);
        menu.Items.Insert(0, item);
        return menu;
    }

    ContextMenu MeshMenu(string id)
    {
        var item = new MenuItem { Header = UiText.T("meshAsset.edit") };
        item.Click += (_, _) => MeshRequested?.Invoke(id);
        var menu = Menu((UiText.T("hierarchy.menu.delete"), (UiText.T("op.label.removeBackground", new { name = id }), new JsonObject { ["op"] = "background.remove", ["background"] = id })));
        menu.Items.Insert(0, item);
        return menu;
    }

    static JsonObject Op(string op, string building) => new() { ["op"] = op, ["building"] = building };
    static (string, JsonObject) Remove(string id, string name) => (UiText.T("op.label.removeBuilding", new { name }), Op("building.remove", id));

    ContextMenu Menu(params (string Text, (string Label, JsonObject Op) Edit)[] items)
    {
        var menu = new ContextMenu();
        foreach (var (text, edit) in items)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => Requested?.Invoke(edit.Label, (JsonObject)edit.Op.DeepClone());
            menu.Items.Add(item);
        }
        return menu;
    }
}
