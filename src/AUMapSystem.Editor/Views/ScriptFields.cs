using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>スクリプトのプロパティの欄（アセットのウィンドウと、柵・床の縁を使う所で共通）。欄の種類・名前・範囲は、スクリプトの宣言（ScriptProperties）で決まる</summary>
public static class ScriptFields
{
    /// <param name="value">今の値（書いていなければ null）</param>
    /// <param name="usual">書いていないときに使われる値</param>
    /// <param name="commit">値を変える（null は、書いていない状態に戻す）</param>
    /// <param name="aspect">描く所の、高さに対する幅の割合（線と点の図の形）</param>
    /// <param name="asset">画像・パターンのプロパティの欄（プロパティ・今の値・書いていないときの表示から）</param>
    public static void Add(PropertySheet sheet, ScriptProperties properties, Func<string, JsonNode?> value, Func<string, JsonNode?> usual, Action<string, JsonNode?> commit, Action<ScriptProperty, string?, string> asset, double aspect = 1)
    {
        if (properties.Items is not { Count: > 0 } items) return;
        sheet.Section(UiText.T("asset.properties"));
        foreach (var p in items)
        {
            JsonNode? now = value(p.Key), rest = usual(p.Key);
            string Usual(string? text) => UiText.T("property.default", new { value = text ?? UiText.T("property.auto") });
            switch (p.Type)
            {
                case ScriptPropertyType.Number:
                    sheet.NumberField(p.Label, now.Number(), Usual(rest.Number() is { } n ? PropertySheet.N(n) : null), v => commit(p.Key, v));
                    break;
                case ScriptPropertyType.Color:
                    var (text, fallback) = (now.Text(), rest.Text());
                    // 色を選ぶ所では透明度を変えられないので、今の透明度を残す
                    string Alpha() => (text ?? fallback) is { Length: 9 } s ? s[7..] : "";
                    sheet.ColorField(p.Label, text, fallback, c => commit(p.Key, c + Alpha()), empty: UiText.T("property.auto"), reset: text == null ? null : () => commit(p.Key, null));
                    break;
                case ScriptPropertyType.Choice:
                    Choice(p, now, rest, p.Options.Select(o => ((JsonNode)o.Value, o.Label)).ToList());
                    break;
                case ScriptPropertyType.Image or ScriptPropertyType.Pattern:
                    asset(p, now.Text(), Usual(rest.Text() ?? (p.Type == ScriptPropertyType.Pattern ? UiText.T("property.pattern.wall") : UiText.T("property.none"))));
                    break;
                case ScriptPropertyType.Curve or ScriptPropertyType.Points:
                    Curve(p, now, rest);
                    break;
                default:
                    Choice(p, now, rest, [(true, UiText.T("property.on")), (false, UiText.T("property.off"))]);
                    break;
            }

            void Curve(ScriptProperty p, JsonNode? now, JsonNode? rest)
            {
                bool dots = p.Type == ScriptPropertyType.Points;
                string Name(DrawnCurve? c) => c is not { Points.Count: > 0 } ? UiText.T("property.none") : dots ? UiText.T("curve.points", new { count = c.Points.Count }) : UiText.T(c.Closed == true ? "curve.closed" : "curve.open");
                var (own, shared) = (DrawnCurve.Read(now, dots), DrawnCurve.Read(rest, dots));
                var shown = own ?? shared;
                void Write(DrawnCurve c) => commit(p.Key, Ops.Value(c));
                if (!dots)
                    sheet.Choice(p.Label, [ChoiceItem.Default(Usual(Name(shared))), new(Name(null)), new(UiText.T("curve.open")), new(UiText.T("curve.closed"))],
                        own == null ? 0 : own.Points.Count == 0 ? 1 : own.Closed == true ? 3 : 2, i =>
                        {
                            if (i == 0) commit(p.Key, null);
                            else if (i == 1) commit(p.Key, DrawnCurve.None);
                            // 描いてある線は、開くか閉じるかだけを変える
                            else Write(shown is { Points.Count: > 2 } c ? c with { Closed = i == 3 ? true : null, Points = c.Points.Select((q, k) => i == 2 && k == c.Points.Count - 1 ? q with { Curve = null } : q).ToList() } : DrawnCurve.Usual(i == 3));
                        });
                else
                    sheet.Row(p.Label, own == null ? Usual(Name(shared)) : Name(own));
                if (dots || shown is { Points.Count: > 1 }) sheet.Children.Add(new CurvePlan(shown ?? new(), dots, aspect, Write));
                if (dots && own != null) sheet.Button(UiText.T("curve.reset"), () => commit(p.Key, null));
            }

            void Choice(ScriptProperty p, JsonNode? now, JsonNode? rest, List<(JsonNode Value, string Label)> options)
            {
                int At(JsonNode? v) => options.FindIndex(o => JsonNode.DeepEquals(o.Value, v));
                sheet.Choice(p.Label, [ChoiceItem.Default(Usual(At(rest) is >= 0 and var k ? options[k].Label : null)), .. options.Select(o => new ChoiceItem(o.Label))],
                    now == null ? 0 : At(now) is >= 0 and var i ? i + 1 : -1, i => commit(p.Key, i == 0 ? null : options[i - 1].Value.DeepClone()));
            }
        }
    }

    /// <summary>アセットを使う所での、プロパティの欄。使う所が 2 つ以上なら、値が同じ物だけを出す</summary>
    /// <param name="type">使っているアセット（"パック/UID"）</param>
    /// <param name="values">使う所ごとの、書いてある値</param>
    /// <param name="commit">変えた値だけを渡す（null は、書いていない状態に戻す）</param>
    public static void Used(PropertySheet sheet, MapProject project, string section, string type, IEnumerable<Dictionary<string, JsonNode?>?> values, Action<JsonObject> commit, double aspect = 1)
    {
        if (project.Asset(section, type) is not { } asset) return;
        var properties = ScriptProperties.Of(asset.Pack, section, asset.Item.Def);
        var usual = properties.Merge(asset.Item.Def["values"] as JsonObject);
        var all = values.ToList();
        JsonNode? Same(string key) => all.Select(v => v?.GetValueOrDefault(key)).ToList() is var nodes && nodes.All(n => JsonNode.DeepEquals(n, nodes[0])) ? nodes[0] : null;
        Add(sheet, properties, Same, k => usual[k], (key, value) => commit(Ops.Of((key, value))), (p, now, text) =>
        {
            void Write(string? v) => commit(Ops.Of((p.Key, v)));
            if (p.Type == ScriptPropertyType.Pattern) { sheet.AssetField(p.Label, now, text, AssetPurpose.InnerWallPattern, project, Write); return; }
            // 画像は、アセットのパックの物と、マップに取り込んだ物（local/…）から選ぶ
            var local = project.Packs.FirstOrDefault(k => Names.Same(k.Id, "local"));
            var images = asset.Pack.Images.Concat(local == null || ReferenceEquals(local, asset.Pack) ? [] : local.Images.Select(i => $"local/{i}")).ToList();
            sheet.Choice(p.Label, [ChoiceItem.Default(text), .. images.Select(i => new ChoiceItem(i))], now == null ? 0 : images.IndexOf(now) is >= 0 and var at ? at + 1 : -1, i => Write(i == 0 ? null : images[i - 1]));
        }, aspect);
    }

}
