using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace AUMapRuntime
{
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.Awake))]
    internal static class AmongUsClientAwakePatch
    {
        static void Postfix(AmongUsClient __instance) => MapRegistry.Register(__instance);
    }

    /// <summary>船が作られた直後に、追加マップなら選んでいる zip の中身に作り替える</summary>
    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Awake))]
    internal static class ShipStatusAwakePatch
    {
        static void Postfix(ShipStatus __instance)
        {
            if (!MapRegistry.IsSelected()) { ShipBuilder.Current = null; return; }
            var pkg = MapSelection.Package;
            if (pkg == null) Log.LogError($"build: 選ばれたマップ {MapSelection.Name ?? "-"} の zip がありません。空のマップにします");
            CustomTypes.Apply(pkg);
            ShipBuilder.Build(__instance, pkg);
        }
    }

    /// <summary>
    /// ゲームは、プレイヤーから 5 以内の当たり判定を hitBuffer に入る分（60 個）だけ拾い、その中から使える物と死体を探す。
    /// 影の線・部屋の範囲・音の範囲も数えるので、部屋の多いマップではあふれて、使用ボタンや通報ボタンが光らない。入れ物を広げる
    /// </summary>
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    internal static class UsableSearchPatch
    {
        const int Capacity = 1024;

        static void Prefix(PlayerControl __instance)
        {
            if (!MapRegistry.IsActive || !__instance.AmOwner || __instance.hitBuffer.Length >= Capacity) return;
            Log.LogInfo($"usables: 周りの物を拾う数 {__instance.hitBuffer.Length} -> {Capacity}");
            __instance.hitBuffer = new Il2CppReferenceArray<UnityEngine.Collider2D>(Capacity);
        }
    }

    /// <summary>見える範囲を変える領域（RegionLights）</summary>
    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.CalculateLightRadius))]
    internal static class CalculateLightRadiusPatch
    {
        static void Postfix(NetworkedPlayerInfo player, ref float __result)
        {
            if (MapRegistry.IsActive) __result *= RegionLights.Of(player);
        }
    }

    /// <summary>RPC: どのマップの zip で遊ぶか（MapSelection）</summary>
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    internal static class HandleRpcPatch
    {
        static bool Prefix(PlayerControl __instance, byte callId, Hazel.MessageReader reader) =>
            !MapSelection.Handle(__instance, callId, reader) && !Transports.Handle(__instance, callId, reader);
    }

    /// <summary>
    /// ホストが始めるとき（カウントダウンの前）: 追加マップなら、全員が選んだ zip を持っているかを確かめる。持っていない人がいれば始めない
    /// </summary>
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ReallyBegin))]
    internal static class StartGuardPatch
    {
        static bool Prefix()
        {
            var opts = GameOptionsManager.Instance?.CurrentGameOptions;
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || opts == null || opts.MapId != MapRegistry.Id) return true;
            if (MapSelection.Package == null) { Runner.Notify(Texts.NoMap); return false; }
            var missing = MapSelection.Missing();
            if (missing.Count > 0)
            {
                Runner.Notify(Texts.Missing(string.Join(", ", missing)));
                MapSelection.Broadcast();
                Log.LogInfo($"start: 持っていない人 {string.Join(", ", missing)}");
                return false;
            }
            VanillaShips.Finish();
            MapSelection.SyncOptions();   // mapId 6 が確かに届いているように
            MapSelection.Broadcast();
            return true;
        }
    }

    /// <summary>
    /// タスクを配らない（タスクの無いマップ）。ShipStatus.Begin は土台マップのタスク表から選んだ結果をここで送るので、
    /// 送る直前に空にする（AddTasksFromList を止めるだけでは配線タスクが別枠で 1 つ残る）
    /// </summary>
    [HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.RpcSetTasks))]
    internal static class RpcSetTasksPatch
    {
        static void Prefix(ref Il2CppStructArray<byte> taskTypeIds)
        {
            if (MapRegistry.IsActive && TaskLoader.NoTasks) taskTypeIds = new Il2CppStructArray<byte>(0);
        }
    }

    /// <summary>
    /// タスクが 0 件だと「全タスク完了」とみなされ、始めてすぐにクルーのタスク勝利で終わる（実測）。タスクの無いマップでは、タスクによる決着を無くす
    /// </summary>
    [HarmonyPatch]
    internal static class TaskWinPatch
    {
        static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(GameManager), nameof(GameManager.CheckEndGameViaTasks));
            yield return AccessTools.Method(typeof(GameManager), nameof(GameManager.CheckTaskCompletion));
            yield return AccessTools.Method(typeof(PlayerControl), nameof(PlayerControl.AllTasksCompleted));
        }

        static bool Prefix(ref bool __result)
        {
            if (!(MapRegistry.IsActive && TaskLoader.NoTasks)) return true;
            __result = false;
            return false;
        }
    }

    /// <summary>フリープレイで、タスクの無いマップのとき、毎フレームの「全タスク完了」の吹き出しを止める（実測）</summary>
    [HarmonyPatch(typeof(LogicGameFlowNormal), nameof(LogicGameFlowNormal.CheckEndCriteria))]
    internal static class FreeplayTaskCheckPatch
    {
        static bool Prefix() => !(MapRegistry.IsActive && TaskLoader.NoTasks && DestroyableSingleton<TutorialManager>.InstanceExists);
    }

    /// <summary>マップの zip にミニマップが無ければ、ミニマップ／サボタージュのマップを開かせない（土台の部屋が映るため）</summary>
    [HarmonyPatch(typeof(MapBehaviour), nameof(MapBehaviour.Show))]
    internal static class MapBehaviourShowPatch
    {
        static bool Prefix() => !(MapRegistry.IsActive && MinimapLoader.Sprite == null);
    }

    /// <summary>ミニマップが作られたとき（初めて開くとき）、マップのミニマップに差し替える</summary>
    [HarmonyPatch(typeof(MapBehaviour), nameof(MapBehaviour.Awake))]
    internal static class MapBehaviourAwakePatch
    {
        static void Postfix(MapBehaviour __instance)
        {
            if (MapRegistry.IsActive && MinimapLoader.Sprite != null) MinimapLoader.Apply(__instance);
        }
    }

    /// <summary>
    /// ホストの設定をファイルへ保存するときは mapId を土台マップに戻しておく
    /// （追加マップのまま保存すると、このプラグインを外して起動したときに無い mapId を読む）
    /// </summary>
    [HarmonyPatch(typeof(GameOptionsManager), nameof(GameOptionsManager.SaveNormalHostOptions))]
    internal static class SaveHostOptionsPatch
    {
        static void Prefix(GameOptionsManager __instance, out bool __state)
        {
            var opts = __instance.currentNormalGameOptions;
            __state = opts != null && opts.MapId == MapRegistry.Id;
            if (__state) opts.SetByte(ByteOptionNames.MapId, MapRegistry.BaseId);
        }

        static void Postfix(GameOptionsManager __instance, bool __state)
        {
            if (__state) __instance.currentNormalGameOptions.SetByte(ByteOptionNames.MapId, MapRegistry.Id);
        }
    }
}
