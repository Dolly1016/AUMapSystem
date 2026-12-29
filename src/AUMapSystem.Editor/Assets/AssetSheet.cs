using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>
/// アセットのウィンドウの中央: 選んだ物の内容と設定。
///   アセットパック   情報（ローカルアセットなら無い）
///   メディア         画像の一覧・画像 1 つと、それを使っているアセット
///   アセット         プレビューと、種類ごとの設定。ドア・柱・柵・床の縁と、スクリプトで描く物は、それを置いた部屋を出す
/// 画像の欄は、小さなプレビューと「画像を変更」「削除」。変更は、メディアの画像を並べたウィンドウで選ぶ
/// </summary>
public sealed partial class AssetSheet : ScrollViewer, IDisposable
{
    /// <summary>継承した型には、テンプレートがそのままでは当たらない（スクロールできなくなる）</summary>
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    readonly AssetWindow window;
    readonly AssetEdit edit;
    readonly AssetTree tree;
    readonly PropertySheet sheet = new(120) { Margin = new Thickness(14, 10) };
    /// <summary>置いた部屋のプレビュー（描き直しても、光源・ドアの開け閉め・影は覚えておく）</summary>
    readonly ScenePreview scene = new() { Height = 380, Margin = new Thickness(0, 4) };
    readonly LatestTask drawing;
    readonly string sceneFile = $"build/editor/asset-{Guid.NewGuid():N}.png";
    /// <summary>出しているプレビューの部屋の、アセットと編集の版</summary>
    (string Uid, int Version)? drawn;
    ToggleButton? doorClose;
    /// <summary>色を選んでいる間に、編集か選択が変わった</summary>
    bool stale;

    internal AssetWindow Window => window;
    internal PropertySheet Sheet => sheet;
    internal ScenePreview Scene => scene;
    internal bool Waiting => drawing.Busy;
    /// <summary>表示しているパターンの並び・最後に開いたバリエーションのメニュー（画面のテスト用）</summary>
    internal ReorderPanel? Textures { get; private set; }
    internal ContextMenu? DimensionMenu { get; private set; }

    /// <summary>プレビューを描けなかった（理由）</summary>
    public event Action<string>? Failed;

    public AssetSheet(AssetWindow window, AssetEdit edit, AssetTree tree)
    {
        (this.window, this.edit, this.tree) = (window, edit, tree);
        Background = AppTheme.Panel;
        Content = sheet;
        drawing = new LatestTask(DrawScene);
        drawing.Failed += m => Failed?.Invoke(m);
        scene.DoorToggled += () => { if (doorClose != null) doorClose.IsChecked = scene.ClosedDoors.Contains(0); };
        sheet.ColorClosed += () => { if (stale) Refresh(); };
    }

    public void Dispose()
    {
        drawing.Dispose();
        scene.Show(null);
    }

    public void Refresh()
    {
        stale = sheet.ColorOpen;
        if (stale) return;
        sheet.Clear();
        (doorClose, Textures) = (null, null);
        tree.Current.Show(this);
        sheet.Refocus();
    }

    void Count(string title, int count) => sheet.Title(title, UiText.T("asset.count", new { n = count }));

    // ---------------------------------------------------------------- アセットパック・メディア

    static string? Blank(string t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim();

    internal void ShowMedia() => Count(UiText.T("asset.tree.media"), AssetTree.Images(edit.Pack).Count());
    internal void ShowCategory(AssetCategory category) => Count(AssetGroup.Name(category), edit.Entries.Count(e => AssetGroup.Of(e).Category == category));

    internal void ShowPack()
    {
        var dir = edit.Project.Files.FullPath(ProjectFiles.AssetDir);
        if (edit.Info is not { } info) { sheet.Title(UiText.T("AssetEditorWindow.ShowSelected.1"), dir); return; }
        void Set(string key, string? value) { if (edit.Apply(UiText.T("AssetEditSession.SetInfo.1"), Ops.Op("assetPack.set", ("set", Ops.Of((key, value))))) == null) Refresh(); }
        sheet.Title(UiText.T("AssetEditorWindow.ShowInfo.1"), edit.Project.AumapFile);
        sheet.TextField("id", info.Id, UiText.T("AssetEditorWindow.ShowInfo.2"), t => Set("id", t.Trim()));
        sheet.TextField(UiText.T("AssetEditorWindow.ShowInfo.4"), info.Version, "1.0.0", t => Set("version", t.Trim()));
        sheet.TextField(UiText.T("AssetEditorWindow.ShowInfo.5"), info.Name, UiText.T("AssetEditorWindow.ShowInfo.6"), t => Set("name", Blank(t)));
        sheet.TextField(UiText.T("AssetEditorWindow.ShowInfo.7"), info.Author, null, t => Set("author", Blank(t)));
        sheet.Section(UiText.T("AssetEditorWindow.ShowInfo.10"));
        sheet.Row(UiText.T("AssetEditorWindow.ShowInfo.11"), UiText.T("AssetEditorWindow.ShowInfo.12", new { image = edit.Entries.Count }));
        sheet.Row(UiText.T("AssetEditorWindow.ShowInfo.13"), UiText.T("AssetEditorWindow.ShowInfo.14", new { filesCount = edit.Pack.Files.Count, isPrivate = edit.Pack.PrivateFiles.Count }));
        sheet.Row(UiText.T("AssetEditorWindow.ShowInfo.15"), dir, dim: true);
    }

    internal void ShowImages(string rel)
    {
        var files = AssetTree.Images(edit.Pack).Where(x => x.Rel.StartsWith(rel, StringComparison.OrdinalIgnoreCase)).Select(x => x.Path).ToList();
        Count(rel == "" ? UiText.T("asset.tree.images") : rel.TrimEnd('/'), files.Count);
        if (rel == "") sheet.Button(UiText.T("asset.addMedia", new { kind = UiText.T("asset.tree.images") }), () => _ = window.AddMedia());
        foreach (var f in files) FileRow(f);
    }

    static Control Thumbnail(Bitmap? image, double size) => new Border
    {
        Width = size, Height = size, Background = AppTheme.ListBackground,
        Child = image != null ? new Image { Source = image, Stretch = Stretch.Uniform } : new TextBlock { Text = "—", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    /// <summary>画像の 1 行: 小さなプレビュー、パスと大きさ、置き換える</summary>
    void FileRow(string path)
    {
        var size = edit.Pack.ImageSize(path) is { } s ? $"{s.Width} × {s.Height}" : "";
        var replace = new Button { Content = UiText.T("AssetEditorWindow.FileRow.3"), Padding = new Thickness(8, 2), HorizontalAlignment = HorizontalAlignment.Left };
        replace.Click += async (_, _) => { if ((await ImagePickerWindow.PickFiles(window, false)).FirstOrDefault() is { } source) window.Replace(path, source); };
        var thumb = Thumbnail(AssetImages.Get(edit.Pack, path), 56);
        thumb.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(thumb, Dock.Left);
        sheet.Children.Add(new DockPanel
        {
            Margin = new Thickness(0, 3),
            Children =
            {
                thumb,
                new StackPanel
                {
                    Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
                    Children = { new SelectableTextBlock { Text = path, TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = size, Foreground = AppTheme.Dim }, replace },
                },
            },
        });
    }

    internal void ShowFile(string path)
    {
        sheet.Title(Path.GetFileName(path), path);
        if (AssetImages.Get(edit.Pack, path) is { } image)
            sheet.Children.Add(new Border { Height = 220, Margin = new Thickness(0, 4), Background = AppTheme.ListBackground, Child = new Image { Source = image, Stretch = Stretch.Uniform } });
        FileRow(path);
        var users = edit.Entries.Where(e => PackValidator.FileRefs(e.Def, "").Any(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase))).ToList();
        sheet.Section(UiText.T("AssetEditorWindow.ShowFile.1", new { usersCount = users.Count }));
        if (users.Count == 0) sheet.Hint(UiText.T("AssetEditorWindow.ShowFile.3"));
        foreach (var u in users) sheet.Note($"{AssetGroup.Of(u).Label}「{u.Name}」");
    }

    internal void ShowGroup(AssetGroup g, string prefix)
    {
        Count(prefix == "" ? g.Label : prefix.TrimEnd('/'), edit.Entries.Count(e => AssetGroup.Of(e) == g && e.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
        if (prefix == "") sheet.Button(UiText.T("asset.add", new { kind = g.Label }), () => window.Add(g));
    }

    // ---------------------------------------------------------------- アセット

    internal void ShowAsset(string uid) { if (edit.Entry(uid) is { } e) ShowAsset(e); }

    void ShowAsset(AssetEntry e)
    {
        var pack = edit.Info == null ? UiText.T("AssetEditorWindow.ShowSelected.1") : UiText.T("AssetEditorWindow.ShowAsset.1", new { id = edit.Info.Id });
        sheet.EditableTitle(e.Name, e.Name, UiText.T("AssetEditorWindow.ShowAsset.2", new { kind = AssetGroup.Of(e).Label, isLocal = pack }), null, n => { if (n == null) Refresh(); else Set(e, ("name", n)); });
        var def = e.Def ?? new JsonObject();
        Fields[e.Kind](this, e, def);
    }

    /// <summary>種類ごとの欄</summary>
    static readonly Dictionary<AssetKind, Action<AssetSheet, AssetEntry, JsonObject>> Fields = new()
    {
        [AssetKind.Pattern] = (s, e, def) => s.Pattern(e, def), [AssetKind.Door] = (s, e, def) => s.Door(e, def), [AssetKind.Pillar] = (s, e, def) => s.Pillar(e, def),
        [AssetKind.Window] = (s, e, def) => s.WindowFields(e, def), [AssetKind.Railing] = (s, e, def) => s.Railing(e, def), [AssetKind.FloorRim] = (s, e, def) => s.FloorRim(e, def),
        [AssetKind.Frame] = (s, e, def) => s.FrameFields(e, def), [AssetKind.Object] = (s, e, def) => s.Object(e, def), [AssetKind.Task] = (s, e, def) => s.Task(e, def),
        [AssetKind.Minigame] = (s, e, def) => s.Minigame(e, def), [AssetKind.Theme] = (s, e, def) => s.ThemeFields(e, def),
        [AssetKind.Sound] = (s, e, def) => s.Sound(e, def), [AssetKind.Footstep] = (s, e, def) => s.Footstep(e, def), [AssetKind.Ambient] = (s, e, def) => s.Ambient(e, def),
        [AssetKind.ScatterBrush] = (s, e, def) => s.Mesh(e, def), [AssetKind.MeshStamp] = (s, e, def) => s.Mesh(e, def),
    };

    void Preview(AssetEntry e, double height) => sheet.Children.Add(new AssetPreview(e) { Height = height, Margin = new Thickness(0, 4) });

    void Pattern(AssetEntry e, JsonObject def)
    {
        if (InRoom(e)) Room(e); else Preview(e, 200);
        // 床は床だけ（欄なし）。壁は汎用壁・内壁・外壁から選ぶ
        if (PatternUses.Of(def) == PatternUses.Floor) SoundChoice(e, def, "asset.kind.footstep", "footstep", AssetPurpose.FootstepType);
        if (PatternUses.Of(def) is var use && use != PatternUses.Floor)
        {
            string[] uses = [PatternUses.Wall, PatternUses.InnerWall, PatternUses.OuterWall];
            sheet.Choice(UiText.T("AssetEditorWindow.ShowAsset.5"), uses.Select(PatternUses.Name).ToList(), Array.IndexOf(uses, use), i => Set(e, ("use", uses[i])));
        }
        if (ScriptProperties.FileOf(def) != null) { Script(e, def); return; }
        Variations(e, def);
        if (PatternUses.Of(def) != PatternUses.Floor) StretchRange(e, def);
    }

    /// <summary>壁が本来の高さより高いときに、引き延ばす範囲</summary>
    void StretchRange(AssetEntry e, JsonObject def)
    {
        if (AssetImages.Get(e.Pack, e.Kind.Preview(e.Pack, def)) is not { } image) return;
        var now = PatternStretch.Of(def);
        double usual = PatternStretch.UsualHeight(image.PixelSize.Height);
        void Change(PatternStretch? next) => Set(e, (PatternStretch.Key, next?.Written()));
        sheet.Section(UiText.T("pattern.stretch"));
        sheet.Choice(UiText.T("pattern.stretch.area"), [UiText.T("pattern.stretch.all"), UiText.T("pattern.stretch.range")], now == null ? 0 : 1, i => Change(i == 0 ? null : PatternStretch.Start));
        if (now == null) return;
        sheet.Children.Add(new StretchPlan(image, now, now.Height ?? usual, Change));
        sheet.NumberField(UiText.T("pattern.stretch.to"), now.To, null, v => Change(now with { To = Math.Clamp(v ?? 1, now.From + 0.01, 1) }));
        sheet.NumberField(UiText.T("pattern.stretch.from"), now.From, null, v => Change(now with { From = Math.Clamp(v ?? 0, 0, now.To - 0.01) }));
        sheet.NumberField(UiText.T("pattern.stretch.height"), now.Height, PropertySheet.N(usual), v => Change(now with { Height = v is > 0 ? v : null }));
    }

    void Door(AssetEntry e, JsonObject def)
    {
        doorClose = Toggle(UiText.T("asset.preview.doorClose"), scene.ClosedDoors.Contains(0), on => { if (on) scene.ClosedDoors.Add(0); else scene.ClosedDoors.Remove(0); });
        Room(e, doorClose);
        string[] kinds = [DoorKinds.Front, DoorKinds.Side];
        sheet.Choice(UiText.T("AssetEditorWindow.ShowAsset.5"), [UiText.T("door.kind.front"), UiText.T("door.kind.side")], Array.IndexOf(kinds, DoorKinds.Of(def)), i => Set(e, ("kind", kinds[i])));
        Number(e, def, "asset.door.width", "width");
        Number(e, def, "asset.door.wallHeight", "wallHeight", "0.7");
        Number(e, def, "asset.door.scaleX", "scaleX");
        ImageField(e, def, "asset.door.rail", "rail");
        Text(e, def, "asset.door.template", "template", "Electrical/BottomDoor");
        PatternChoice(e, def, "asset.door.wallPattern", "wallPattern");
        sheet.Check(UiText.T("asset.door.shadow"), def["shadow"]?.GetValue<bool>() != false, null, v => Set(e, ("shadow", v ? null : false)));
        SoundChoice(e, def, "asset.door.openSound", "openSound", AssetPurpose.SoundType, UiText.T("sound.game"));
        SoundChoice(e, def, "asset.door.closeSound", "closeSound", AssetPurpose.SoundType, UiText.T("sound.game"));
    }

    void Pillar(AssetEntry e, JsonObject def)
    {
        Room(e);
        var shape = def["shape"] as JsonObject;
        var rect = shape?["rect"] as JsonArray;
        void Shape(string key, JsonNode value) => Set(e, ("shape", Ops.Of((key, value))));
        var polygon = (shape?["polygon"] as JsonArray)?.Select(q => new RoomPoint(q![0]!.GetValue<double>(), q[1]!.GetValue<double>())).ToList();
        JsonArray Plan(IEnumerable<RoomPoint> ps) => new([.. ps.Select(q => (JsonNode)new JsonArray(q.X, q.Y))]);
        sheet.Choice(UiText.T("asset.pillar.shape"), [UiText.T("asset.pillar.circle"), UiText.T("asset.pillar.rect"), UiText.T("asset.pillar.polygon")], polygon != null ? 2 : rect != null ? 1 : 0, i =>
        {
            // 自由な形は、左右が張り出した形から始める
            double w = rect?.ElementAtOrDefault(0).Number() ?? 2 * (shape?["circle"].Number() ?? 0.2), a = Math.Round(w / 2, 3), b = Math.Round(w / 4, 3);
            if (i == 0) Shape("circle", 0.25);
            else if (i == 1) Shape("rect", new JsonArray(0.4, 0.4));
            else Shape("polygon", Plan([new(-a, 0), new(-a, 0.1), new(-b, 0.1), new(-b, 0.06), new(b, 0.06), new(b, 0.1), new(a, 0.1), new(a, 0)]));
        });
        if (polygon != null) sheet.Children.Add(new PillarPlan(polygon, ps => Shape("polygon", Plan(ps))));
        if (rect != null)
        {
            double width = rect.ElementAtOrDefault(0).Number() ?? 0, depth = rect.ElementAtOrDefault(1).Number() ?? 0;
            sheet.NumberField(UiText.T("asset.pillar.width"), width, null, v => Shape("rect", new JsonArray(v ?? 0, depth)));
            sheet.NumberField(UiText.T("asset.pillar.depth"), depth, null, v => Shape("rect", new JsonArray(width, v ?? 0)));
        }
        else if (polygon == null) sheet.NumberField(UiText.T("asset.pillar.radius"), shape?["circle"].Number(), null, v => Shape("circle", v ?? 0));
        Number(e, def, "asset.pillar.height", "height");
        sheet.Check(UiText.T("asset.pillar.collider"), def["collider"]?.GetValue<bool>() ?? true, null, on => Set(e, ("collider", on ? null : false)));
        PatternChoice(e, def, "asset.pillar.pattern", "pattern", "property.pattern.wall");
        if (ScriptProperties.FileOf(def) == null) LineColor(e, def);
        Script(e, def);
    }

    void WindowFields(AssetEntry e, JsonObject def)
    {
        Room(e);
        Number(e, def, "asset.window.width", "width", N(WindowStyle.DefaultWidth));
        Number(e, def, "asset.window.height", "height", N(WindowStyle.DefaultHeight));
        Number(e, def, "asset.window.bottom", "bottom", N(WindowStyle.DefaultBottom));
        var style = WindowStyle.Of(def);
        JsonArray Points(IEnumerable<RoomPoint> ps) => new([.. ps.Select(q => (JsonNode)new JsonArray(q.X, q.Y))]);
        // 自由な形は、台形から始める
        sheet.Choice(UiText.T("asset.pillar.shape"), [UiText.T("asset.pillar.rect"), UiText.T("asset.pillar.polygon")], style.Shape != null ? 1 : 0, i => Set(e, ("shape", i == 0 ? null : Points([new(0, 0), new(1, 0), new(0.8, 1), new(0.2, 1)]))));
        if (style.Shape is { } shape && style is { Width: > 0, Height: > 0 }) sheet.Children.Add(new WindowPlan(shape, style.Width, style.Height, ps => Set(e, ("shape", Points(ps)))));
        sheet.Choice(UiText.T("asset.window.shadow"), [UiText.T("window.shadow.stays"), UiText.T("window.shadow.gone")], WindowStyle.Of(def).Shadow ? 0 : 1, i => Set(e, ("shadow", i == 0 ? null : false)));
        sheet.Section(UiText.T("window.range.full"));
        sheet.Choice(UiText.T("asset.window.innerLines"), [UiText.T("asset.window.innerLines.on"), UiText.T("asset.window.innerLines.off")], style.InnerLines ? 0 : 1, i => Set(e, ("innerLines", i == 0 ? null : false)));
        Number(e, def, "asset.window.floor", "floor", UiText.T("asset.window.floor.foot"));
        sheet.Section(UiText.T("InspectorPanel.Building.24"));
        if (ScriptProperties.FileOf(def) == null)
        {
            ImageField(e, def, "asset.window.image", "image");
            if (def["image"] == null) LineColor(e, def);
        }
        Script(e, def);
        static string N(double v) => PropertySheet.N(v);
    }

    void Railing(AssetEntry e, JsonObject def)
    {
        Room(e);
        Number(e, def, "edge.railing.height", "height", "0.25");
        Number(e, def, "edge.railing.spacing", "spacing", "0.5");
        Script(e, def);
    }

    void FrameFields(AssetEntry e, JsonObject def)
    {
        Room(e);
        if (ScriptProperties.FileOf(def) == null)
        {
            ImageField(e, def, "asset.frame.image", "image");
            ImageField(e, def, "asset.frame.postImage", "postImage");
            if (def["image"] == null && def["postImage"] == null) LineColor(e, def); else Number(e, def, "asset.object.ppu", "ppu", "100");
        }
        Script(e, def);
    }

    void FloorRim(AssetEntry e, JsonObject def)
    {
        Room(e);
        Number(e, def, "edge.floorRim.width", "width", "0");
        Number(e, def, "edge.floorRim.height", "height", "0");
        var color = def["color"].Text();
        sheet.ColorField(UiText.T("edge.floorRim.color"), color, null, c => Set(e, ("color", c)), empty: UiText.T("asset.floorRim.color.wall"), reset: color == null ? null : () => Set(e, ("color", null)));
        Script(e, def);
    }

    /// <summary>描くスクリプトと、そのプロパティ</summary>
    void Script(AssetEntry e, JsonObject def)
    {
        var files = edit.Pack.Files.Where(f => f.StartsWith(AssetPack.ScriptsFolder, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var file = ScriptProperties.FileOf(def);
        sheet.Section(UiText.T("asset.script"));
        // スクリプトを替えると、前のスクリプトの値は使えない
        sheet.Choice(UiText.T("asset.script"), [UiText.T("AssetEditorWindow.Fill.5"), .. files.Select(f => f[AssetPack.ScriptsFolder.Length..])],
            file == null ? 0 : files.FindIndex(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at ? at + 1 : -1, i => Set(e, ("script", i == 0 ? null : files[i - 1]), ("values", null)));
        sheet.Button(UiText.T("asset.script.import"), () => _ = window.PickScript(e));
        if (file != null) LineColor(e, def);
        var properties = ScriptProperties.Of(edit.Pack, e.Kind.Section, def);
        ScriptFields.Add(sheet, properties, k => (def["values"] as JsonObject)?[k], k => properties.Items!.First(p => p.Key == k).Default, (key, value) => Set(e, With(key, value)), (p, now, usual) =>
        {
            if (p.Type == ScriptPropertyType.Image)
            {
                var (thumb, change, remove) = ImageParts(e, now, p.Key, image => [With(p.Key, image)], () => Set(e, With(p.Key, null)));
                remove.IsEnabled = now != null;
                sheet.Field(p.Label, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { thumb, change, remove } });
                return;
            }
            var list = edit.Entries.Where(x => x.Kind == AssetKind.Pattern).ToList();
            sheet.Choice(p.Label, [ChoiceItem.Default(usual), .. list.Select(x => new ChoiceItem(x.Name, PatternUses.Name(AssetCatalog.UseOf(x))))],
                now == null ? 0 : list.FindIndex(x => x.Uid == now) is var at and >= 0 ? at + 1 : -1, i => Set(e, With(p.Key, i == 0 ? null : list[i - 1].Uid)));
        }, e.Kind == AssetKind.Window && WindowStyle.Of(def) is { Width: > 0, Height: > 0 } size ? size.Width / size.Height : 1);
        (string, JsonNode?) With(string key, JsonNode? value)
        {
            var values = (def["values"] as JsonObject)?.DeepClone() as JsonObject ?? new JsonObject();
            if (value == null) values.Remove(key); else values[key] = value;
            return ("values", values.Count == 0 ? null : values);
        }
    }

    /// <summary>置いた部屋でプレビューする物か</summary>
    static bool InRoom(AssetEntry? e) => e?.Kind.ShownInRoom(e.Def) == true;

    void Object(AssetEntry e, JsonObject def)
    {
        if (AnimationPreview.Of(e) is { } moving) { moving.Height = 200; moving.Margin = new Thickness(0, 4); sheet.Children.Add(moving); }
        else Preview(e, 200);
        ImageField(e, def, "AssetEditorWindow.Fill.4", "image");
        Number(e, def, "asset.object.ppu", "ppu", "100");
        var pivot = def["pivot"] as JsonArray;
        sheet.Field(UiText.T("asset.object.pivot"), Pair(pivot?.ElementAtOrDefault(0).Number() ?? 0.5, pivot?.ElementAtOrDefault(1).Number() ?? 0.5, (x, y) => Set(e, ("pivot", new JsonArray(x, y)))));
        string[] layers = [ObjectLayers.Back, ObjectLayers.Just, ObjectLayers.Front];
        sheet.Choice(UiText.T("asset.object.layer"), layers.Select(ObjectLayerChoices.Name).ToList(), Array.IndexOf(layers, def["layer"].Text() ?? ObjectLayers.Just),
            i => Set(e, ("layer", layers[i] == ObjectLayers.Just ? null : layers[i])));
        if (def["layer"].Text() != ObjectLayers.Front) ImageField(e, def, "asset.object.frontMask", "frontMask");
        sheet.Section(UiText.T("animation"));
        var now = ObjectAnimation.Of(def) ?? new();
        void Change(string key, JsonNode? value) => Set(e, (ObjectAnimation.Key, Changed(key, value)));
        JsonNode? Changed(string key, JsonNode? value)
        {
            var next = (def[ObjectAnimation.Key] as JsonObject)?.DeepClone().AsObject() ?? new JsonObject();
            if (value == null) next.Remove(key); else next[key] = value;
            return next.Count == 0 ? null : next;
        }
        Frames(e, now.Frames ?? [], list => Change("frames", list.Count == 0 ? null : Ops.List(list)), aliases => Changed("frames", Ops.List([.. now.Frames ?? [], .. aliases])));
        AnimationFields.Show(sheet, now, null, def["console"] == null && def["device"] == null, Change, ObjectAnimation.Of(new PlacedObject(), def)?.Clock(null, ""));
    }

    /// <summary>コマの並び: つまみで並べ替え、画像を足す・外す</summary>
    void Frames(AssetEntry e, List<string> frames, Action<List<string>> change, Func<List<string>, JsonNode?> added)
    {
        if (frames.Count > 0)
        {
            var list = new ReorderPanel { Margin = new Thickness(0, 2) };
            for (int i = 0; i < frames.Count; i++)
            {
                int at = i;
                var remove = Icons.Tool(Icons.Delete, UiText.T("animation.frames.remove"), () => change(Without(frames, at)), small: true);
                var thumb = Thumbnail(AssetImages.Get(edit.Pack, frames[i]), 28);
                ToolTip.SetTip(thumb, frames[i]);
                list.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Tag = $"frame/{i}", Children = { new TextBlock { Text = $"{i + 1}", Width = 24, VerticalAlignment = VerticalAlignment.Center, Foreground = AppTheme.Dim }, thumb, remove } }, movable: true);
            }
            list.Moved += (from, before) =>
            {
                var next = frames.ToList();
                next.RemoveAt(from);
                next.Insert(before > from ? before - 1 : before, frames[from]);
                change(next);
            };
            sheet.Children.Add(new ScrollViewer { Content = list, MaxHeight = 200 });
        }
        sheet.Buttons((UiText.T("animation.frames.add"), async () =>
        {
            var files = await ImagePickerWindow.PickFiles(window, true);
            if (files.Count > 0) window.AddFrames(e, files, added);
        }, true, null), (UiText.T("animation.frames.clear"), () => change([]), frames.Count > 0, null));
    }

    void Task(AssetEntry e, JsonObject def)
    {
        (string Name, int Id)[] maps = [("Skeld", 0), ("MiraHQ", 1), ("Polus", 2), ("Airship", 4), ("Fungle", 5)];
        sheet.Choice(UiText.T("asset.task.map"), maps.Select(m => m.Name).ToList(), Array.FindIndex(maps, m => m.Name == def["map"].Text()), i => Set(e, ("map", maps[i].Name), ("mapId", maps[i].Id)));
        Text(e, def, "asset.task.task", "task", "RebootWifi");
        Text(e, def, "asset.task.taskType", "taskType", "RebootWifi");
        string[] lengths = ["short", "long", "common"];
        sheet.Choice(UiText.T("asset.task.length"), [UiText.T("asset.task.short"), UiText.T("asset.task.long"), UiText.T("asset.task.common")], Array.IndexOf(lengths, def["length"].Text()), i => Set(e, ("length", lengths[i])));
        Number(e, def, "asset.task.maxStep", "maxStep", "1");
    }

    /// <summary>アセットテーマ: 値ごとに、同じアセットパックの合うアセットから選ぶ。マップのアセットテーマは色</summary>
    void ThemeFields(AssetEntry e, JsonObject def)
    {
        Preview(e, 160);
        if (AssetThemes.TypeOf(def) == AssetThemes.Map)
        {
            sheet.ColorField(UiText.T("inspector.capColor"), def[AssetThemes.Cap].Text(), AssetThemes.DefaultCap, c => Set(e, (AssetThemes.Cap, c)));
            sheet.ColorField(UiText.T("inspector.lineColor"), def[AssetThemes.Line].Text(), AssetThemes.DefaultLine, c => Set(e, (AssetThemes.Line, c)));
            return;
        }
        foreach (var (key, section) in AssetThemes.BuildingSlots) AssetChoice(e, def, UiText.T("theme." + key), key, x => x.Kind.Section == section && AssetThemes.Fits(key, x.Def));
    }

    // ---- 音

    /// <summary>アセットの中の音の参照（同じパックの UID か "パック/UID"）を、欄に出す形にする</summary>
    string? Reference(string? r) => r == null || Names.SplitAssetRef(r) != null ? r : $"{edit.Pack.Id}/{r}";

    void SoundChoice(AssetEntry e, JsonObject def, string label, string key, AssetPurpose purpose, string? usual = null) =>
        sheet.AssetField(UiText.T(label), Reference(def[key].Text()), usual, purpose, edit.Project, r => Set(e, (key, r)));

    void Sound(AssetEntry e, JsonObject def)
    {
        Preview(e, 120);
        SoundFields.PlayButtons(sheet, e);
        if (SoundPlayer.Length(e) is { } length) sheet.Row(UiText.T("sound.length"), UiText.T("sound.seconds", new { value = PropertySheet.N(Math.Round(length, 2)) }));
        if (def["file"].Text() is { } file) sheet.Row(UiText.T("sound.file"), file);
        if ((string?)(def["game"] as JsonObject)?["clip"] is { } clip) sheet.Row(UiText.T("sound.gameClip"), clip);
        else sheet.Button(UiText.T("sound.pickFile"), () => _ = window.PickSound(e));
    }

    void Footstep(AssetEntry e, JsonObject def)
    {
        Preview(e, 120);
        SoundFields.PlayButtons(sheet, e);
        var list = (def["sounds"] as JsonArray ?? []).Select(x => Reference((string?)x)!).ToList();
        SoundFields.List(sheet, edit.Project, UiText.T("asset.kind.sound"), list, null, next => Set(e, ("sounds", Ops.List(next))));
    }

    void Ambient(AssetEntry e, JsonObject def)
    {
        Preview(e, 120);
        SoundFields.PlayButtons(sheet, e);
        SoundChoice(e, def, "asset.kind.sound", "sound", AssetPurpose.SoundType);
        Number(e, def, "sound.volume", "volume", PropertySheet.N(AmbientInfo.DefaultVolume));
        Number(e, def, "sound.distance", "distance", UiText.T("sound.distance.area"));
        Number(e, def, "sound.walls", "walls", "0");
        Number(e, def, "sound.fade", "fade", PropertySheet.N(AmbientInfo.DefaultFade));
        sheet.Check(UiText.T("sound.muffled"), (bool?)def["muffled"] == true, null, on => Set(e, ("muffled", on ? true : null)));
    }

    void Mesh(AssetEntry e, JsonObject def)
    {
        Preview(e, 200);
        sheet.Button(UiText.T("meshAsset.edit"), () => window.EditMesh(e.Uid!));
        sheet.Row(UiText.T("meshAsset.faces"), MeshAssets.Faces(def).Count.ToString(CultureInfo.InvariantCulture));
        if (e.Kind == AssetKind.ScatterBrush)
            sheet.NumberField(UiText.T("meshAsset.jitter"), MeshAssets.Jitter(def), null, v => { if (v is null or >= 0 and <= MeshAssets.MaxJitter) Set(e, ("jitter", v is null or 0 ? null : v)); else Refresh(); });
    }

    // ---------------------------------------------------------------- プレビューの部屋

    /// <summary>プレビューの部屋と、その上の切り替え（tools と「影を見る」）。描き終わるまでは、前の部屋</summary>
    void Room(AssetEntry e, params Control[] tools)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 6, 0, 0) };
        bar.Children.AddRange(tools);
        if (tools.Length > 0) bar.Children.Add(DesignTheme.Separator());
        bar.Children.Add(Toggle(UiText.T("asset.preview.light"), scene.ShadowOn, on => scene.ShadowOn = on));
        sheet.Children.Add(bar);
        sheet.Children.Add(scene);
        if (drawn != (e.Uid!, edit.Version)) drawing.Request();
    }

    ToggleButton Toggle(string text, bool on, Action<bool> changed)
    {
        var b = new ToggleButton { Content = text, IsChecked = on };
        b.Classes.Add("mode");
        b.IsCheckedChanged += (_, _) => { changed(b.IsChecked == true); scene.InvalidateVisual(); };
        return b;
    }

    async System.Threading.Tasks.Task DrawScene()
    {
        if (tree.Current.AssetUid is not { } uid || !InRoom(edit.Entry(uid))) return;
        int version = edit.Version;
        var path = edit.Project.Files.FullPath(sceneFile);
        var r = await Tools.Render(edit.PendingJson, "asset", edit.Project.AumapPath, "--asset", uid, "--out", path, "--ops", "-");
        if (r.Output["out"] == null)
        {
            if (drawing.Disposed) return;
            Failed?.Invoke(r.ErrorMessage ?? r.Diagnostics().Items.FirstOrDefault()?.Message ?? "");
            scene.Show(null);
            return;
        }
        Bitmap image;
        using (var stream = new MemoryStream(await File.ReadAllBytesAsync(path))) image = new Bitmap(stream);
        File.Delete(path);
        // 描いている間に、ほかの物を選んだか変えた（もう一度描く）
        if (drawing.Disposed || tree.Current.AssetUid != uid) { image.Dispose(); return; }
        drawn = (uid, version);
        scene.Show(PreviewScene.Of(image, r.Output));
    }

    // ---------------------------------------------------------------- 欄

    void Set(AssetEntry e, params (string Key, JsonNode? Value)[] set) { if (!edit.Set(e, set)) Refresh(); }


    /// <summary>数の欄（空にすると、その値を消す）</summary>
    void Number(AssetEntry e, JsonObject def, string label, string key, string? placeholder = null) => sheet.NumberField(UiText.T(label), def[key].Number(), placeholder, v => Set(e, (key, v)));
    /// <summary>文字の欄（空にすると、その値を消す）</summary>
    void Text(AssetEntry e, JsonObject def, string label, string key, string placeholder) => sheet.TextField(UiText.T(label), def[key].Text(), placeholder, t => Set(e, (key, Blank(t))));
    void PatternChoice(AssetEntry e, JsonObject def, string label, string key, string? none = null) => AssetChoice(e, def, UiText.T(label), key, x => x.Kind == AssetKind.Pattern, none);

    /// <summary>輪郭線の色（書かなければ、壁の輪郭線の色）</summary>
    void LineColor(AssetEntry e, JsonObject def)
    {
        var color = def["lineColor"].Text();
        sheet.ColorField(UiText.T("asset.lineColor"), color, null, c => Set(e, ("lineColor", c)), empty: UiText.T("asset.lineColor.wall"), reset: color == null ? null : () => Set(e, ("lineColor", null)));
    }

    /// <summary>同じアセットパックのアセットを選ぶ欄（なしで値を消す。値は UID）</summary>
    void AssetChoice(AssetEntry e, JsonObject def, string label, string key, Func<AssetEntry, bool> fits, string? none = null)
    {
        var list = edit.Entries.Where(fits).ToList();
        var current = def[key].Text();
        sheet.Choice(label, [none == null ? new ChoiceItem(UiText.T("AssetEditorWindow.Fill.5")) : ChoiceItem.Default(UiText.T("property.default", new { value = UiText.T(none) })), .. list.Select(x => new ChoiceItem(x.Name, x.Kind == AssetKind.Pattern ? PatternUses.Name(AssetCatalog.UseOf(x)) : null))],
            current == null ? 0 : list.FindIndex(x => x.Uid == current) is var at and >= 0 ? at + 1 : -1, i => Set(e, (key, i == 0 ? null : list[i - 1].Uid)));
    }

    void ImageField(AssetEntry e, JsonObject def, string label, string key)
    {
        var (thumb, change, remove) = ImageParts(e, def[key].Text(), key, image => [(key, image)], () => Set(e, (key, null)));
        sheet.Field(UiText.T(label), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { thumb, change, remove } });
    }

    /// <summary>画像のプレビュー・「画像を変更」・「削除」。set は、選んだ画像のパスから、変えるデータを作る（取り込むときは、まだ決まっていないので別名）</summary>
    (Control Thumbnail, Button Change, Button Remove) ImageParts(AssetEntry e, string? current, string tag, Func<string, (string Key, JsonNode? Value)[]> set, Action remove)
    {
        var thumb = Thumbnail(current != null ? AssetImages.Get(edit.Pack, current) : null, 48);
        if (current != null) ToolTip.SetTip(thumb, current);
        var change = new Button { Content = UiText.T("image.change"), Tag = tag };
        change.Click += async (_, _) =>
        {
            var picker = new ImagePickerWindow(edit.Pack, current);
            await picker.ShowDialog(window);
            if (picker.Result is { } chosen) Set(e, set(chosen));
            else if (picker.Import is { } file) window.ImportFor(e, file, set);
        };
        var delete = new Button { Content = UiText.T("image.remove"), Tag = "remove/" + tag };
        delete.Click += (_, _) => remove();
        return (thumb, change, delete);
    }

    /// <summary>X・Y の 2 つの数の欄（どちらかを変えると、両方で commit）</summary>
    static Control Pair(double x, double y, Action<double, double> commit)
    {
        TextBox Box(double v) => new() { Text = PropertySheet.N(v), Width = 80 };
        TextBox bx = Box(x), by = Box(y);
        void Commit()
        {
            if (PropertySheet.TryNumber(bx.Text ?? "", out var a) && a is { } nx && PropertySheet.TryNumber(by.Text ?? "", out var b) && b is { } ny && (nx != x || ny != y)) commit(nx, ny);
        }
        foreach (var t in new[] { bx, by })
        {
            t.LostFocus += (_, _) => Commit();
            t.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
        }
        static TextBlock Name(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center, Foreground = AppTheme.Dim, Margin = new Thickness(2, 0) };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { Name("X"), bx, Name("Y"), by } };
    }
}
