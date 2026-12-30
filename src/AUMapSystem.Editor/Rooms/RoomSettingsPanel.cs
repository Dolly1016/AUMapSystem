using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;

namespace AUMapSystem.Editor;

/// <summary>
/// 選んだゲームの部屋の設定（部屋割りとミニマップのウィンドウの右）: 名前・種類・ドアサボタージュ・割り当てた領域・ミニマップでの位置。
/// places なら（ミニマップ）、位置を数で変えられる
/// </summary>
public sealed class RoomSettingsPanel : ScrollViewer
{
    /// <summary>ScrollViewer の見た目（テンプレート）を使う。継承した型は、そのままでは ScrollViewer のテンプレートが当たらず、スクロールしない</summary>
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    readonly PropertySheet sheet = new(110) { Margin = new Thickness(10, 8) };
    readonly RoomsEdit edit;
    readonly bool places;
    string? selected;

    /// <summary>「翻訳を編集」を押した（その部屋の種類）</summary>
    public event Action<string>? TranslationRequested;

    public RoomSettingsPanel(RoomsEdit edit, bool places)
    {
        (this.edit, this.places) = (edit, places);
        Content = sheet;
        Width = 320;
        Background = AppTheme.Panel;
        edit.Changed += Refresh;
        Refresh();
    }

    public void Show(string? room) { selected = room; Refresh(); }

    static string T(string key) => UiText.T(key);
    static string N(double v) => PropertySheet.N(v);
    MapDocument Map => edit.Project.Map;

    /// <summary>変える。断られたら、欄を今の値に戻す</summary>
    void Set(MapRoom r, string labelKey, string key, JsonNode? value) { if (!edit.SetRoom(T(labelKey), r.Id, (key, value))) Refresh(); }

    public void Refresh()
    {
        sheet.Clear();
        if (edit.Room(selected) is { } room) Show(room);
        else if (places)
        {
            sheet.Title(T("RoomSettingsPanel.Refresh.3"));
            sheet.Button(T("RoomSettingsPanel.Refresh.7"), edit.ResetPlaces, edit.HasPlaces);
        }
        else sheet.Title(T(selected == RoomListPanel.None ? "RoomSettingsPanel.Refresh.1" : "RoomSettingsPanel.Refresh.4"));
        sheet.Refocus();
    }

    void Show(MapRoom r)
    {
        sheet.EditableTitle(r.Name, r.Id, T("RoomSettingsPanel.Refresh.9"), null, n => Set(r, "RoomSettingsPanel.Refresh.10", "name", n));

        sheet.Section(T("RoomSettingsPanel.Refresh.11"));
        sheet.Row(T("RoomSettingsPanel.Refresh.12"), r.SystemType != null ? Named.SystemType(Map, r.SystemType) : T("RoomSettingsPanel.Refresh.13"));
        TypeFields(r);

        // ドアサボタージュで閉めたドアのタイプと封鎖時間（書かなければマップの設定）
        sheet.Section(T("inspector.doorSabotage"));
        sheet.Choice(T("door.opening"), DoorOpeningChoices.Items(UiText.T("door.opening.inherit.map", new { value = DoorOpeningChoices.Name(Map.DoorOpening ?? DoorOpenings.Usual) })),
            DoorOpeningChoices.Index(r.DoorOpening), i => Set(r, "door.opening.label", "doorOpening", DoorOpeningChoices.Value(i)));
        if ((r.DoorOpening ?? Map.DoorOpening ?? DoorOpenings.Usual) != DoorOpenings.Minigame)
            sheet.NumberField(T("door.closeSeconds"), r.DoorCloseSeconds, N(Map.DoorCloseSeconds ?? DoorOpenings.DefaultCloseSeconds),
                v => { if (DoorOpenings.ValidSeconds(v)) Set(r, "door.closeSeconds.label", "doorCloseSeconds", v); else Refresh(); });

        sheet.Section(T("RoomSettingsPanel.Refresh.30"));
        var areas = edit.AreasOf(r.Id).ToList();
        sheet.Row(T("RoomSettingsPanel.Refresh.31"), areas.Count == 0 ? T("RoomSettingsPanel.Refresh.32") : UiText.T("RoomSettingsPanel.Refresh.33", new { areasCount = areas.Count, area = N(areas.Sum(a => a.Shape.Area)) }));
        if (areas.Count == 0) return;
        sheet.Note(string.Join("、", areas.GroupBy(a => a.Building).Select(g => $"{Named.BuildingLabel(edit.Project, g.Key)} {g.Count()}")));

        sheet.Section(T("RoomSettingsPanel.Refresh.3"));
        if (places) { PlaceFields(r); return; }
        sheet.RowOrDefault(T("RoomSettingsPanel.Refresh.35"), r.Minimap?.LabelAt is { } label ? PropertySheet.P(label.X, label.Y) : null, T("RoomSettingsPanel.Refresh.36"));
        sheet.RowOrDefault(T("RoomSettingsPanel.Refresh.37"), r.Minimap?.CountAt is { } count ? PropertySheet.P(count.X, count.Y) : null, T("RoomSettingsPanel.Refresh.38"));
    }

    /// <summary>ミニマップでの部屋名・人数・ドアのボタンの位置（空にすると既定に戻る）</summary>
    void PlaceFields(MapRoom r)
    {
        var (written, now) = (r.Minimap, edit.PlacesOf(r)!.Value);
        void Place(string labelKey, params (string, WorldPoint?)[] places) { if (edit.Apply(T(labelKey), RoomsEdit.PlaceOp(r.Id, places)) == null) Refresh(); }
        void Fields(string xKey, string yKey, string labelKey, string place, WorldPoint? at, WorldPoint shown)
        {
            sheet.NumberField(T(xKey), at?.X, N(shown.X), v => Place(labelKey, (place, v is { } x ? new WorldPoint(x, shown.Y) : null)));
            sheet.NumberField(T(yKey), at?.Y, N(shown.Y), v => Place(labelKey, (place, v is { } y ? new WorldPoint(shown.X, y) : null)));
        }
        Fields("RoomSettingsPanel.Refresh.40", "RoomSettingsPanel.Refresh.42", "RoomSettingsPanel.Refresh.41", "labelAt", written?.LabelAt, now.Label);
        Fields("RoomSettingsPanel.Refresh.45", "RoomSettingsPanel.Refresh.47", "RoomSettingsPanel.Refresh.46", "countAt", written?.CountAt, now.Count);
        sheet.Buttons(
            (T("RoomSettingsPanel.Refresh.49"), () => Place("RoomSettingsPanel.Refresh.50", ("labelAt", null)), written?.LabelAt != null, null),
            (T("RoomSettingsPanel.Refresh.51"), () => Place("RoomSettingsPanel.Refresh.52", ("countAt", null)), written?.CountAt != null, null),
            (T("RoomSettingsPanel.Refresh.53"), () => Place("RoomSettingsPanel.Refresh.54", ("labelAt", null), ("countAt", null)), written?.LabelAt != null || written?.CountAt != null, null));
        if (!edit.HasDoorButton(r)) return;
        Fields("minimap.doorButton.x", "minimap.doorButton.y", "minimap.doorButton.label", "doorAt", written?.DoorAt, now.Door);
        sheet.Button(T("minimap.doorButton.reset"), () => Place("minimap.doorButton.reset", ("doorAt", null)), written?.DoorAt != null);
    }

    /// <summary>種類: このマップで追加した種類を先に、あとはゲームの種類。ほかの部屋が使っている種類は選べない（1 つの部屋にだけ使える）</summary>
    void TypeFields(MapRoom r)
    {
        var custom = edit.CustomTypes.Select(t => t.Name).ToList();
        var types = custom.Concat(GameTypes.SystemTypes.Except(custom).Order(StringComparer.OrdinalIgnoreCase)).ToList();
        var options = types.Select((t, i) =>
        {
            var name = Named.SystemType(Map, t);
            var other = edit.Rooms.FirstOrDefault(x => x.SystemType == t && !Names.Same(x.Id, r.Id));
            var sub = string.Concat(name != t ? t : "", i < custom.Count ? T("RoomSettingsPanel.Refresh.16") : "", other != null ? UiText.T("RoomSettingsPanel.Refresh.14", new { displayName = other.DisplayName }) : "");
            return new ChoiceItem(name, sub.Length > 0 ? sub : null, other == null);
        });
        sheet.Choice(T("RoomSettingsPanel.Refresh.17"), options.Prepend(new ChoiceItem(T("RoomSettingsPanel.Refresh.15"))).ToList(), r.SystemType == null ? 0 : types.IndexOf(r.SystemType) is >= 0 and var at ? at + 1 : -1,
            i => Set(r, "RoomSettingsPanel.Refresh.11", "systemType", i == 0 ? null : types[i - 1]),
            (T("RoomSettingsPanel.Refresh.18"), T("RoomSettingsPanel.Refresh.19"), () => edit.NewTypeFor(r)));

        if (r.SystemType is not { } type || !custom.Contains(type)) return;
        int users = edit.Rooms.Count(x => x.SystemType == type);
        sheet.Buttons((T("RoomSettingsPanel.Refresh.20"), () => TranslationRequested?.Invoke(type), true, null),
            (T("RoomSettingsPanel.Refresh.22"), () => edit.RemoveType(type), true, users > 1 ? UiText.T("RoomSettingsPanel.Refresh.23", new { users }) : T("RoomSettingsPanel.Refresh.24")));
        sheet.TextField(T("RoomSettingsPanel.Refresh.25"), type, null, t => { if (!edit.RenameType(type, t)) Refresh(); });
    }
}
