using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// マップの音（目録の sounds）: 足音・環境音・サボタージュの警報・ベントの音・ドアの音。
    /// ゲームの音は、控えた船（VanillaShips）と一緒に読み込まれている AudioClip から、名前と長さで探す。取り込んだ音は、zip の WAV から作る。
    /// 鳴らすのは、ゲームの部品（FootstepWatcher・AmbientSoundPlayer・RaycastAmbientSoundPlayer）
    /// </summary>
    internal static class SoundLoader
    {
        /// <summary>同じ音とみなす、長さの差（秒）</summary>
        const float SameLength = 0.05f;

        static List<Dictionary<string, object>> _clips = new();
        static readonly Dictionary<int, AudioClip> _loaded = new();
        /// <summary>ゲームの音（名前ごと。同じ名前で長さの違う音がある）</summary>
        static ILookup<string, AudioClip> _game;

        static float F(object v) => (float)(double)v;
        static float F(Dictionary<string, object> d, string key, float other) => d.TryGetValue(key, out var v) && v is double x ? (float)x : other;
        static List<Dictionary<string, object>> List(Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v is List<object> l ? l.Cast<Dictionary<string, object>>().ToList() : new();

        /// <summary>使う音の表を覚える。ドアを置く（RoomLoader）より前に呼ぶ</summary>
        internal static void Prepare(Dictionary<string, object> sounds)
        {
            _loaded.Clear();
            _game = null;
            _clips = List(sounds, "clips");
        }

        /// <summary>d の key に書いた番号の音。書いていない・見つからなければ null</summary>
        internal static AudioClip Clip(Dictionary<string, object> d, string key) => d != null && d.TryGetValue(key, out var v) && v is double n ? Clip((int)n) : null;

        static AudioClip[] Clips(object list) => ((List<object>)list).Select(n => Clip((int)(double)n)).Where(c => c != null).ToArray();

        static AudioClip Clip(int i)
        {
            if (i < 0 || i >= _clips.Count) return null;
            if (_loaded.TryGetValue(i, out var known)) return known;
            AudioClip clip = null;
            try { clip = _clips[i].TryGetValue("game", out var g) ? Game((Dictionary<string, object>)g) : Wav((string)_clips[i]["name"], MapFiles.ReadBytes((string)_clips[i]["file"])); }
            catch (Exception e) { Log.LogError($"sounds: {_clips[i]["name"]}: {e.Message}"); }
            if (clip == null) Log.LogWarning($"sounds: 音「{_clips[i]["name"]}」がありません");
            return _loaded[i] = clip;
        }

        static AudioClip Game(Dictionary<string, object> g)
        {
            _game ??= Resources.FindObjectsOfTypeAll(Il2CppType.Of<AudioClip>()).Select(o => o.Cast<AudioClip>()).ToLookup(c => c.name);
            float length = F(g["length"]);
            return _game[(string)g["clip"]].FirstOrDefault(c => Mathf.Abs(c.length - length) < SameLength);
        }

        /// <summary>16 ビットの WAV（ツールの出力。見出しは 44 バイト）</summary>
        static AudioClip Wav(string name, byte[] b)
        {
            int channels = BitConverter.ToInt16(b, 22), rate = BitConverter.ToInt32(b, 24);
            var samples = new float[(b.Length - 44) / 2];
            for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(b, 44 + i * 2) / 32768f;
            var clip = AudioClip.Create(name, samples.Length / channels, channels, rate, false);
            clip.SetData(new Il2CppStructArray<float>(samples), 0);
            clip.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return clip;
        }

        /// <summary>VentLoader（ベントの音をタイプに揃える）より後に呼ぶ</summary>
        internal static void Apply(ShipStatus ship, Transform map, Dictionary<string, object> sounds)
        {
            if (sounds == null) return;
            var holder = new GameObject("AUMapRuntime_Sounds").transform;
            holder.SetParent(map, false);

            if (Clip(sounds, "alarm") is { } alarm) ship.SabotageSound = alarm;
            if (Clip(sounds, "ventEnter") is { } enter) ship.VentEnterSound = enter;
            if (Clip(sounds, "ventExit") is { } exit) ship.VentExitSound = exit;
            if (sounds.TryGetValue("ventMove", out var move) && Clips(move) is { Length: > 0 } moves) ship.VentMoveSounds = new Il2CppReferenceArray<AudioClip>(moves);

            // 土台の船（Skeld）の環境音は、船そのものに付いている
            if (sounds.ContainsKey("replaceBase"))
                foreach (var p in ship.GetComponents<AmbientSoundPlayer>()) { p.enabled = false; UnityEngine.Object.Destroy(p); }

            int steps = Footsteps(ship, holder, List(sounds, "footsteps")), ambients = 0;
            foreach (var a in List(sounds, "ambients")) if (Ambient(holder, a, ambients)) ambients++;
            Log.LogInfo($"sounds: clips={_loaded.Count(c => c.Value != null)}/{_clips.Count} footsteps={steps} ambients={ambients} replaceBase={sounds.ContainsKey("replaceBase")}");
        }

        static int Footsteps(ShipStatus ship, Transform holder, List<Dictionary<string, object>> items)
        {
            var watchers = new List<FootstepWatcher>();
            foreach (var s in items)
            {
                var clips = Clips(s["clips"]);
                if (clips.Length == 0) continue;
                var go = New(holder, $"Footstep_{watchers.Count}_{s["name"]}");
                var group = ScriptableObject.CreateInstance<SoundGroup>();
                group.Clips = new Il2CppReferenceArray<AudioClip>(clips);
                group.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                var w = go.AddComponent<FootstepWatcher>();
                w.priority = (int)(double)s["priority"];
                w.Area = Area(go, s["area"]);
                w.Sounds = group;
                watchers.Add(w);
            }
            // ShipStatus.Awake と同じ並び（優先する物が先）。土台の船の部屋は止めてあるので、入れ替えてよい
            ship.AllStepWatchers = new Il2CppReferenceArray<IStepWatcher>(watchers.OrderByDescending(w => w.priority).Select(w => w.Cast<IStepWatcher>()).ToArray());
            return watchers.Count;
        }

        static bool Ambient(Transform holder, Dictionary<string, object> a, int number)
        {
            if (Clip(a, "clip") is not { } clip) return false;
            var go = New(holder, $"Ambient_{number}_{a["name"]}");   // ゲームは名前で音を見分けるので、番号で変える
            if (a.TryGetValue("at", out var at) && at is List<object> p) go.transform.position = new Vector3(F(p[0]), F(p[1]), 0f);
            float volume = F(a, "volume", 1f), distance = F(a, "distance", -1f);
            if (a.ContainsKey("walls"))
            {
                var r = go.AddComponent<RaycastAmbientSoundPlayer>();
                r.AmbientSound = clip;
                r.AmbientVolume = volume;
                r.AmbientMaxDist = distance;
                r.HitModifier = F(a, "walls", 0.25f);
                r.ShouldVibrate = false;
                return true;
            }
            var player = go.AddComponent<AmbientSoundPlayer>();
            player.AmbientSound = clip;
            player.MaxVolume = volume;
            player.DistanceFallOff = distance;
            player.FallOffRate = F(a, "fade", 1f);
            player.useMuffled = a.ContainsKey("muffled");
            player.HitAreas = a.TryGetValue("area", out var area) ? new Il2CppReferenceArray<Collider2D>(new Collider2D[] { Area(go, area) }) : new Il2CppReferenceArray<Collider2D>(0);
            return true;
        }

        static GameObject New(Transform holder, string name)
        {
            // 何にも当たらないレイヤーに置く（視線や移動の邪魔をしない）
            var go = new GameObject(name) { layer = LayerMask.NameToLayer("Ignore Raycast") };
            go.transform.SetParent(holder, false);
            return go;
        }

        /// <summary>輪の並びの範囲。中に入っている輪は穴になる（PolygonCollider2D の決まり）</summary>
        static Collider2D Area(GameObject go, object rings)
        {
            var list = (List<object>)rings;
            var c = go.AddComponent<PolygonCollider2D>();
            c.isTrigger = true;
            c.pathCount = list.Count;
            var at = (Vector2)go.transform.position;
            for (int i = 0; i < list.Count; i++)
                c.SetPath(i, ((List<object>)list[i]).Cast<List<object>>().Select(p => new Vector2(F(p[0]), F(p[1])) - at).ToArray());
            return c;
        }
    }
}
