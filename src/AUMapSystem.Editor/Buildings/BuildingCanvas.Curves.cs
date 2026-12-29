using System.Text.Json.Nodes;
using Point = Avalonia.Point;
using Avalonia.Media;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>選んだ半透明な壁の、アセットが求める線と点（プロパティの種類 curve・points）の表示と編集。続いた壁の全部に、同じ線を書く</summary>
public sealed partial class BuildingCanvas
{
    /// <summary>選んだ線の点（プロパティのキーと、点の番号）</summary>
    public (string Key, int Point)? SelectedCurvePoint { get; private set; }

    /// <summary>選んだ、壁の全体の窓</summary>
    (int? Partition, int Index, WallWindow Window)? SelectedGlass =>
        SelectedFeature is (FeatureKind.Window, var k) && k < WindowItems.Count && WindowItems[k].Full == true ? (null, k, WindowItems[k])
        : SelectedPartition is { } pi && SelectedPartitionWindow is { } wk && wk < WindowsOf(pi).Count && WindowsOf(pi)[wk].Full == true ? (pi, wk, WindowsOf(pi)[wk]) : null;

    internal GlassRun? RunOf(int? partition, int index) => GlassRuns.Find(GlassRuns.Of(edit.Project, B), partition, index);

    /// <summary>選んだ半透明な壁の、描いてある線と点（書いていなければ、アセットの値）</summary>
    List<(string Key, bool Dots, PlacedCurve Placed)> GlassCurves()
    {
        if (SelectedGlass is not var (partition, index, w) || edit.Project.Asset(WindowStyle.Section, w.Type) is not { } asset || RunOf(partition, index) is not { } run) return [];
        var properties = ScriptProperties.Of(asset.Pack, WindowStyle.Section, asset.Item.Def);
        var values = properties.Merge(asset.Item.Def["values"] as JsonObject, w.Values == null ? null : new JsonObject(w.Values.Select(v => KeyValuePair.Create(v.Key, v.Value?.DeepClone()))));
        var all = new List<(string, bool, PlacedCurve)>();
        foreach (var p in properties.Items ?? [])
            if (p.Type is ScriptPropertyType.Curve or ScriptPropertyType.Points && DrawnCurve.Read(values[p.Key], p.Type == ScriptPropertyType.Points) is { Points.Count: > 0 } c)
                all.Add((p.Key, p.Type == ScriptPropertyType.Points, new PlacedCurve(c, run.Place, run.Local, Tolerance)));
        return all;
    }

    void DrawGlassCurves(DrawingContext ctx)
    {
        foreach (var (key, dots, placed) in GlassCurves())
        {
            if (!dots)
            {
                Draw(ctx, new Pen(Sel, 2.5), placed.Line());
                for (int i = 0; i < placed.Parts; i++)
                {
                    var handles = placed.Handles(i);
                    if (handles.Count > 0) Draw(ctx, new Pen(Sel, 1, DashStyle.Dash), [placed.At(i), .. handles, placed.At(i + 1)]);
                    foreach (var h in handles) ctx.DrawEllipse(Knob, new Pen(Sel, 2), ToScreen(h), 5, 5);
                    if (handles.Count != 1) EditHandles.Midpoint(ctx, ToScreen(placed.Middle(i)));
                }
            }
            for (int i = 0; i < placed.Curve.Points.Count; i++) EditHandles.Vertex(ctx, ToScreen(placed.At(i)), SelectedCurvePoint == (key, i));
        }
    }

    /// <summary>選んだ半透明な壁の、線の点・制御点・真ん中の印を押した</summary>
    bool PressGlassCurve(Point screen)
    {
        foreach (var (key, dots, placed) in GlassCurves())
        {
            for (int i = 0; i < placed.Curve.Points.Count; i++)
            {
                int point = i;
                if (Near(placed.At(i), screen)) { Pick(key, point); DragCurve(key, at => placed.Move(point, at)); return true; }
            }
            for (int i = 0; !dots && i < placed.Parts; i++)
            {
                int part = i;
                var handles = placed.Handles(i);
                for (int h = 0; h < handles.Count; h++)
                {
                    int handle = h;
                    if (Near(handles[h], screen)) { Pick(null, 0); DragCurve(key, at => placed.MoveHandle(part, handle, at)); return true; }
                }
                if (handles.Count == 1 || !Near(placed.Middle(i), screen)) continue;
                var split = new PlacedCurve(placed.Split(i), RunOf(SelectedGlass!.Value.Partition, SelectedGlass.Value.Index)!.Place, RunOf(SelectedGlass.Value.Partition, SelectedGlass.Value.Index)!.Local, Tolerance);
                DragCurve(key, at => split.Move(part + 1, at), () => SelectedCurvePoint = (key, part + 1));
                return true;
            }
        }
        return false;

        void Pick(string? key, int point)
        {
            SelectedCurvePoint = key == null ? null : (key, point);
            InvalidateVisual();
        }
    }

    void DragCurve(string key, Func<RoomPoint, DrawnCurve> moved, Action? shown = null)
    {
        var (partition, index, _) = SelectedGlass!.Value;
        drag = new DragAction { Label = UiText.T("curve.change"), Move = Snapped(at => SetCurve(partition, index, key, Value(moved(at))), () => new()), Shown = shown };
    }

    /// <summary>続いた半透明な壁の、線か点の値を変える</summary>
    internal static JsonObject SetCurve(int? partition, int index, string key, JsonNode? value) => OnPartition(Op("glass.values", ("index", index), ("values", Of((key, value)))), partition);

    /// <summary>選んだ線の点を消す操作。消せる点を選んでいなければ null</summary>
    JsonObject? RemoveCurvePoint() =>
        SelectedCurvePoint is var (key, point) && GlassCurves().FirstOrDefault(c => c.Key == key) is { Placed: { } placed } c && point < placed.Curve.Points.Count
            ? PlacedCurve.CanRemove(placed.Curve, c.Dots) ? SetCurve(SelectedGlass!.Value.Partition, SelectedGlass.Value.Index, key, Value(PlacedCurve.Without(placed.Curve, point))) : null : null;
}
