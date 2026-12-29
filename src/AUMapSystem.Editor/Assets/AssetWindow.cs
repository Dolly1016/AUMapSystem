using System.Text.Json.Nodes;
using AUMapSystem.Audio;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace AUMapSystem.Editor;

/// <summary>
/// アセットのウィンドウ。マップのローカルアセット（主な画面のメニューから）か、アセットプロジェクト（.auasset を開いたとき）を編集する。
///   左   アセットの木（AssetTree）
///   中   選んだ物の内容と設定（AssetSheet）。下に、今の中身の検査
/// 検査のエラーが残っていても保存できる。書き出しは、保存していない編集も含めて aumap-cli export がする
/// </summary>
public sealed class AssetWindow : EditWindow
{
    readonly MapSession session;
    readonly AssetEdit edit;
    readonly AssetTree tree;
    readonly AssetSheet sheet;

    // 画面のテストから触る部品
    internal AssetEdit Edit => edit;
    internal AssetTree Tree => tree;
    internal AssetSheet Sheet => sheet;
    internal MapSession Session => session;
    IEnumerable<AssetMeshWindow> MeshWindows => OwnedWindows.OfType<AssetMeshWindow>();

    /// <summary>書き出したアセットプロジェクトを開く</summary>
    public event Action<string>? OpenRequested;

    public AssetWindow(MapSession session) : this(session, new AssetEdit(session.Project)) { }

    AssetWindow(MapSession session, AssetEdit edit) : base(session, edit)
    {
        (this.session, this.edit) = (session, edit);
        Width = 1180; Height = 820;
        tree = new AssetTree(edit);
        sheet = new AssetSheet(this, edit, tree);
        var export = new Button { Content = UiText.T(edit.Info == null ? "AssetEditorWindow.AssetEditorWindow.2" : "AssetEditorWindow.AssetEditorWindow.4") };
        export.Click += (_, _) => _ = edit.Info == null ? ExportProject() : ExportZip();
        var top = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(6, 0),
            Children =
            {
                Icons.Tool(Icons.Save, UiText.T("AssetEditorWindow.AssetEditorWindow.6"), () => _ = Save()),
                Icons.Tool(Icons.Undo, UiText.T("AssetEditorWindow.AssetEditorWindow.7"), Undo),
                Icons.Tool(Icons.Redo, UiText.T("AssetEditorWindow.AssetEditorWindow.9"), Redo),
                DesignTheme.Separator(), Icons.Tool(Icons.Delete, UiText.T("AssetEditorWindow.AssetEditorWindow.11"), () => Remove(tree.Current)),
                DesignTheme.Separator(), export,
            },
        };
        Content = AppLayout.Shell(top, status, tree, null, sheet, errors, 150);

        tree.Selected += sheet.Refresh;
        tree.AddRequested += Add;
        tree.AddMediaRequested += () => _ = AddMedia();
        tree.RemoveRequested += Remove;
        tree.PublishRequested += Publish;
        tree.Dropped += AddFiles;
        sheet.Failed += m => status.Message.Text = m;
        errors.Activated += d => { if (tree.At(d.Pointer) is { } at) tree.Select(at); };
        Closed += (_, _) => { sheet.Dispose(); SoundPlayer.Stop(); };
        Begin();
    }

    protected override string Caption => UiText.T("AssetEditorWindow.ShowInfo.11");
    protected override string EditedName => Caption;
    protected override string TitleText(string dirty)
    {
        var path = edit.Project.AumapPath;
        return UiText.T("AssetEditorWindow.Refresh.1", new
        {
            dirty, title = edit.Info is { } i ? UiText.T("AssetEditSession.Title.1", new { path = Path.GetFileName(path), id = i.Id, version = i.Version }) : UiText.T("AssetEditSession.Title.2", new { aumapPath = Path.GetFileName(path) }),
        });
    }

    protected override bool AllowErrors => true;
    protected override bool Operating => MeshWindows.Any(w => w.Operating);
    protected override void Enable(bool on)
    {
        base.Enable(on);
        foreach (var w in MeshWindows) ((Control)w.Content!).IsEnabled = on;
    }
    protected override void FocusView() => tree.Tree.Focus();
    protected override void CommitTyping()
    {
        base.CommitTyping();
        foreach (var w in MeshWindows.Where(w => AppLayout.IsTyping(w))) w.Canvas.Focus();
    }

    protected override void Edited()
    {
        var log = edit.Validate();
        tree.Refresh(log);
        sheet.Refresh();
        ShowErrors(log);
    }

    protected override bool KeyPressed(KeyEventArgs e, bool ctrl)
    {
        if (e.Key != Key.Delete || ctrl) return false;
        Remove(tree.Current);
        return true;
    }

    // ---------------------------------------------------------------- アセット

    /// <summary>アセットを追加して選ぶ。表示名は「新しい○○」（既にあれば番号を付ける）</summary>
    internal void Add(AssetGroup g)
    {
        var first = UiText.T("asset.newName", new { kind = g.Label });
        var name = first;
        for (int n = 2; edit.Entries.Any(e => e.Kind == g.Kind && Names.Same(e.Name, name)); n++) name = $"{first} {n}";
        // UID は、保存しても変わらないように、ここで決める
        var uid = Uids.New(Uids.Asset, edit.Pack.Items.Select(i => i.Uid));
        var label = UiText.T("AssetEditorWindow.AddAsset.1", new { kind = g.Label, name });
        if (edit.Apply(UiText.T("AssetEditSession.AddAsset.1", new { kind = g.Label, name }), Ops.Op("asset.add", ("section", g.Kind.Section), ("name", name), ("uid", uid), ("set", g.First))) == null) return;
        tree.Select(new AssetSelection.Asset(uid));
        status.Message.Text = label;
    }

    /// <summary>アセットか画像を削除する</summary>
    void Remove(AssetSelection selected)
    {
        if (selected.Removal(edit) is { } removal && edit.Apply(removal.Label, removal.Op) != null) status.Message.Text = removal.Done;
    }

    /// <summary>散布ブラシ・メッシュスタンプのメッシュエディタを開く（もう開いていれば、前に出す）</summary>
    internal AssetMeshWindow EditMesh(string uid)
    {
        if (MeshWindows.FirstOrDefault(w => w.Uid == uid) is { } open) { open.Activate(); return open; }
        var w = new AssetMeshWindow(this, uid);
        w.Show(this);
        return w;
    }

    // ---------------------------------------------------------------- メディア

    /// <summary>ファイルを読む編集（読めなければ、理由を出す）</summary>
    IReadOnlyList<string>? ApplyFiles(string label, Func<JsonObject[]> ops)
    {
        try { return edit.Apply(label, ops()); }
        catch (Exception e) when (Faults.IsFile(e)) { status.Message.Text = e.Message; return null; }
    }

    internal async Task AddMedia() => AddFiles(await ImagePickerWindow.PickFiles(this, true));

    /// <summary>PNG を images/ に取り込んで、最後の画像を選ぶ。音のファイルは、音のアセットにする（ほかのファイルは取り込まない）</summary>
    internal void AddFiles(IReadOnlyList<string> files)
    {
        if (files.Where(SoundData.Known).ToList() is { Count: > 0 } sounds) AddSounds(sounds);
        var images = files.Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).ToList();
        if (images.Count == 0) return;
        var label = UiText.T("AssetEditSession.ImportFile.1", new { inner = Path.GetFileName(images[0]) });
        if (images.Count > 1) label = UiText.T("op.label.more", new { label, count = images.Count - 1 });
        if (ApplyFiles(label, () => images.Select(f => edit.Import(f, "images/" + Path.GetFileName(f))).ToArray()) is { } added) tree.Select(new AssetSelection.File(added[^1]));
    }

    /// <summary>画像を取り込んで（外部に非公開）、アセットに設定する</summary>
    internal void ImportFor(AssetEntry e, string file, Func<string, (string Key, JsonNode? Value)[]> set) => ApplyFiles(UiText.T("op.label.set", new { name = e.Name }), () =>
    {
        var import = edit.Import(file, AssetPack.PrivateFolder + Path.GetFileName(file));
        var alias = edit.NewAlias();
        import["as"] = alias;
        return [import, AssetEdit.SetOp(e, set(alias))];
    });

    /// <summary>画像を、名前の順に取り込んで（外部に非公開）、オブジェクトのコマの後ろに足す。画像の無いアセットなら、最初のコマを画像にする</summary>
    internal void AddFrames(AssetEntry e, IReadOnlyList<string> files, Func<List<string>, JsonNode?> animation) => ApplyFiles(UiText.T("op.label.set", new { name = e.Name }), () =>
    {
        var imports = files.OrderBy(f => System.Text.RegularExpressions.Regex.Replace(f, @"\d+", n => n.Value.PadLeft(12, '0')), StringComparer.OrdinalIgnoreCase).Select(f =>
        {
            var import = edit.Import(f, AssetPack.PrivateFolder + Path.GetFileName(f));
            import["as"] = edit.NewAlias();
            return import;
        }).ToList();
        var aliases = imports.Select(i => (string)i["as"]!).ToList();
        var set = new List<(string, JsonNode?)> { (ObjectAnimation.Key, animation(aliases)) };
        if (e.Def?["image"] == null) set.Add(("image", aliases[0]));
        return [.. imports, AssetEdit.SetOp(e, [.. set])];
    });

    /// <summary>音のファイルを選ぶ</summary>
    internal async Task PickSound(AssetEntry e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiText.T("sound.pickFile"), FileTypeFilter = [new FilePickerFileType(UiText.T("sound.files")) { Patterns = SoundData.Extensions.Select(x => "*" + x).ToList() }],
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } file) ImportSound(e, file);
    }

    /// <summary>音を取り込んで、アセットに設定する</summary>
    internal void ImportSound(AssetEntry e, string file) => ApplyFiles(UiText.T("op.label.set", new { name = e.Name }), () =>
    {
        var import = edit.Import(file, SoundAssets.Folder + Path.GetFileName(file));
        var alias = edit.NewAlias();
        import["as"] = alias;
        // ほかの音のアセットが使っていない、前のファイルは消す
        return (string?)e.Def?["file"] is { } old && !edit.Entries.Any(x => x.Uid != e.Uid && x.Kind == AssetKind.Sound && old.Equals((string?)x.Def?["file"], StringComparison.OrdinalIgnoreCase))
            ? [import, AssetEdit.SetOp(e, ("file", alias)), Ops.Op("media.remove", ("media", old))] : [import, AssetEdit.SetOp(e, ("file", alias))];
    });

    /// <summary>落とした音のファイルを、ファイルの名前の音のアセットにして、最後の物を選ぶ</summary>
    void AddSounds(IReadOnlyList<string> files)
    {
        var uids = new List<string>();
        var names = edit.Entries.Where(e => e.Kind == AssetKind.Sound).Select(e => e.Name).ToList();
        if (ApplyFiles(UiText.T("AssetEditSession.ImportFile.1", new { inner = Path.GetFileName(files[0]) }), () => files.SelectMany(f =>
        {
            string first = Path.GetFileNameWithoutExtension(f), name = first;
            for (int n = 2; names.Any(x => Names.Same(x, name)); n++) name = $"{first} {n}";
            names.Add(name);
            var import = edit.Import(f, SoundAssets.Folder + Path.GetFileName(f));
            var alias = edit.NewAlias();
            import["as"] = alias;
            uids.Add(Uids.New(Uids.Asset, edit.Pack.Items.Select(i => i.Uid).Concat(uids)));
            return new[] { import, Ops.Op("asset.add", ("section", SoundAssets.Sounds), ("name", name), ("uid", uids[^1]), ("set", Ops.Of(("file", alias)))) };
        }).ToArray()) != null) tree.Select(new AssetSelection.Asset(uids[^1]));
    }

    /// <summary>スクリプトのファイルを選ぶ</summary>
    internal async Task PickScript(AssetEntry e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiText.T("asset.script.import"), FileTypeFilter = [new FilePickerFileType(UiText.T("asset.script.files")) { Patterns = ["*.js"] }],
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } file) ImportScript(e, file);
    }

    /// <summary>スクリプトを取り込んで、アセットに設定する</summary>
    internal void ImportScript(AssetEntry e, string file) => ApplyFiles(UiText.T("op.label.set", new { name = e.Name }), () =>
    {
        var import = edit.Import(file, AssetPack.ScriptsFolder + Path.GetFileName(file));
        var alias = edit.NewAlias();
        import["as"] = alias;
        return [import, AssetEdit.SetOp(e, ("script", alias), ("values", null))];
    });

    internal void Say(string text) => status.Message.Text = text;

    internal void Replace(string media, string file) => ApplyFiles(UiText.T("AssetEditSession.ReplaceFile.1", new { inner = media }), () => [edit.Replace(media, file)]);

    void Publish(string media, bool on)
    {
        var before = edit.Pack.Files;
        if (edit.Apply(UiText.T("op.label.publishMedia", new { name = media }), Ops.Op("media.publish", ("media", media), ("public", on))) == null) { tree.Refresh(edit.Validate()); return; }
        var moved = edit.Pack.Files.Except(before).Single();
        if (tree.Current.InImages) tree.Select(new AssetSelection.File(moved));
        status.Message.Text = UiText.T(on ? "media.madePublic" : "media.madePrivate", new { inner = moved });
    }

    // ---------------------------------------------------------------- 書き出し

    async Task<string?> PickTarget(string title, string name, string kind, string extension)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiText.T(title), SuggestedFileName = name + extension, DefaultExtension = extension[1..], FileTypeChoices = [new FilePickerFileType(UiText.T(kind)) { Patterns = ["*" + extension] }],
        });
        return file?.TryGetLocalPath();
    }

    async Task ExportZip()
    {
        CommitTyping();
        if (await PickTarget("AssetEditorWindow.ExportZip.1", $"{edit.Info!.Id}-{edit.Info.Version}", "AssetEditorWindow.ExportZip.2", ".zip") is { } path) await ExportTo(path);
    }

    async Task ExportProject()
    {
        CommitTyping();
        var info = new AssetPackInfo(Path.GetFileNameWithoutExtension(edit.Project.AumapPath) + "Assets", "1.0.0");
        var form = new FormDialog(UiText.T("AssetEditorWindow.ExportProject.1"), UiText.T("add.ok"), () =>
        {
            var log = new DiagnosticLog();
            info.Validate(log, AssetProject.Extension);
            return info.Id == "" ? "" : log.Items.FirstOrDefault()?.Message;
        });
        form.Text("id", info.Id, UiText.T("AssetEditorWindow.ShowInfo.2"), t => info = info with { Id = t.Trim() });
        form.Text(UiText.T("AssetEditorWindow.ShowInfo.5"), null, UiText.T("AssetEditorWindow.ShowInfo.6"), t => info = info with { Name = string.IsNullOrWhiteSpace(t) ? null : t.Trim() });
        form.Text(UiText.T("AssetEditorWindow.ShowInfo.7"), null, null, t => info = info with { Author = string.IsNullOrWhiteSpace(t) ? null : t.Trim() });
        if (!await form.Ask(this)) return;
        if (await PickTarget("AssetEditorWindow.ExportProject.2", info.Id, "AssetEditorWindow.ExportProject.3", AssetProject.Extension) is not { } path || !await ExportTo(path, info)) return;
        if (await AppLayout.Ask(this, UiText.T("AssetEditorWindow.ShowSelected.2"), UiText.T("AssetEditorWindow.ExportProject.4", new { path }), UiText.T("AssetEditorWindow.ExportProject.5"), UiText.T("AssetEditorWindow.ExportProject.6")) == 0)
            OpenRequested?.Invoke(path);
    }

    /// <summary>保存していない編集も含めて書き出す。info があればアセットプロジェクト、無ければ zip（書けたか）</summary>
    internal async Task<bool> ExportTo(string path, AssetPackInfo? info = null)
    {
        List<string> args = ["export", edit.Project.AumapPath, info == null ? "--zip" : "--project", path, "--ops", "-"];
        if (info != null)
        {
            args.AddRange(["--id", info.Id]);
            if (info.Name != null) args.AddRange(["--name", info.Name]);
            if (info.Author != null) args.AddRange(["--author", info.Author]);
        }
        var r = await Tools.Cli(edit.PendingJson, args.ToArray());
        if (r.ExitCode == 0) { status.Message.Text = UiText.T("AssetEditorWindow.ExportZip.4", new { path }); return true; }
        var log = edit.Validate();
        log.AddRange(r.Diagnostics().Items);
        ShowErrors(log);
        status.Message.Text = r.ErrorMessage ?? UiText.T("AssetEditorWindow.ExportZip.3");
        return false;
    }
}
