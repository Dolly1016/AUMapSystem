using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;

namespace AUMapSystem.Editor;

/// <summary>メッシュの形の一覧: 輪郭・くり抜き・描き込み（上ほど手前。ドラッグで並べ替え、目のボタンで表示）。行のキーは MeshGeometry の番号</summary>
public sealed class MeshList : StackPanel
{
    readonly MeshModel model;
    readonly MeshCanvas canvas;
    readonly SortableTree tree = new() { Margin = new Thickness(6, 6, 6, 0) };
    string? shown;

    internal SortableTree Tree => tree;
    /// <summary>最後に開いた ＋ のメニュー（画面のテスト用）</summary>
    internal ContextMenu? LastAddMenu { get; private set; }

    public MeshList(MeshModel model, MeshCanvas canvas)
    {
        (this.model, this.canvas) = (model, canvas);
        Children.Add(tree);
        tree.Selected += k => { if (int.TryParse(k, out var i)) canvas.SetActive(i); };
        tree.Moved += Move;
        tree.VisibilityChanged += (k, visible) =>
        {
            int p = int.Parse(k) - model.Geometry.PaintBase;
            if (model.Edit.Apply(PaintLabel(p), model.SetPaint(p, ("hidden", visible ? null : true))) == null) { shown = null; Refresh(); }
        };
        canvas.SelectionChanged += Refresh;
        model.Changed += () => { if (!model.Edit.Previewing) Refresh(); };
        Refresh();
    }

    string PaintLabel(int k) => UiText.T("meshEditor.paintLabel", new { name = Named.PaintLabel(model.Geometry.Paint, k) });

    static string Icon(string kind) => kind switch { "path" => Icons.Pen, "scatter" => Icons.Brush, "stamp" => Icons.ModeObject, _ => Icons.ModeRegion };

    void Refresh()
    {
        var g = model.Geometry;
        var nodes = new List<SortNode>();
        if (model.HasOutline)
        {
            nodes.Add(new SortNode { Key = "0", Label = UiText.T("meshEditor.outlineItem"), Icon = Icons.ModeShape });
            nodes.Add(new SortNode
            {
                Key = "holes", Label = UiText.T("meshEditor.holes"), Add = _ => canvas.AddHole(), AddTip = UiText.T("meshEditor.addHole"),
                Children = g.Holes.Select((_, i) => new SortNode { Key = $"{i + 1}", Label = UiText.T("meshEditor.holeItem", new { n = i + 1 }), Icon = Icons.Minus, Menu = Remove(i + 1) }).ToList(),
            });
        }
        var paints = g.Paint.Select((q, k) => new SortNode
        {
            Key = $"{g.PaintBase + k}", Icon = Icon(q.Kind), Movable = true, Menu = Remove(g.PaintBase + k),
            Label = model.HasOutline ? Named.PaintLabel(g.Paint, k) : UiText.T("meshEditor.faceItem", new { n = k + 1 }),
            Sub = model.HasOutline && q.Id != null ? Named.PaintKind(q.Kind) : null, Visible = model.HasOutline ? q.Hidden != true : null,
        }).Reverse().ToList();
        nodes.Add(model.HasOutline
            ? new SortNode { Key = "paint", Label = UiText.T("meshEditor.paints"), Children = paints, Add = AddMenu, AddTip = UiText.T("meshEditor.addPaint") }
            : new SortNode { Key = "paint", Label = UiText.T("meshEditor.faces"), Children = paints, Add = _ => canvas.AddPaint("area"), AddTip = UiText.T("meshEditor.addFace") });
        // 中身が同じなら作り直さない（押している行を消さない）
        static string Text(SortNode n) => $"{n.Key}|{n.Label}|{n.Sub}|{n.Icon}|{n.Visible}[{string.Join(",", (n.Children ?? []).Select(Text))}]";
        var next = string.Join(";", nodes.Select(Text));
        if (next == shown) { tree.Select($"{canvas.Active}"); return; }
        shown = next;
        tree.Show(nodes, $"{canvas.Active}");
    }

    ContextMenu Remove(int index)
    {
        var item = new MenuItem { Header = UiText.T(model.Geometry.IsHole(index) ? "meshEditor.removeHole" : "meshEditor.removePaint") };
        item.Click += (_, _) => { canvas.SetActive(index); canvas.RemoveActive(); };
        return new ContextMenu { Items = { item } };
    }

    void AddMenu(Button plus)
    {
        var menu = new ContextMenu();
        foreach (var (text, kind) in new[] { ("meshEditor.addArea", "area"), ("meshEditor.addPath", "path"), ("meshEditor.addScatter", "scatter"), ("meshEditor.addStamp", "stamp") })
        {
            var item = new MenuItem { Header = UiText.T(text), Tag = "add/" + kind };
            item.Click += async (_, _) => await Add(kind);
            menu.Items.Add(item);
        }
        LastAddMenu = menu;
        menu.Open(plus);
    }

    async Task Add(string kind)
    {
        string? stamp = null;
        if (kind == "stamp")
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            (var chosen, stamp) = await AssetPickerWindow.Pick(owner, model.Edit.Project, AssetPurpose.MeshStamp, null, false);
            if (!chosen || stamp == null) return;
        }
        canvas.AddPaint(kind, stamp);
    }

    void Move(string key, string target, bool after)
    {
        int first = model.Geometry.PaintBase, k = int.Parse(key) - first, t = int.Parse(target) - first;
        // 一覧は手前が上: 「下」は奥
        int to = t - (k < t ? 1 : 0) + (after ? 0 : 1);
        if (to != k && model.Edit.Apply(UiText.T("meshEditor.orderPaint"), model.OrderPaint(k, t, !after)) != null) canvas.SetActive(first + to);
    }
}
