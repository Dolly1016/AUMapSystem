using AmongUs.GameOptions;
using HarmonyLib;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// マップのタスク（目録の tasks）を、作り替えた船の ShipStatus に持たせる。
    ///   1. 各タスクを、元のマップの船の控え（VanillaShips）の CommonTasks / LongTasks / ShortTasks から名前で探す
    ///   2. 複製して（船の下の、非アクティブな入れ物に置く）、自分の CommonTasks / LongTasks / ShortTasks に入れる。
    ///      どの表に入れたかで長さが決まる（ShipStatus.Begin が表ごとに Length を付け直す）。startAt があれば StartAt を上書きする
    ///   3. ShipStatus.AllConsoles を、自分のマップのコンソールだけにする（Awake のときに土台の船のコンソールを拾っているため）
    /// ミニゲームを決めてあれば（minigame）、複製したタスクのミニゲームを替える。種類を付け直してあれば（original）、複製したタスクの種類を替える（MinigameLoader）。
    /// 配るとき、ゲームは表の物を Instantiate してプレイヤーに持たせる（PlayerControl.SetTasks）ので、複製した物がそのまま型になる。
    /// タスクのミニゲームは、元のプレハブが参照している物をそのまま使う（元のマップの船のプレハブは解放しない）
    /// </summary>
    internal static class TaskLoader
    {
        /// <summary>いまのマップがタスクを持っているか（持っていなければ、設定 NoTasks でタスクを配らない）</summary>
        internal static bool HasTasks { get; private set; }

        /// <summary>
        /// ShipStatus.Begin は、設定の数だけ各長さの表からタスクを選ぶ。表が空だと例外で止まり、試合が始まらない（実測）。
        /// 選ぶ間だけ、空の長さの数を 0 にする。すべて 0 だとショートを 1 つ選ぶので、そのときはタスクのある長さを 1 にする
        /// </summary>
        [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Begin))]
        static class EmptyListPatch
        {
            static void Prefix(ShipStatus __instance, out int[] __state)
            {
                __state = null;
                var opts = GameOptionsManager.Instance?.CurrentGameOptions;
                if (!MapRegistry.IsActive || opts == null) return;
                var have = new[] { __instance.CommonTasks.Length, __instance.LongTasks.Length, __instance.ShortTasks.Length };
                if (have.All(n => n > 0) || have.All(n => n == 0)) return;
                __state = Counts.Select(c => opts.GetInt(c)).ToArray();
                var now = __state.Select((n, i) => have[i] == 0 ? 0 : n).ToArray();
                if (now.Sum() == 0) now[System.Array.FindIndex(have, n => n > 0)] = 1;
                Set(opts, now);
                Log.LogInfo($"tasks: 空の長さは配らない（common/long/short {string.Join("/", __state)} -> {string.Join("/", now)}）");
            }

            /// <summary>途中で例外が出ても、設定は必ず戻す</summary>
            static void Finalizer(int[] __state)
            {
                if (__state != null) Set(GameOptionsManager.Instance.CurrentGameOptions, __state);
            }

            static readonly Int32OptionNames[] Counts = { Int32OptionNames.NumCommonTasks, Int32OptionNames.NumLongTasks, Int32OptionNames.NumShortTasks };

            static void Set(IGameOptions opts, int[] counts)
            {
                for (int i = 0; i < Counts.Length; i++) opts.SetInt(Counts[i], counts[i]);
            }
        }

        /// <summary>タスクを配らないか（タスクを持たないマップ）</summary>
        internal static bool NoTasks => !HasTasks;

        internal static void Apply(ShipStatus ship, Transform map, MapManifest manifest)
        {
            // 自分のマップのコンソールだけにする（タスクが無くても。土台の船のコンソールは非アクティブで使えない）
            ship.AllConsoles = new Il2CppReferenceArray<Console>(map.GetComponentsInChildren<Console>(true).ToArray());
            HasTasks = manifest?.Tasks != null && manifest.Tasks.Values.Any(l => l.Count > 0);
            if (!HasTasks) { Log.LogInfo($"tasks: なし（consoles={ship.AllConsoles.Length}）"); return; }

            var holder = new GameObject("AUMap_Tasks");
            holder.transform.SetParent(ship.transform, false);
            holder.SetActive(false);
            NormalPlayerTask[] Build(string key)
            {
                var outp = new List<NormalPlayerTask>();
                if (!manifest.Tasks.TryGetValue(key, out var list)) return outp.ToArray();
                foreach (var t in list)
                {
                    var src = VanillaShips.Get(t.MapId);
                    var prefab = src == null ? null : src.CommonTasks.Concat(src.LongTasks).Concat(src.ShortTasks).FirstOrDefault(x => x != null && x.name == t.Task);
                    if (prefab == null) { Log.LogError($"tasks: {t.Map}（mapId {t.MapId}）にタスク {t.Task} がありません"); continue; }
                    var copy = Object.Instantiate(prefab, holder.transform);
                    copy.name = prefab.name;
                    if (t.StartAt != null)
                    {
                        if (CustomTypes.TryParseSystemType(t.StartAt, out SystemTypes room)) copy.StartAt = room;
                        else Log.LogWarning($"tasks: {t.Task} の startAt {t.StartAt} がありません");
                    }
                    if (MinigameLoader.Create(holder.transform, t.Minigame, t.Task) is { } game) copy.MinigamePrefab = game;
                    if (t.Original != null)
                    {
                        if (CustomTypes.TryParseTaskType(t.TaskType, out TaskTypes type)) { MinigameLoader.Rename(type, copy.TaskType); copy.TaskType = type; }
                        else Log.LogWarning($"tasks: {t.Task} の種類 {t.TaskType} がありません");
                    }
                    outp.Add(copy);
                }
                return outp.ToArray();
            }
            ship.CommonTasks = new Il2CppReferenceArray<NormalPlayerTask>(Build("common"));
            ship.LongTasks = new Il2CppReferenceArray<NormalPlayerTask>(Build("long"));
            ship.ShortTasks = new Il2CppReferenceArray<NormalPlayerTask>(Build("short"));
            Log.LogInfo($"tasks: common={ship.CommonTasks.Length} long={ship.LongTasks.Length} short={ship.ShortTasks.Length} consoles={ship.AllConsoles.Length}");
        }
    }
}
