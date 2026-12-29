using AUMapSystem.Core;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using static AUMapSystem.Editor.Ops;
using Point = Avalonia.Point;

namespace AUMapSystem.Editor;

// 前面マスクの位置: 画面を押して、塗った所をどの y の物として描くかを決める。決めた位置は、横の線で出す
public sealed partial class BuildingCanvas
{
    static readonly IBrush DepthBrush = Color(255, 120, 200);

    /// <summary>選んでいる柵・オブジェクトか、塗っている前面マスクの持ち主</summary>
    public FrontMaskOwner? FrontOwner
    {
        get
        {
            var host = ObjectHost.Of(edit.Loaded);
            return Mode switch
            {
                EditorMode.Paint => PaintLayer is { } p ? Front(p.Mask) : null,
                EditorMode.Objects => FindObject(SelectedObject) is { } o ? FrontMaskOwner.Of(host, o) : null,
                EditorMode.Shape => edges.Count > 0 && IndexOf(edges[0]) is var i and >= 0 && Vertices[i].Edge?.Railing != null ? FrontMaskOwner.OfEdge(host, i) : null,
                EditorMode.Region => SelectedPartition is { } k && Parts[k].Railing != null ? FrontMaskOwner.OfPartition(host, k) : null,
                _ => null,
            };
        }
    }

    /// <summary>位置を選んでいる途中（次に押した所の y が、位置になる）</summary>
    public bool PickingDepth { get; private set; }

    public void PickDepth()
    {
        PickingDepth = true;
        cursor = null;
        Cursor = new Cursor(StandardCursorType.Cross);
        Message?.Invoke(UiText.T("frontMask.depth.picking"));
        Focus();
        InvalidateVisual();
    }

    void EndPickDepth()
    {
        if (!PickingDepth) return;
        PickingDepth = false;
        cursor = null;
        Cursor = null;
        Message?.Invoke("");
        InvalidateVisual();
    }

    /// <summary>カーソルの所の y（0.05 の格子。Alt で自由）</summary>
    static double DepthAt(double y, KeyModifiers mods) => mods.HasFlag(KeyModifiers.Alt) ? Math.Round(y, 3) : PointSnap.OnGrid(0, y, false).Y;

    void PressDepth(RoomPoint at, KeyModifiers mods)
    {
        var owner = FrontOwner;
        EndPickDepth();
        if (owner == null) return;
        var (key, value) = owner.Selector;
        edit.Apply(UiText.T("frontMask.depth.label"), Op("frontMask.depth", (key, value), ("depth", FrontMaskDepths.At), ("y", DepthAt(at.Y, mods))));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (PickingDepth && e.Key == Key.Escape)
        {
            EndPickDepth();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    void DrawDepth(DrawingContext ctx)
    {
        void Across(double y, IPen pen)
        {
            double at = ToScreen(0, y).Y;
            ctx.DrawLine(pen, new Point(0, at), new Point(Bounds.Width, at));
            Label(ctx, $"y = {PropertySheet.N(y)}", new Point(8, at - 18), DepthBrush);
        }
        if (FrontOwner is { Mask: { } mask, DepthY: { } now } && mask.Use != ObjectShapeUses.None) Across(now, new Pen(DepthBrush, 1.5));
        if (PickingDepth && cursor is { } c) Across(DepthAt(ToWorld(c).Y, KeyModifiers.None), new Pen(DepthBrush, 1.5, DashStyle.Dash));
    }
}
