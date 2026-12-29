using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace AUMapRuntime
{
    /// <summary>
    /// 扉のサボタージュ。
    ///   扉の仕組み    土台（Skeld）の AutoDoorsSystemType を、Polus と同じ DoorsSystemType に替える（ShipStatus.Systems[Doors]）。
    ///                 DoorsSystemType は部屋ごとに 30 秒の待ち時間を持ち、閉めた扉はミニゲーム（扉の DoorConsole）で開ける
    ///                 （ミニゲームが RpcUpdateSystem(Doors, Id | 64) を送ると、ホストが扉を開ける。Id は 0〜31）。
    ///   扉            機能的な扉（DoorPlacer.Functional）を ShipStatus.AllDoors に並べ、Id = 並びの番号、Room = 出力の room。
    ///   指定時間だけ封鎖する扉 タイプが auto の扉は、閉めてから封鎖時間（出力の closeSeconds。既定 10 秒 = The Skeld の AutoOpenDoor）でホストが開け、
    ///                 DoorsSystemType を汚して全員に送る。
    ///                 DoorConsole を外しておくので、ミニゲームでは開けられない。
    ///   替える時      ShipStatus.Systems は Awake の後の OnEnable で作られるので、その後に替える。
    ///                 サボタージュの仕組み（SabotageSystemType）は扉の仕組み（IDoorSystem）を初めから除くので、替えても影響しない。
    /// </summary>
    internal static class DoorSabotage
    {
        /// <summary>封鎖時間の既定（The Skeld の AutoOpenDoor の ClosedDuration と同じ）</summary>
        internal const float DefaultCloseSeconds = 10f;
        /// <summary>DoorsSystemType が開ける扉の番号の上限（Id は 5 ビット）</summary>
        const int MaxDoors = 32;

        /// <summary>10 秒で開く扉の、開くまでの残り（ホストだけ）</summary>
        static readonly Dictionary<int, float> _remaining = new();

        /// <summary>扉を ShipStatus に登録し、扉の仕組みを替える（扉を置き終わってから）</summary>
        internal static void Register(ShipStatus ship)
        {
            _remaining.Clear();
            var doors = DoorPlacer.Functional;
            if (doors.Count > MaxDoors)
                Log.LogWarning($"doors: 機能的な扉が {doors.Count} 枚あります。ミニゲームで開けられるのは最初の {MaxDoors} 枚だけです");
            for (int i = 0; i < doors.Count; i++) doors[i].Door.Id = i;
            ship.AllDoors = new Il2CppReferenceArray<OpenableDoor>(doors.Select(d => (OpenableDoor)d.Door).ToArray());
            Log.LogInfo($"doors: registered {doors.Count} doors (auto={doors.Count(d => d.Auto)}, minigame={doors.Count(d => !d.Auto)}) rooms="
                + string.Join(", ", doors.Select(d => d.Door.Room.ToString()).Distinct()));
        }

        [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.OnEnable))]
        static class SystemsPatch
        {
            /// <summary>追加マップの船の扉の仕組みを DoorsSystemType に替える</summary>
            static void Postfix(ShipStatus __instance)
            {
                if (!MapRegistry.IsActive || __instance != ShipBuilder.Current || __instance.Systems == null) return;
                __instance.Systems[SystemTypes.Doors] = new DoorsSystemType().Cast<ISystemType>();
                Log.LogInfo("doors: system DoorsSystemType");
            }
        }

        [HarmonyPatch(typeof(DoorsSystemType), nameof(DoorsSystemType.CloseDoorsOfType))]
        static class ClosePatch
        {
            /// <summary>閉めた部屋の、10 秒で開く扉の時計を始める（CloseDoorsOfType はホストで呼ばれる）</summary>
            static void Postfix(SystemTypes room)
            {
                if (!MapRegistry.IsActive) return;
                var doors = DoorPlacer.Functional;
                for (int i = 0; i < doors.Count; i++)
                    if (doors[i].Auto && doors[i].Door.Room == room) _remaining[i] = doors[i].CloseSeconds;
            }
        }

        [HarmonyPatch(typeof(DoorsSystemType), nameof(DoorsSystemType.Deteriorate))]
        static class DeterioratePatch
        {
            /// <summary>ホスト: 時間の来た扉を開け、扉の仕組みを汚す（次の同期で全員の扉が開く）</summary>
            static void Postfix(DoorsSystemType __instance, float deltaTime)
            {
                if (_remaining.Count == 0 || !MapRegistry.IsActive || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
                var doors = DoorPlacer.Functional;
                foreach (var i in _remaining.Keys.ToList())
                {
                    float t = _remaining[i] - deltaTime;
                    if (t > 0f) { _remaining[i] = t; continue; }
                    _remaining.Remove(i);
                    if (i < doors.Count && doors[i].Door != null) doors[i].Door.SetDoorway(true);
                    __instance.IsDirty = true;
                }
            }
        }
    }
}
