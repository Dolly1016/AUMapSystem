using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>主な画面のヒエラルキーの ＋ から開く、追加のウィンドウ。Op は、入力した物を追加する操作</summary>
public sealed record AddDialog(FormDialog Form, Func<JsonObject> Op)
{
    const double DefaultWidth = 6, DefaultDepth = 5, BackgroundSize = 4;

    /// <summary>建物: 建物名と、幅・奥行き。置く所は、追加するときに BuildingSpot で決める</summary>
    public static AddDialog Building(MapSession session, out RoomSizeView size)
    {
        string name = "";
        var view = size = new RoomSizeView(session, DefaultWidth, DefaultDepth);
        var form = new FormDialog(UiText.T("hierarchy.add.building"), UiText.T("add.ok"), () => view.RoomWidth == null || view.RoomDepth == null ? UiText.T("add.problem.size") : null) { Width = 640 };
        Focus(form.Text(UiText.T("add.building.name"), null, null, t => name = t.Trim()));
        view.Changed += form.Check;
        form.Add(new StackPanel
        {
            Margin = new Thickness(14, 0),
            Children = { new TextBlock { Text = UiText.T("add.building.size"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 6) }, view },
        });
        return new(form, () =>
        {
            var op = Ops.Op("building.add", ("size", new JsonArray(view.RoomWidth!.Value, view.RoomDepth!.Value)));
            if (name != "") op["name"] = name;
            return op;
        });
    }

    /// <summary>背景: 背景名と色。形は center を中心にした矩形（変えるのはメッシュエディタ）</summary>
    public static AddDialog Background(MapProject project, WorldPoint center)
    {
        bool Taken(string id) => project.Map.Backgrounds?.Any(b => Names.Same(b.Id, id)) == true;
        string id = Enumerable.Range(1, int.MaxValue).Select(i => $"background{i}").First(x => !Taken(x)), color = AssetThemes.CapColor(project);
        var form = new FormDialog(UiText.T("hierarchy.add.background"), UiText.T("add.ok"), () => id == "" ? "" : Taken(id) ? UiText.T("add.problem.backgroundTaken") : null);
        Focus(form.Text(UiText.T("add.background.name"), id, null, t => id = t.Trim()));
        form.Sheet.ColorField(UiText.T("add.background.color"), color, null, hex => color = hex, presets: InspectorPanel.Presets(project));
        double x = Half(center.X) - BackgroundSize / 2, y = Half(center.Y) - BackgroundSize / 2;
        return new(form, () => Ops.Op("background.add", ("set", Ops.Of(("id", id), ("color", color), ("shape", Ops.Of(("rect", new JsonArray(x, y, x + BackgroundSize, y + BackgroundSize))))))));
    }

    /// <summary>0.5 単位に合わせる</summary>
    internal static double Half(double v) => Math.Round(v * 2) / 2;

    static void Focus(TextBox box) => box.AttachedToVisualTree += (_, _) => box.Focus();
}
