using System.Text;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Jint;
using Jint.Native;
using Jint.Runtime;

namespace AUMapSystem.Drawing;

/// <summary>
/// 描くスクリプト（JavaScript。アセットの script が、パックの scripts/ のファイルを指す）。ファイルの中の draw(g, input) を呼ぶ。
///   g      描く道具（ScriptCanvas）
///   assets マップのほかのアセット（画像とパターン。g.image・g.texture・g.pattern で使う）
///   input  描く所の作り（長さ・高さ・端・角・開口など。用途ごと）と、values（スクリプトのプロパティの値。ScriptProperties）、line（マップの縁の色と太さ）
/// 動かせる範囲の決まりは ScriptEngine
/// </summary>
public sealed class DrawingScript(AssetPack pack, JsonObject def, string name)
{
    public string Name { get; } = name;
    public string File => def["script"]!.GetValue<string>();
    string? source;

    public static DrawingScript? Of(AssetPack pack, JsonObject def, string name) => def["script"] is JsonValue v && v.TryGetValue<string>(out _) ? new(pack, def, name) : null;

    /// <param name="input">input に入れる物（数・文字列・真偽・ScriptPath・ScriptLine・それらの配列と、名前の付いた組）</param>
    internal Rgba8Image Draw(double x0, double y0, double x1, double y1, double scale, IReadOnlyDictionary<string, object?> input, IReadOnlyDictionary<string, JsonNode?>? values, string lineColor, double lineWidth,
        ScriptAssets? assets = null, Action<ScriptCanvas>? ready = null, CurveBoard? curves = null)
    {
        lineColor = ScriptProperties.LineColor(def) ?? lineColor;
        source ??= pack.Read(File) is { } bytes ? Encoding.UTF8.GetString(bytes) : throw new DiagnosticException(DiagnosticCode.AssetImageMissing, new { pack = pack.Id, image = File });
        using var g = new ScriptCanvas(x0, y0, x1, y1, scale, file => assets?.Read(pack, file) ?? pack.Read(file), lineColor, lineWidth, assets == null ? null : (reference, length, height, s) => assets.Pattern(reference, pack, length, height, s, lineColor, lineWidth));
        ready?.Invoke(g);
        try
        {
            var engine = ScriptEngine.Run(source, File);
            var all = new Dictionary<string, object?>(input) { ["line"] = new Dictionary<string, object?> { ["color"] = lineColor, ["width"] = lineWidth } };
            var js = (Jint.Native.Object.ObjectInstance)Js(engine, all);
            var properties = ScriptProperties.Read(engine);
            var merged = properties.Merge(def["values"] as JsonObject, values == null ? null : new JsonObject(values.Select(x => KeyValuePair.Create(x.Key, x.Value?.DeepClone()))));
            var given = (Jint.Native.Object.ObjectInstance)new Jint.Native.Json.JsonParser(engine).Parse(merged.ToJsonString());
            // 使う所に描いた線と点は、描く板の座標にして渡す
            curves ??= CurveBoard.Of(x0, y0, x1, y1);
            foreach (var p in properties.Items ?? [])
                if (p.Type == ScriptPropertyType.Curve) given.Set(p.Key, Js(engine, ScriptCurve.Of(merged[p.Key], curves)));
                else if (p.Type == ScriptPropertyType.Points) given.Set(p.Key, Js(engine, ScriptCurve.Spots(merged[p.Key], curves)));
            js.Set("values", given);
            engine.Invoke("draw", JsValue.FromObject(engine, g), js);
            return g.Image();
        }
        catch (Exception e) when (ScriptEngine.IsScriptError(e))
        {
            throw Failed(e.Message, e switch { JavaScriptException js => js.Location.Start.Line, Acornima.ParseErrorException p => p.LineNumber, _ => null });
        }
    }

    DiagnosticException Failed(string error, int? line) => new(DiagnosticCode.ScriptFailed, new { asset = Name, script = File + (line is > 0 ? $":{line}" : ""), error });

    static JsValue Js(Engine e, object? v) => v switch
    {
        IReadOnlyDictionary<string, object?> d => Object(e, d),
        string or null or double or int or bool => JsValue.FromObject(e, v),
        System.Collections.IEnumerable list => new JsArray(e, list.Cast<object?>().Select(x => Js(e, x)).ToArray()),
        _ => JsValue.FromObject(e, v),
    };

    static JsValue Object(Engine e, IReadOnlyDictionary<string, object?> d)
    {
        var o = new JsObject(e);
        foreach (var (k, v) in d) o.Set(k, Js(e, v));
        return o;
    }
}
