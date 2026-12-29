using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace AUMapSystem.Editor;

/// <summary>
/// パターンのバリエーション。バリエーションが無ければ画像 1 枚。追加すると、今の画像は既定になる。
///   バリエーション  名前と値。Shadow・Alt と、同じアセットパックのほかのパターンのバリエーションは、選ぶだけで追加できる
///   画像の表        値の条件（- は、どの値でもよい）と画像。上から順に、条件を満たす最初の行を使う（つまみで並べ替える）。条件の無い行は既定で、いつも一番下
/// </summary>
public sealed partial class AssetSheet
{
    static List<T> Without<T>(List<T> list, int at) => list.Where((_, i) => i != at).ToList();
    static List<T> With<T>(List<T> list, int at, Func<T, T> change) => list.Select((x, i) => i == at ? change(x) : x).ToList();

    /// <summary>バリエーションと画像の表を、アセットのデータにする（使わなくなったキーは null）</summary>
    static (string Key, JsonNode? Value)[] Written(PatternDims.Definition d)
    {
        var o = new JsonObject();
        if (d.Dims.Count > 0) PatternDims.Write(o, d);
        else o["image"] = (d.Textures.FirstOrDefault(t => t.IsDefault) ?? d.Textures.FirstOrDefault())?.Image;   // 画像 1 枚に戻す
        return new[] { "image", "dimensions", "textures", "default" }.Select(k => (k, o[k]?.DeepClone())).ToArray();
    }

    void Variations(AssetEntry e, JsonObject def)
    {
        var read = PatternDims.Read(def);
        var now = read ?? new PatternDims.Definition([], [new PatternDims.Texture([], def["image"].Text())], null);
        var dims = now.Dims;
        void Change(PatternDims.Definition next) => Set(e, Written(next));

        sheet.Section(UiText.T("pattern.dims"));
        for (int i = 0; i < dims.Count; i++)
        {
            int at = i;
            var dim = dims[i];
            var remove = new Button { Content = UiText.T("image.remove"), Tag = $"removeDim/{dim.Name}" };
            remove.Click += (_, _) => Change(new(Without(dims, at), dims.Count == 1 ? now.Textures : Distinct(now.Textures.Select(t => t with { At = Without(t.At, at) })), now.Default == null ? null : Without(now.Default, at)));
            Control values = PatternDims.IsBuiltin(dim.Name) ? new TextBlock { Text = string.Join("・", dim.Values), VerticalAlignment = VerticalAlignment.Center, Foreground = AppTheme.Dim } : Values(at);
            sheet.Field(dim.Name, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { values, remove } });
        }
        var add = new Button { Content = UiText.T("pattern.addDim"), Tag = "addDim", Margin = new Thickness(0, 4) };
        add.Click += (_, _) => OpenDimensionMenu(add, dims, d => Change(new([.. dims, d], now.Textures.Select(t => t with { At = [.. t.At, null] }).ToList(), now.Default?.Append(d.Values[0]).ToList())));
        sheet.Children.Add(add);

        sheet.Section(UiText.T("pattern.textures"));
        if (dims.Count == 0) { ImageField(e, def, "AssetEditorWindow.Fill.4", "image"); return; }
        Table(e, now, Change);

        // 最初のバリエーションの最初の値の行（既定の行が無ければ、既定）
        var addRow = new Button { Content = UiText.T("pattern.addTexture"), Tag = "addTexture", Margin = new Thickness(0, 4) };
        addRow.Click += (_, _) =>
        {
            var condition = dims.Select((d, k) => k == 0 && now.Textures.Any(t => t.IsDefault) ? d.Values[0] : null).ToList();
            Change(now with { Textures = [.. now.Textures.Where(t => !t.IsDefault), new(condition, null), .. now.Textures.Where(t => t.IsDefault)] });
        };
        sheet.Children.Add(addRow);

        TextBox Values(int at)
        {
            var dim = dims[at];
            var box = new TextBox { Text = string.Join(", ", dim.Values), MinWidth = 220, Tag = $"dim/{dim.Name}" };
            void Commit()
            {
                var values = SplitValues(box.Text ?? "");
                if (values.Count == 0 || values.SequenceEqual(dim.Values)) return;
                bool Has(string? v) => values.Any(x => Names.Same(x, v ?? ""));
                Change(new(With(dims, at, d => d with { Values = values }),
                    Distinct(now.Textures.Select(t => t with { At = With(t.At, at, v => Has(v) ? v : null) })),   // 無くなった値の条件は外す
                    now.Default == null ? null : With(now.Default, at, v => Has(v) ? v : values[0])));
            }
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, k) => { if (k.Key == Key.Enter) { Commit(); k.Handled = true; } };
            return box;
        }
    }

    /// <summary>画像の表: 左から 画像・画像を変更・削除・バリエーションごとの値・（既定）。見出しの行にバリエーションの名前</summary>
    void Table(AssetEntry e, PatternDims.Definition now, Action<PatternDims.Definition> change)
    {
        var dims = now.Dims;
        Grid Row(string tag)
        {
            var g = new Grid { Tag = tag, Margin = new Thickness(0, 1) };
            foreach (var column in new[] { "img", "change", "remove" }.Concat(dims.Select((_, k) => $"dim{k}")).Append("default"))
                g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto) { SharedSizeGroup = column });
            return g;
        }
        static void Put(Grid g, Control c, int column)
        {
            c.Margin = new Thickness(0, 0, 8, 0);
            c.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(c, column);
            g.Children.Add(c);
        }
        var list = new ReorderPanel { Margin = new Thickness(0, 2) };
        var head = Row("textureHeader");
        for (int k = 0; k < dims.Count; k++) Put(head, new TextBlock { Text = dims[k].Name, Foreground = AppTheme.Dim, FontSize = 12 }, 3 + k);
        list.Add(head, movable: false);
        for (int i = 0; i < now.Textures.Count; i++)
        {
            int at = i;
            var t = now.Textures[i];
            var row = Row($"texture/{i}");
            var (thumb, pick, remove) = ImageParts(e, t.Image, $"textures/{i}", image => Written(now with { Textures = With(now.Textures, at, x => x with { Image = image }) }),
                () => change(now with { Textures = Without(now.Textures, at) }));
            Put(row, thumb, 0); Put(row, pick, 1); Put(row, remove, 2);
            for (int k = 0; k < dims.Count; k++)
            {
                int column = k;
                var box = new ComboBox { ItemsSource = dims[k].Values.Prepend(UiText.T("pattern.dontCare")).ToList(), SelectedIndex = t.At[k] == null ? 0 : 1 + dims[k].Values.FindIndex(v => Names.Same(v, t.At[column]!)), MinWidth = 110 };
                box.SelectionChanged += (_, _) =>
                {
                    if (box.SelectedIndex < 0) return;
                    var value = box.SelectedIndex == 0 ? null : dims[column].Values[box.SelectedIndex - 1];
                    change(now with { Textures = With(now.Textures, at, x => x with { At = With(x.At, column, _ => value) }) });
                };
                Put(row, box, 3 + k);
            }
            if (t.IsDefault) Put(row, new TextBlock { Text = UiText.T("pattern.default"), Foreground = AppTheme.Dim }, 3 + dims.Count);
            list.Add(row, movable: !t.IsDefault);
        }
        list.Moved += (from, before) =>
        {
            var next = now.Textures.ToList();
            next.RemoveAt(from);
            next.Insert(before > from ? before - 1 : before, now.Textures[from]);
            change(now with { Textures = next });
        };
        Textures = list;
        sheet.Children.Add(list);
    }

    /// <summary>同じ条件の行は、上の物だけを残す（下の物は使われないので）</summary>
    static List<PatternDims.Texture> Distinct(IEnumerable<PatternDims.Texture> textures) =>
        textures.DistinctBy(t => string.Join("|", t.At.Select(v => v == null ? "" : Names.Normalize(v)))).ToList();

    /// <summary>値の並び（「,」か「、」で区切る。空と重なりは除く）</summary>
    static List<string> SplitValues(string text) => text.Split(',', '、').Select(v => v.Trim()).Where(v => v.Length > 0).DistinctBy(Names.Normalize).ToList();

    /// <summary>バリエーションを追加するメニュー: Shadow・Alt、同じアセットパックのほかのパターンのバリエーション、名前を付けて追加</summary>
    void OpenDimensionMenu(Control anchor, List<PatternDims.Dim> have, Action<PatternDims.Dim> add)
    {
        var choices = PatternDims.Builtins.Select(b => new PatternDims.Dim(b.Name, [.. b.Values]))
            .Concat(edit.Entries.Where(e => e.Kind == AssetKind.Pattern).SelectMany(e => AssetCatalog.Dimensions(e.Def)).Where(d => d.Values.Count > 0).Select(d => new PatternDims.Dim(d.Dimension, d.Values)))
            .DistinctBy(d => Names.Normalize(d.Name)).Where(d => !have.Any(h => Names.Same(h.Name, d.Name))).ToList();
        var menu = new ContextMenu();
        foreach (var d in choices)
        {
            var item = new MenuItem { Header = $"{d.Name}（{string.Join("・", d.Values)}）", Tag = d.Name };
            item.Click += (_, _) => add(d);
            menu.Items.Add(item);
        }
        if (choices.Count > 0) menu.Items.Add(new Separator());
        var named = new MenuItem { Header = UiText.T("pattern.newDim"), Tag = "new" };
        named.Click += async (_, _) =>
        {
            string name = "", values = "";
            var form = new FormDialog(UiText.T("pattern.newDim"), UiText.T("add.ok"), () => string.IsNullOrWhiteSpace(name) || SplitValues(values).Count == 0 ? ""
                : have.Any(h => Names.Same(h.Name, name.Trim())) ? UiText.T("pattern.dimTaken") : null);
            var first = form.Text(UiText.T("pattern.dimName"), null, null, t => name = t);
            first.AttachedToVisualTree += (_, _) => first.Focus();
            form.Text(UiText.T("pattern.dimValues"), null, "Dry, Wet", t => values = t);
            if (await form.Ask(window)) add(new(name.Trim(), SplitValues(values)));
        };
        menu.Items.Add(named);
        DimensionMenu = menu;
        menu.Open(anchor);
    }
}
