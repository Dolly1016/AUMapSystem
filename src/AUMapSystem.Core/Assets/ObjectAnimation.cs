using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AUMapSystem.Core;

/// <summary>動きの項目に足す、周期関数 1 つ（計算は MotionWave）</summary>
public sealed record AnimationWave
{
    /// <summary>種類。sine = なめらかに往復、triangle = 一定速度で往復、step = 即時変化、rotate = 回転（角度だけ）、custom = 自由定義。書かなければ sine</summary>
    [Choices("sine", "triangle", "step", "rotate", "custom")]
    public string? Wave { get; init; }
    /// <summary>始まりの値（sine・triangle・step）</summary>
    public double? From { get; init; }
    /// <summary>半周期の後の値（sine・triangle・step）</summary>
    public double? To { get; init; }
    /// <summary>1 周期の秒数</summary>
    public double? Period { get; init; }
    /// <summary>始まりのずれ（周期に対する割合。0〜1）</summary>
    public double? Phase { get; init; }
    /// <summary>1 周期に回る数（整数。左回りが正）。角度だけ。rotate と、一回りして戻る custom で使う</summary>
    public int? Turns { get; init; }
    /// <summary>custom の点（[周期に対する割合, 値]。割合の小さい順）</summary>
    public List<List<double>>? Points { get; init; }
    /// <summary>custom の点を曲線でつなぐ。書かなければ直線</summary>
    public bool? Smooth { get; init; }

    [JsonIgnore] public string Kind => Wave ?? MotionWaves.Sine;
    /// <summary>値 1 と値 2 を使う種類</summary>
    [JsonIgnore] public bool Swings => Kind is MotionWaves.Sine or MotionWaves.Triangle or MotionWaves.Step;

    public bool Valid(AnimationChannel c)
    {
        bool In(double? v) => v >= c.Min && v <= c.Max;
        if (Period is not (> 0 and <= ObjectAnimation.MaxSeconds) || Phase is not (null or >= 0 and <= 1)) return false;
        if (Turns != null && (!c.Turns || Swings || Math.Abs(Turns.Value) > ObjectAnimation.MaxTurns)) return false;
        return Kind switch
        {
            MotionWaves.Rotate => c.Turns && Turns is not (null or 0),
            MotionWaves.Custom => Points is { Count: >= 2 and <= ObjectAnimation.MaxPoints } p && p.All(q => q is [>= 0 and <= 1, var v] && In(v)) && p.Zip(p.Skip(1)).All(q => q.First[0] <= q.Second[0]),
            MotionWaves.Sine or MotionWaves.Triangle or MotionWaves.Step => In(From) && In(To),
            _ => false,
        };
    }

    /// <summary>計算に使う形。mirror なら、値の符号と回る向きを逆にする（左右反転）</summary>
    public MotionWave Motion(bool mirror = false)
    {
        int sign = mirror ? -1 : 1;
        return new()
        {
            Kind = Kind, From = sign * (From ?? 0), To = sign * (To ?? 0), Period = Period ?? 1, Phase = Phase ?? 0, Turns = sign * (Turns ?? 0), Smooth = Smooth == true,
            Times = (Points ?? []).Select(p => p[0]).ToArray(), Values = (Points ?? []).Select(p => sign * p[1]).ToArray(),
        };
    }
}

/// <summary>波形を足し合わせて動かす項目</summary>
/// <param name="Min">波形 1 つの値の範囲</param>
/// <param name="Mirrors">左右反転で、向きが逆になる</param>
/// <param name="First">画面で足したときの、始めの波形</param>
public sealed record AnimationChannel(string Key, double Min, double Max, bool Mirrors, AnimationWave First, Func<ObjectAnimation, List<AnimationWave>?> Of)
{
    /// <summary>0 度と 360 度が同じになる（回り続けられる）</summary>
    public bool Turns => Key == "angle";
    /// <summary>床の上の位置を変える。近づいて使う物には使わない</summary>
    public bool Moves => Key is "x" or "y";

    static AnimationWave Wave(double from, double to, double period) => new() { Wave = MotionWaves.Sine, From = from, To = to, Period = period };
    public static readonly AnimationChannel[] All =
    [
        new("x", -100, 100, true, Wave(-0.5, 0.5, 4), a => a.X),
        new("y", -100, 100, false, Wave(-0.5, 0.5, 4), a => a.Y),
        new("lift", -20, 20, false, Wave(0, 0.1, 4), a => a.Lift),
        new("angle", -360, 360, true, Wave(-6, 6, 4), a => a.Angle),
        new("scale", -10, 10, false, Wave(0.9, 1.1, 4), a => a.Scale),
        new("alpha", -1, 1, false, Wave(0.4, 1, 2.5), a => a.Alpha),
    ];

    /// <summary>波形の値を合わせたときの、1 回りの秒数。周期の組み合わせで長くなりすぎるなら、いちばん長い周期の 4 倍まで</summary>
    public static double Loop(IEnumerable<AnimationWave> waves)
    {
        var periods = waves.Select(w => w.Period ?? 1).ToList();
        if (periods.Count == 0) return 1;
        double most = periods.Max();
        long all = 1;
        foreach (var p in periods)
        {
            long n = Math.Max(1, (long)Math.Round(p * 100)), a = all, b = n;
            while (b != 0) (a, b) = (b, a % b);
            all = all / a * n;
            if (all / 100.0 > most * 4) return most * 4;
        }
        return all / 100.0;
    }
}

/// <summary>
/// オブジェクトの動き。アセットの animation と、置いたオブジェクトの animation（書いた項目だけが、アセットの物を上書きする。コマは変えられない）。
/// コマ（frames）を順に見せることと、位置・角度・大きさ・不透明度に周期関数を足し合わせることを、組み合わせる
/// </summary>
public sealed record ObjectAnimation
{
    public const string Key = "animation";
    public const double DefaultFps = 24, MaxFps = 60, MaxSeconds = 600, MaxScatter = 100;
    public const int MaxTurns = 100, MaxPoints = 64, MaxWaves = 16;

    /// <summary>順に見せる画像（アセットの image と同じ大きさ）。アセットだけに書く</summary>
    public List<string>? Frames { get; init; }
    /// <summary>true なら動かさない（置いたオブジェクトで、アセットの動きを止める）</summary>
    public bool? Still { get; init; }
    /// <summary>1 秒のコマ数（既定 24、60 以下）</summary>
    public double? Fps { get; init; }
    /// <summary>1 回見せてから、次を始めるまでの秒数（最短, 最長）。書かなければ待たずに繰り返す</summary>
    public List<double>? Wait { get; init; }
    /// <summary>待っている間は隠す。書かなければ、最後のコマのまま</summary>
    public bool? Hide { get; init; }
    /// <summary>始まりをずらさず、そろえて動かす。書かなければ、置いた物ごとにずれる</summary>
    public bool? Together { get; init; }
    /// <summary>1 回ごとに位置を変える範囲（基準点を中心にした幅, 高さ）</summary>
    public List<double>? Scatter { get; init; }
    /// <summary>左右の位置のずれ。どの項目も、波形の値を足し合わせる。空の並びなら、アセットの動きを使わない</summary>
    public List<AnimationWave>? X { get; init; }
    /// <summary>上下の位置のずれ（プレイヤーとの前後の順も変える）</summary>
    public List<AnimationWave>? Y { get; init; }
    /// <summary>浮き上がり（前後の順は変えない）</summary>
    public List<AnimationWave>? Lift { get; init; }
    /// <summary>基準点を中心にした角度（度。左回りが正）</summary>
    public List<AnimationWave>? Angle { get; init; }
    /// <summary>基準点を中心にした大きさの倍率</summary>
    public List<AnimationWave>? Scale { get; init; }
    /// <summary>不透明度（足した値を 0〜1 に収める）</summary>
    public List<AnimationWave>? Alpha { get; init; }

    /// <summary>アセットに書いた動き。無い・読めなければ null</summary>
    public static ObjectAnimation? Of(JsonObject? def)
    {
        if (def?[Key] is not JsonObject o) return null;
        try { return ModelJson.Read<ObjectAnimation>(o.ToJsonString()); }
        catch (Exception e) when (e is JsonException or InvalidDataException) { return null; }
    }

    /// <summary>置いたオブジェクトの動き（アセットの物に、書いた項目を重ねる）。動かなければ null</summary>
    public static ObjectAnimation? Of(PlacedObject o, JsonObject def)
    {
        var usual = Of(def) ?? new();
        var own = o.Animation ?? new();
        bool used = o.Console != null || o.Device != null;   // 近づいて使う物は、床の上の位置を変えない
        static List<AnimationWave>? Waves(List<AnimationWave>? own, List<AnimationWave>? usual) => (own ?? usual) is { Count: > 0 } w ? w : null;
        // カメラの画像は、使われている間の点滅に使うので、コマで替えない
        var all = new ObjectAnimation
        {
            Frames = o.Device == Devices.Camera ? null : usual.Frames, Still = own.Still ?? usual.Still, Fps = own.Fps ?? usual.Fps, Wait = own.Wait ?? usual.Wait, Hide = own.Hide ?? usual.Hide,
            Together = own.Together ?? usual.Together ?? (o.Decontaminating == true ? true : null), Scatter = used ? null : own.Scatter ?? usual.Scatter,
            X = used ? null : Waves(own.X, usual.X), Y = used ? null : Waves(own.Y, usual.Y),
            Lift = Waves(own.Lift, usual.Lift), Angle = Waves(own.Angle, usual.Angle), Scale = Waves(own.Scale, usual.Scale), Alpha = Waves(own.Alpha, usual.Alpha),
        };
        return all.Still != true && all.Moves && !all.Invalid().Any() ? all : null;
    }

    [JsonIgnore] public bool Moves => Frames is { Count: > 1 } || Scatter != null || AnimationChannel.All.Any(c => c.Of(this) is { Count: > 0 });

    /// <summary>正しくない値（キーと値）。コマのファイルと大きさは、アセットの検査で見る</summary>
    public IEnumerable<(string Key, JsonNode? Value)> Invalid()
    {
        static JsonNode? Node<T>(T v) => JsonSerializer.SerializeToNode(v, ModelJson.Options);
        if (Fps is not (null or > 0 and <= MaxFps)) yield return ("fps", Fps);
        if (Wait is not (null or [>= 0 and <= MaxSeconds, >= 0 and <= MaxSeconds]) || Wait is [var least, var most] && least > most) yield return ("wait", Node(Wait));
        if (Scatter is not (null or [>= 0 and <= MaxScatter, >= 0 and <= MaxScatter])) yield return ("scatter", Node(Scatter));
        foreach (var c in AnimationChannel.All)
        {
            var waves = c.Of(this) ?? [];
            if (waves.Count > MaxWaves) yield return (c.Key, waves.Count);
            for (int i = 0; i < waves.Count; i++)
                if (!waves[i].Valid(c)) yield return ($"{c.Key}/{i}", Node(waves[i]));
        }
    }

    /// <summary>時刻から姿を決める物。置いた建物（屋外なら null）とオブジェクトの UID が同じなら、いつも同じ動き</summary>
    public MotionClock Clock(string? building, string id, bool flipX = false)
    {
        MotionWave[] Waves(string key) => AnimationChannel.All.Single(c => c.Key == key) is var c ? (c.Of(this) ?? []).Select(w => w.Motion(flipX && c.Mirrors)).ToArray() : [];
        return new()
        {
            Frames = Math.Max(1, Frames?.Count ?? 1), Fps = Fps ?? DefaultFps, WaitMin = Wait?[0] ?? 0, WaitMax = Wait?[1] ?? 0, Hide = Hide == true, Together = Together == true,
            ScatterWidth = Scatter?[0] ?? 0, ScatterHeight = Scatter?[1] ?? 0, Seed = MotionClock.SeedOf($"{building ?? "outdoor"}/{id}"),
            X = Waves("x"), Y = Waves("y"), Lift = Waves("lift"), Angle = Waves("angle"), Scale = Waves("scale"), Alpha = Waves("alpha"),
        };
    }
}
