using System;
using System.Collections.Generic;
using System.Linq;
using AUMapSystem.Core;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// 動く画像（部屋・屋外の出力の objects[].motion。AUMapSystem の MotionOutput）。
    /// 時刻から姿を決める計算は AUMapSystem の MotionClock をそのまま使う（エディタで見る動きと同じになる）。
    /// ゲームの部品（SpriteAnim・ChainBehaviour など）は、始まりが置いた物ごとの乱数で、前面マスクで分けた 2 枚の動きがずれるので使わない
    /// </summary>
    internal static class MotionPlayer
    {
        sealed class Item
        {
            internal Transform Target;
            internal SpriteRenderer Image;
            internal Sprite[] Frames;
            internal MotionClock Clock;
            internal Vector3 At, Size;
            /// <summary>出る位置が変わったら、z も y に合わせる</summary>
            internal bool Depth;
            internal int Shown = -2;
            /// <summary>動きの始まり（除染中だけ表示する物は、除染の始まり）</summary>
            internal double Start;
            /// <summary>カメラに合わせたずれ（無ければ null）</summary>
            internal ParallaxShift Parallax;
        }

        static readonly List<Item> _items = new();

        /// <summary>マップ生成の始めに呼ぶ</summary>
        internal static void Clear() => _items.Clear();

        /// <param name="frames">コマのスプライト（コマの無い動きなら空）</param>
        internal static void Add(GameObject go, SpriteRenderer image, Dictionary<string, object> m, Sprite[] frames, ParallaxShift parallax = null)
        {
            _items.Add(new Item
            {
                Parallax = parallax,
                Target = go.transform, Image = image, Frames = frames, At = go.transform.position, Size = go.transform.localScale, Depth = m.TryGetValue("depth", out var d) && d is true,
                Clock = new MotionClock
                {
                    Seed = (int)(double)m["seed"], Frames = Mathf.Max(1, frames.Length), Fps = m.TryGetValue("fps", out var fps) ? (double)fps : 24,
                    WaitMin = Number(m, "wait", 0), WaitMax = Number(m, "wait", 1), Hide = m.ContainsKey("hide"), Together = m.ContainsKey("together"),
                    ScatterWidth = Number(m, "scatter", 0), ScatterHeight = Number(m, "scatter", 1),
                    X = Waves(m, "x"), Y = Waves(m, "y"), Lift = Waves(m, "lift"), Angle = Waves(m, "angle"), Scale = Waves(m, "scale"), Alpha = Waves(m, "alpha"),
                },
            });
        }

        /// <summary>root の動く画像を、始めから動かす</summary>
        internal static void Restart(Transform root)
        {
            foreach (var x in _items) if (x.Target != null && x.Target.IsChildOf(root)) x.Start = Time.time;
        }

        static double Number(Dictionary<string, object> m, string key, int i) => m.TryGetValue(key, out var v) ? (double)((List<object>)v)[i] : 0;
        static double[] Numbers(Dictionary<string, object> m, string key) => m.TryGetValue(key, out var v) ? ((List<object>)v).Select(x => (double)x).ToArray() : Array.Empty<double>();
        static double Number(Dictionary<string, object> m, string key) => m.TryGetValue(key, out var v) ? (double)v : 0;
        static MotionWave[] Waves(Dictionary<string, object> m, string key) => !m.TryGetValue(key, out var list) ? Array.Empty<MotionWave>() : ((List<object>)list).Cast<Dictionary<string, object>>().Select(w => new MotionWave
        {
            Kind = (string)w["wave"], Period = Number(w, "period"), Phase = Number(w, "phase"), Turns = (int)Number(w, "turns"), From = Number(w, "from"), To = Number(w, "to"),
            Smooth = w.ContainsKey("smooth"), Times = Numbers(w, "times"), Values = Numbers(w, "values"),
        }).ToArray();

        internal static void Tick()
        {
            if (_items.Count == 0) return;
            double now = Time.time;
            Vector3 camera = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var x = _items[i];
                if (x.Target == null || x.Image == null) { _items.RemoveAt(i); continue; }   // マップが終わった
                var s = x.Clock.At(now - x.Start);
                if (s.Frame != x.Shown)
                {
                    x.Shown = s.Frame;
                    x.Image.enabled = s.Frame >= 0;
                    if (s.Frame >= 0 && s.Frame < x.Frames.Length) x.Image.sprite = x.Frames[s.Frame];
                }
                if (s.Frame < 0) continue;
                x.Target.position = new Vector3(x.At.x + (float)s.X, x.At.y + (float)(s.Y + s.Lift), x.At.z + (x.Depth ? (float)s.Y / 1000f : 0f));
                if (x.Parallax != null) x.Target.position += new Vector3((float)x.Parallax.X(camera.x), (float)x.Parallax.Y(camera.y), 0f);
                if (x.Clock.Angle.Length > 0) x.Target.localEulerAngles = new Vector3(0f, 0f, (float)(s.Angle % 360));
                if (x.Clock.Scale.Length > 0) x.Target.localScale = x.Size * (float)s.Scale;
                if (x.Clock.Alpha.Length > 0) { var c = x.Image.color; c.a = (float)s.Alpha; x.Image.color = c; }
            }
        }
    }
}
