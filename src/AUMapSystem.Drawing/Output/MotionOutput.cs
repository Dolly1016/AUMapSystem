using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>出力の objects[].motion（動く画像）。使う項目だけを書く。プラグインの MotionPlayer が同じ形を読む</summary>
static class MotionOutput
{
    static readonly (string Key, Func<MotionClock, MotionWave[]> Of)[] Channels = [("x", c => c.X), ("y", c => c.Y), ("lift", c => c.Lift), ("angle", c => c.Angle), ("scale", c => c.Scale), ("alpha", c => c.Alpha)];

    /// <param name="frames">コマの、出力のファイル名（コマが無ければ空）</param>
    /// <param name="depth">床の上の位置が変わったら、前後の順も変える（z が y で決まる物）</param>
    public static JsonObject Write(MotionClock c, IReadOnlyList<string> frames, bool depth)
    {
        var o = new JsonObject { ["seed"] = c.Seed };
        if (frames.Count > 0) (o["frames"], o["fps"]) = (new JsonArray(frames.Select(f => (JsonNode)f).ToArray()), c.Fps);
        if (c.WaitMax > 0) o["wait"] = new JsonArray(c.WaitMin, c.WaitMax);
        if (c.Hide) o["hide"] = true;
        if (c.Together) o["together"] = true;
        if (c.ScatterWidth > 0 || c.ScatterHeight > 0) o["scatter"] = new JsonArray(c.ScatterWidth, c.ScatterHeight);
        if (depth && (c.ScatterHeight > 0 || c.Y.Length > 0)) o["depth"] = true;
        foreach (var (key, of) in Channels)
            if (of(c) is { Length: > 0 } waves) o[key] = new JsonArray(waves.Select(w => (JsonNode)Wave(w)).ToArray());
        return o;
    }

    static JsonObject Wave(MotionWave w)
    {
        var o = new JsonObject { ["wave"] = w.Kind, ["period"] = w.Period };
        if (w.Phase != 0) o["phase"] = w.Phase;
        if (w.Turns != 0) o["turns"] = w.Turns;
        if (w.Kind == MotionWaves.Custom) (o["times"], o["values"]) = (new JsonArray(w.Times.Select(v => (JsonNode)v).ToArray()), new JsonArray(w.Values.Select(v => (JsonNode)v).ToArray()));
        else if (w.Kind != MotionWaves.Rotate) (o["from"], o["to"]) = (w.From, w.To);
        if (w.Smooth) o["smooth"] = true;
        return o;
    }

    public static MotionClock Read(JsonObject o)
    {
        double N(string key, int i) => o[key]?[i]?.GetValue<double>() ?? 0;
        MotionWave[] Waves(string key) => (o[key] as JsonArray ?? []).Select(w => new MotionWave
        {
            Kind = w!["wave"]!.GetValue<string>(), Period = w["period"]!.GetValue<double>(), Phase = w["phase"]?.GetValue<double>() ?? 0, Turns = w["turns"]?.GetValue<int>() ?? 0,
            From = w["from"]?.GetValue<double>() ?? 0, To = w["to"]?.GetValue<double>() ?? 0, Smooth = w["smooth"] != null,
            Times = Numbers(w["times"]), Values = Numbers(w["values"]),
        }).ToArray();
        static double[] Numbers(JsonNode? a) => (a as JsonArray)?.Select(v => v!.GetValue<double>()).ToArray() ?? [];
        return new()
        {
            Seed = o["seed"]!.GetValue<int>(), Frames = Math.Max(1, o["frames"]?.AsArray().Count ?? 1), Fps = o["fps"]?.GetValue<double>() ?? ObjectAnimation.DefaultFps,
            WaitMin = N("wait", 0), WaitMax = N("wait", 1), Hide = o["hide"] != null, Together = o["together"] != null, ScatterWidth = N("scatter", 0), ScatterHeight = N("scatter", 1),
            X = Waves("x"), Y = Waves("y"), Lift = Waves("lift"), Angle = Waves("angle"), Scale = Waves("scale"), Alpha = Waves("alpha"),
        };
    }
}
