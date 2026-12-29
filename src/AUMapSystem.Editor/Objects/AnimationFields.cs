using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>
/// 動く画像の設定の欄。オブジェクトのアセットと、置いたオブジェクトで共通。
/// 置いたオブジェクトでは usual（アセットの動き）を薄く出し、書いた項目だけが上書きになる。変えたいときは set に、animation のキーと値を渡す
/// </summary>
public static class AnimationFields
{
    static string T(string key) => UiText.T(key);

    /// <param name="usual">アセットの動き（アセットの欄なら null）</param>
    /// <param name="scatter">床の上の位置を変えられるか（近づいて使う物は、場所を変えない）</param>
    /// <param name="clock">グラフに今の時刻を出すときの、動きの始まり</param>
    public static void Show(PropertySheet sheet, ObjectAnimation own, ObjectAnimation? usual, bool scatter, Action<string, JsonNode?> set, MotionClock? clock = null)
    {
        var b = usual ?? new();
        bool frames = (usual ?? own).Frames is { Count: > 1 };
        if (usual?.Moves == true) sheet.Check(T("animation.moves"), (own.Still ?? usual.Still) != true, null, v => set("still", v == (usual.Still != true) ? null : !v));
        if ((own.Still ?? b.Still) == true) return;

        string? Usual(double? v, double fallback) => PropertySheet.N(v ?? fallback);
        if (frames) sheet.NumberField(T("animation.fps"), own.Fps, Usual(b.Fps, ObjectAnimation.DefaultFps), v => set("fps", v));
        if (frames || (own.Scatter ?? b.Scatter) != null)
        {
            void Wait(double? least, double? most)
            {
                if (least == null && most == null) { set("wait", null); return; }
                double a = least ?? Math.Min((own.Wait ?? b.Wait)?[0] ?? 0, most!.Value), z = Math.Max(a, most ?? (own.Wait ?? b.Wait)?[1] ?? a);
                set("wait", usual?.Wait == null && z == 0 ? null : new JsonArray(a, z));
            }
            sheet.NumberField(T("animation.wait.least"), own.Wait?[0], Usual(b.Wait?[0], 0), v => Wait(v, v == null ? null : own.Wait?[1]));
            sheet.NumberField(T("animation.wait.most"), own.Wait?[1], Usual(b.Wait?[1], 0), v => Wait(v == null ? null : own.Wait?[0], v));
            if ((own.Wait ?? b.Wait)?[1] > 0) sheet.Check(T("animation.hide"), own.Hide ?? b.Hide ?? false, null, v => set("hide", v == (b.Hide ?? false) ? null : v));
        }
        if (scatter && frames)
        {
            void Scatter(double? w, double? h) => set("scatter", w == null && h == null || usual?.Scatter == null && w is null or 0 && h is null or 0 ? null : new JsonArray(w ?? b.Scatter?[0] ?? 0, h ?? b.Scatter?[1] ?? 0));
            sheet.NumberField(T("animation.scatter.width"), own.Scatter?[0], Usual(b.Scatter?[0], 0), v => Scatter(v, own.Scatter?[1]));
            sheet.NumberField(T("animation.scatter.height"), own.Scatter?[1], Usual(b.Scatter?[1], 0), v => Scatter(own.Scatter?[0], v));
        }
        foreach (var c in AnimationChannel.All.Where(c => scatter || !c.Moves)) Channel(sheet, c, c.Of(own), usual == null ? null : c.Of(usual) ?? [], clock, v => set(c.Key, v));
        if (own.Moves || b.Moves) sheet.Check(T("animation.together"), own.Together ?? b.Together ?? false, null, v => set("together", v == (b.Together ?? false) ? null : v));
    }

    /// <summary>項目 1 つ: 使うかの選択と、足し合わせたグラフと、波形ごとの欄</summary>
    /// <param name="usual">アセットの波形（アセットの欄なら null）</param>
    static void Channel(PropertySheet sheet, AnimationChannel c, List<AnimationWave>? own, List<AnimationWave>? usual, MotionClock? clock, Action<JsonNode?> set)
    {
        void Change(IEnumerable<AnimationWave> waves) => set(Ops.Value(waves.ToList()));
        var name = T("animation." + c.Key);
        var waves = own ?? usual ?? [];
        if (usual == null) sheet.Check(name, waves.Count > 0, null, v => { if (v) Change([c.First]); else set(null); });
        else sheet.Choice(name, [ChoiceItem.Default(UiText.T("asset.default", new { value = usual.Count == 0 ? T("object.shape.none") : UiText.T("animation.waves", new { n = usual.Count }) })), new(T("object.shape.custom")), new(T("object.shape.none"))],
            own == null ? 0 : own.Count > 0 ? 1 : 2, i => { if (i == 1) Change(usual.Count > 0 ? usual : [c.First]); else set(i == 0 ? null : new JsonArray()); });
        if (waves.Count == 0) return;
        sheet.Children.Add(new WaveGraph(waves, c, clock) { Tag = "graph/" + c.Key });
        if (usual != null && own == null) return;
        for (int i = 0; i < waves.Count; i++)
        {
            int at = i;
            Wave(sheet, c, waves[i], i + 1, waves.Count > 1, w => Change(w == null ? waves.Where((_, k) => k != at) : waves.Select((x, k) => k == at ? w : x)));
        }
        // 2 つ目からは、値を足す物なので、0 を中心に往復する形から始める
        double half = Math.Abs(c.First.To!.Value - c.First.From!.Value) / 4;
        sheet.Button(T("animation.wave.add"), () => Change([.. waves, c.First with { From = -half, To = half, Period = Math.Round(c.First.Period!.Value / 2, 2) }]), waves.Count < ObjectAnimation.MaxWaves);
    }

    static void Wave(PropertySheet sheet, AnimationChannel c, AnimationWave w, int number, bool removable, Action<AnimationWave?> set)
    {
        string[] kinds = MotionWaves.All.Where(k => k != MotionWaves.Rotate || c.Turns).ToArray();
        sheet.Choice(UiText.T("animation.wave", new { n = number }), kinds.Select(k => T("animation.wave." + k)).ToList(), Array.IndexOf(kinds, w.Kind), i => set(As(c, w, kinds[i])));
        // 書けない値は、欄を元の値に戻す
        void Put(AnimationWave next) => set(next.Valid(c) ? next : w);
        if (w.Swings)
        {
            sheet.NumberField(T("animation.wave.from"), w.From, null, v => Put(w with { From = v ?? 0 }));
            sheet.NumberField(T("animation.wave.to"), w.To, null, v => Put(w with { To = v ?? 0 }));
        }
        if (w.Kind == MotionWaves.Custom)
        {
            sheet.Children.Add(new WavePointsPlan(w, c, p => set(w with { Points = p })));
            sheet.Check(T("animation.wave.smooth"), w.Smooth == true, null, v => set(w with { Smooth = v ? true : null }));
        }
        if (c.Turns && !w.Swings) sheet.NumberField(T("animation.wave.turns"), w.Turns ?? 0, null, v => Put(w with { Turns = v is null or 0 && w.Kind == MotionWaves.Custom ? null : (int)Math.Round(v ?? 0) }));
        sheet.NumberField(T("animation.wave.period"), w.Period, null, v => Put(w with { Period = v }));
        sheet.SliderField(T("animation.wave.phase"), w.Phase ?? 0, 0, 1, 0.01, _ => { }, v => Put(w with { Phase = v == 0 ? null : v }));
        if (removable) sheet.Button(UiText.T("animation.wave.remove", new { n = number }), () => set(null));
    }

    /// <summary>種類を変えた波形（周期・始まり・両端の値は残す。自由定義は、今の形に近い点から始める）</summary>
    static AnimationWave As(AnimationChannel c, AnimationWave w, string kind)
    {
        var to = new AnimationWave { Wave = kind, Period = w.Period, Phase = w.Phase };
        double low = w.From ?? w.Points?.Min(p => p[1]) ?? c.First.From!.Value, high = w.To ?? w.Points?.Max(p => p[1]) ?? c.First.To!.Value;
        if (kind == MotionWaves.Rotate) return to with { Turns = w.Turns is null or 0 ? 1 : w.Turns };
        if (kind != MotionWaves.Custom) return to with { From = low, To = high };
        if (w.Kind == MotionWaves.Rotate) return to with { Points = [[0, 0], [0.5, Math.Clamp(180.0 * w.Turns!.Value, c.Min, c.Max)]], Turns = w.Turns };
        return to with { Points = w.Kind == MotionWaves.Step ? [[0, low], [0.5, low], [0.5, high], [1, high]] : [[0, low], [0.5, high]], Smooth = w.Kind == MotionWaves.Sine ? true : null };
    }
}
