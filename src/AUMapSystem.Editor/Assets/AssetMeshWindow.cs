using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace AUMapSystem.Editor;

/// <summary>メッシュエディタで編集するメッシュアセット（散布ブラシ・メッシュスタンプ）。塗りつぶしだけの形で、アセットのウィンドウと同じ編集に溜める</summary>
public sealed class AssetMesh(AssetEdit edit, string uid) : MeshModel(edit)
{
    (MapProject Of, MeshGeometry Geometry)? read;

    public AssetEntry? Entry => edit.Entry(uid);
    List<MeshFace> Faces => MeshAssets.Faces(Entry?.Def);

    public override MeshGeometry Geometry
    {
        get
        {
            if (read is not { } r || !ReferenceEquals(r.Of, edit.Project))
                read = r = (edit.Project, new MeshGeometry(null, [], Faces.Select(f => new PaintSpec { Kind = "area", Color = f.Color, Shape = f.Shape, Rim = f.Rim }).ToList()));
            return r.Geometry;
        }
    }

    public override bool HasOutline => false;
    public override bool ColorOptional => Entry?.Kind == AssetKind.ScatterBrush;
    public override double Grid => 0.05;
    public override float[] BaseColor => MapColor.Parse(Geometry.Paint.LastOrDefault(q => q.Color != null)?.Color, "#5A4068");

    JsonObject Write(IEnumerable<MeshFace> faces)
    {
        var set = new JsonObject();
        MeshAssets.WriteFaces(set, faces);
        return Ops.Op("asset.set", ("asset", uid), ("set", set));
    }

    protected override JsonObject SetOutline(ShapeSpec shape) => throw new NotSupportedException();
    public override JsonObject SetHoles(IEnumerable<ShapeSpec> holes) => throw new NotSupportedException();

    public override JsonObject SetPaint(int k, params (string Key, JsonNode? Value)[] set)
    {
        var faces = Faces;
        var face = (JsonObject)Ops.Value(faces[k])!;
        foreach (var (key, value) in set)
            if (value == null) face.Remove(key);
            else if (key == "rim" && face["rim"] is JsonObject rim) foreach (var (rk, rv) in value.AsObject()) rim[rk] = rv?.DeepClone();   // 縁取りは、書いたキーだけ
            else face[key] = value.DeepClone();
        faces[k] = ModelJson.Read<MeshFace>(face.ToJsonString());
        return Write(faces);
    }

    public override JsonObject AddPaint(PaintSpec paint) => Write(Faces.Append(new MeshFace { Color = paint.Color, Shape = paint.Shape!, Rim = paint.Rim }));
    public override JsonObject RemovePaint(int k) => Write(Faces.Where((_, i) => i != k));

    public override JsonObject OrderPaint(int k, int target, bool front)
    {
        var faces = Faces;
        var face = faces[k];
        faces.RemoveAt(k);
        faces.Insert(target - (k < target ? 1 : 0) + (front ? 1 : 0), face);
        return Write(faces);
    }
}

/// <summary>
/// メッシュアセット 1 つのメッシュエディタ。編集は、開いたアセットのウィンドウと同じ物で、保存・元に戻す・外部の変更との調整も、そのウィンドウがする
/// </summary>
public sealed class AssetMeshWindow : Window
{
    readonly AssetWindow owner;
    readonly AssetMesh model;
    readonly MeshCanvas canvas;
    readonly MeshList list;
    readonly LatestTask faces;
    int drawn = -1;

    // 画面のテストから触る部品
    internal MeshCanvas Canvas => canvas;
    internal MeshList List => list;
    internal MeshPanel Panel { get; }
    internal bool Waiting => faces.Busy || drawn != owner.Edit.Version;
    internal string Uid { get; }
    internal bool Operating => canvas.Operating;

    public AssetMeshWindow(AssetWindow owner, string uid)
    {
        (this.owner, Uid) = (owner, uid);
        Width = 1200; Height = 800;
        model = new AssetMesh(owner.Edit, uid);
        canvas = new MeshCanvas(model);
        list = new MeshList(model, canvas) { Width = 260 };
        Panel = new MeshPanel(model, canvas);
        faces = new LatestTask(DrawFaces);
        var status = new StatusBar();
        status.Message.Bind(TextBlock.TextProperty, owner.StatusText);

        Button Tool(string text, Action click)
        {
            var b = new Button { Content = UiText.T(text) };
            b.Click += (_, _) => click();
            return b;
        }
        var top = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(8, 6),
            Children = { Tool("meshEditor.save", () => _ = owner.Save()), Tool("meshEditor.undo", owner.Undo), Tool("meshEditor.redo", owner.Redo), Tool("meshEditor.fit", canvas.FitAll) },
        };
        Content = AppLayout.Shell(top, status, list, Panel, canvas, null, 0);

        canvas.CursorMoved += w => status.Position.Text = $"x {w.X:0.00}  y {w.Y:0.00}";
        model.Changed += Edited;
        KeyDown += OnKey;
        Opened += (_, _) => { canvas.FitAll(); canvas.Focus(); };
        Closing += (_, _) => { if (AppLayout.IsTyping(this)) canvas.Focus(); };   // 入力中の値を確定する
        Closed += (_, _) =>
        {
            faces.Dispose();
            canvas.Dispose();
            model.Dispose();
        };
        Edited();
    }

    void Edited()
    {
        if (model.Entry is not { } e) { Close(); return; }   // アセットが削除された
        Title = UiText.T("meshEditor.title", new { name = e.Name, dirty = owner.Edit.Dirty ? " *" : "" });
        if (!owner.Edit.Previewing && drawn != owner.Edit.Version) faces.Request();
    }

    async Task DrawFaces()
    {
        var edit = owner.Edit;
        int version = edit.Version;
        var r = await Tools.Render(edit.PendingJson, "asset", edit.Project.AumapPath, "--asset", Uid, "--ops", "-");
        if (faces.Disposed) return;
        drawn = version;
        if (r.ErrorMessage != null || edit.Version != version) return;   // 描いている間に変わったら、次に描いた物を出す
        canvas.Show(r.Output["faces"]!.AsArray().Select(f => new MeshFill(f!["color"] is { } c ? ColorEditor.Parse((string)c!)!.Value : MeshPainter.ScatterFill, BuildingPicture.Shape(f["polygons"]!.AsArray()))).ToList());
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        owner.OnKey(sender, e);
        if (e.Handled || AppLayout.IsTyping(this) || e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        switch (e.Key)
        {
            case Key.F: canvas.FitAll(); break;
            case Key.Delete: canvas.RemoveSelected(); break;
            default: return;
        }
        e.Handled = true;
    }
}
