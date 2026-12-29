using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// マップのサボタージュ（目録の sabotages）。
    ///   仕組み    ShipStatus.Systems は OnEnable で作られるので、その後に、マップのサボタージュの仕組みを足す・替える
    ///             （制限時間と、コミュの復旧方法で型が変わる）。サボタージュ全体の仕組み（SabotageSystemType）は、最後に作り直す
    ///   タスク    復旧のタスクを、もとの船の SpecialTasks から名前で探して複製し、自分の SpecialTasks にする
    ///   ボタン    ミニマップのボタン（MinimapLoader.ApplySabotageButtons）
    /// </summary>
    internal static class SabotageLoader
    {
        internal sealed class Entry
        {
            internal string Kind, Map, Task, Fix;
            internal int MapId, Consoles;
            internal float Seconds;
            internal SystemTypes System;
            /// <summary>リアクター・耐震装置の、今の仕組み</summary>
            internal ReactorSystemType Reactor;
        }

        const float HeliSeconds = 90f;   // HeliSabotageSystem.CharlesDuration
        internal static readonly List<Entry> Loaded = new();
        static HeliSabotageSystem _heli;

        /// <summary>復旧のタスクを作る（コンソールを置き終わってから）</summary>
        internal static void Apply(ShipStatus ship, List<object> sabotages)
        {
            Loaded.Clear();
            _heli = null;
            var holder = new GameObject("AUMapRuntime_Sabotages");
            holder.transform.SetParent(ship.transform, false);
            holder.SetActive(false);
            var tasks = new List<PlayerTask>();
            foreach (Dictionary<string, object> s in sabotages ?? new List<object>())
            {
                var e = new Entry
                {
                    Kind = (string)s["kind"], Map = (string)s["map"], MapId = (int)(double)s["mapId"], Task = (string)s["task"], Fix = (string)s["fix"], Consoles = (int)(double)s["consoles"],
                    Seconds = s["seconds"] is double sec ? (float)sec : 0f,
                };
                if (!Enum.TryParse((string)s["system"], out e.System)) { Log.LogError($"sabotage: {e.Kind}: 仕組み {s["system"]} がありません"); continue; }
                var src = VanillaShips.Get(e.MapId);
                var prefab = src == null ? null : src.SpecialTasks.FirstOrDefault(t => t != null && t.name == e.Task);
                if (prefab == null) { Log.LogError($"sabotage: {e.Kind}: {e.Map} に {e.Task} がありません"); continue; }
                var task = UnityEngine.Object.Instantiate(prefab, holder.transform);
                task.name = prefab.name;
                Arrows(task.TryCast<SabotageTask>(), e.Consoles);
                if (MinigameLoader.Create(holder.transform, s.TryGetValue("minigame", out var g) ? g as Dictionary<string, object> : null, e.Kind) is { } game) task.MinigamePrefab = game;
                if (e.Kind == "heli") _heli = Heli(ship, src);
                tasks.Add(task);
                Loaded.Add(e);
            }
            ship.SpecialTasks = new Il2CppReferenceArray<PlayerTask>(tasks.ToArray());
            Log.LogInfo($"sabotages: {string.Join(", ", Loaded.Select(e => $"{e.Kind}({e.Fix}, consoles={e.Consoles}, {e.Seconds}s)"))}");
        }

        /// <summary>矢印はコンソールの番号で引くので、コンソールより少なければ複製して足す</summary>
        static void Arrows(SabotageTask task, int consoles)
        {
            if (task == null || task.Arrows == null || task.Arrows.Length == 0 || task.Arrows.Length >= consoles) return;
            var list = task.Arrows.ToList();
            while (list.Count < consoles)
            {
                var first = list[0];
                var a = UnityEngine.Object.Instantiate(first, first.transform.parent);
                a.name = first.name + "_" + list.Count;
                a.gameObject.SetActive(false);
                list.Add(a);
            }
            task.Arrows = new Il2CppReferenceArray<ArrowBehaviour>(list.ToArray());
        }

        /// <summary>ヘリの仕組みは部品なので、船の下に作る。窓の外のヘリの画像は、Airship の景色の一部なので出さない</summary>
        static HeliSabotageSystem Heli(ShipStatus ship, ShipStatus src)
        {
            var from = src.GetComponentInChildren<HeliSabotageSystem>(true);
            if (from == null) { Log.LogError("sabotage: Airship に HeliSabotageSystem がありません"); return null; }
            var go = new GameObject("AUMapRuntime_Heli");
            go.transform.SetParent(ship.transform, false);
            var picture = new GameObject("Helicopter");
            picture.transform.SetParent(go.transform, false);
            var heli = go.AddComponent<HeliSabotageSystem>();
            heli.Helicopter = picture.AddComponent<SpriteRenderer>();
            heli.ScaleCurve = from.ScaleCurve;
            return heli;
        }

        [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.OnEnable))]
        static class SystemsPatch
        {
            [HarmonyPriority(Priority.Low)]   // ドアの仕組み（DoorSabotage）を替えた後
            static void Postfix(ShipStatus __instance)
            {
                if (!MapRegistry.IsActive || __instance != ShipBuilder.Current || __instance.Systems == null) return;
                var systems = __instance.Systems;
                foreach (var e in Loaded)
                {
                    e.Reactor = e.Kind is "reactor" or "seismic" ? new ReactorSystemType(e.Seconds, e.System) : null;
                    ISystemType made = e.Reactor?.Cast<ISystemType>() ?? e.Kind switch
                    {
                        "oxygen" => new LifeSuppSystemType(e.Seconds).Cast<ISystemType>(),
                        "lights" => new SwitchSystem().Cast<ISystemType>(),
                        "comms" => e.Fix == "code" ? new HqHudSystemType().Cast<ISystemType>() : new HudOverrideSystemType().Cast<ISystemType>(),
                        "heli" => _heli?.Cast<ISystemType>(),
                        _ => null,
                    };
                    if (made != null) systems[e.System] = made;
                }
                if (!systems.ContainsKey(SystemTypes.Ventilation)) systems[SystemTypes.Ventilation] = new VentilationSystem().Cast<ISystemType>();
                var specials = new List<IActivatable>();
                foreach (var kv in systems)
                    if (kv.Key != SystemTypes.Sabotage && kv.Value.TryCast<IActivatable>() is { } a) specials.Add(a);
                systems[SystemTypes.Sabotage] = new SabotageSystemType(new Il2CppReferenceArray<IActivatable>(specials.ToArray())).Cast<ISystemType>();
                Log.LogInfo($"sabotages: systems={Loaded.Count} activatable={specials.Count}");
            }
        }

        /// <summary>
        /// 赤い点滅と警報。リアクターの仕組みは、起きていない間いつも点滅を止めるので、2 つ以上あると、起きている方の点滅も止まる。
        /// どれかが起きている間は止めさせない
        /// </summary>
        [HarmonyPatch(typeof(HudManager), nameof(HudManager.StopReactorFlash))]
        static class StopFlashPatch
        {
            static bool Prefix() => !MapRegistry.IsActive || MeetingHud.Instance || !(Loaded.Any(e => e.Reactor != null && e.Reactor.IsActive) || _heli != null && _heli.IsActive);
        }

        /// <summary>会議が始まったときなどに、命に関わるサボタージュを止める。土台の船はヘリを知らない</summary>
        [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.RepairCriticalSabotages))]
        static class RepairPatch
        {
            static void Postfix(ShipStatus __instance)
            {
                if (_heli != null && __instance == ShipBuilder.Current) _heli.ClearSabotage();
            }
        }

        /// <summary>ヘリの制限時間はゲームに 90 秒と書いてあるので、始まったときに残りを直す</summary>
        [HarmonyPatch(typeof(HeliSabotageSystem), nameof(HeliSabotageSystem.UpdateSystem))]
        static class HeliPatch
        {
            static void Postfix(HeliSabotageSystem __instance)
            {
                if (_heli == null || __instance != _heli || __instance.Countdown != HeliSeconds) return;
                var e = Loaded.First(x => x.Kind == "heli");
                if (e.Seconds > 0f) __instance.Countdown = e.Seconds;
            }
        }

        /// <summary>停電は、持っているタスクの先頭を見ずに復旧のタスクを足すので、タスクが無いと毎フレーム増える。もう持っていれば足さない</summary>
        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.AddSystemTask))]
        static class OneTaskPatch
        {
            static bool Prefix(PlayerControl __instance, SystemTypes system, ref PlayerTask __result)
            {
                if (system != SystemTypes.Electrical || !MapRegistry.IsActive || !__instance.AmOwner) return true;
                foreach (var t in __instance.myTasks)
                    if (t != null && t.TryCast<ElectricTask>() != null) { __result = t; return false; }
                return true;
            }
        }
    }
}
