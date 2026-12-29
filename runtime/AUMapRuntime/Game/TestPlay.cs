using AmongUs.GameOptions;
using HarmonyLib;

namespace AUMapRuntime
{
    /// <summary>
    /// 試すための設定（Test 節）。
    /// SoloStart: ロビーの開始に要る人数を 1 にする。1 人で始めたときの役職は決まっていない（トラッカーになった例がある）。
    /// NoGameEnd: 勝ち負けの判定（全滅・人数・タスク・サボタージュ）でゲームを終えない。ホストが Keys.EndGame を押したときだけ終える
    /// </summary>
    internal static class TestPlay
    {
        static Hotkey _endKey, _roleKey, _nextRoleKey;
        static bool _forcing;

        internal static bool NoGameEnd => Plugin.NoGameEnd.Value;

        /// <summary>毎フレーム: ゲーム中にホストがキーを押したら、役職を替える・ゲームを終える</summary>
        internal static void Tick()
        {
            bool toggle = (_roleKey ??= new Hotkey(Plugin.RoleToggleKey)).Down(), next = (_nextRoleKey ??= new Hotkey(Plugin.NextRoleKey)).Down();
            if (toggle || next) ChangeRole(next);
            if (!(_endKey ??= new Hotkey(Plugin.EndGameKey)).Down()) return;
            var gm = GameManager.Instance;
            if (gm == null || ShipStatus.Instance == null || LobbyBehaviour.Instance != null) return;
            if (DestroyableSingleton<TutorialManager>.InstanceExists) return;
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) { Log.LogInfo("endgame: ホストだけが終えられます"); return; }
            Log.LogInfo("endgame: キーで終える");
            _forcing = true;
            try { gm.RpcEndGame(GameOverReason.CrewmatesByVote, false); }
            finally { _forcing = false; }
        }

        /// <summary>自分の役職を替える。next なら次の役職（幽霊の役職は飛ばす）、違えばインポスター ⇔ クルーメイト。
        /// RpcSetRole は、始まった後のロビーの試合では効かなかった（役職がもう配られているため。実測）ので、直に替える。ほかの人の画面には伝わらない</summary>
        internal static void ChangeRole(bool next)
        {
            var me = PlayerControl.LocalPlayer;
            if (ShipStatus.Instance == null || LobbyBehaviour.Instance != null || me == null || me.Data == null || me.Data.Role == null || Runner.Typing) return;
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) { Log.LogInfo("role: ホストだけが替えられます"); return; }
            if (me.Data.IsDead) { Runner.Notify(Texts.RoleDead); return; }
            var role = me.Data.Role.IsImpostor ? RoleTypes.Crewmate : RoleTypes.Impostor;
            if (next)
            {
                var all = new System.Collections.Generic.List<RoleTypes>();
                foreach (var r in RoleManager.Instance.AllRoles)
                    if (r != null && !r.IsDead && !RoleManager.IsGhostRole(r.Role) && !all.Contains(r.Role)) all.Add(r.Role);
                if (all.Count == 0) return;
                role = all[(all.IndexOf(me.Data.Role.Role) + 1) % all.Count];
            }
            var before = me.Data.Role.Role;
            RoleManager.Instance.SetRole(me, role);
            HudManager.Instance.SetHudActive(true);   // キル・ベント・サボタージュ・能力のボタンを、新しい役職に合わせる
            var now = me.Data.Role;
            Log.LogInfo($"role: {before} -> {role}, now={now?.Role}");
            Runner.Notify(Texts.Role(now?.NiceName ?? "-"));
        }

        /// <summary>キーで終えるとき以外の RpcEndGame を止める</summary>
        internal static bool AllowEnd() => _forcing || !NoGameEnd || DestroyableSingleton<TutorialManager>.InstanceExists;
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
    internal static class SoloStartPatch
    {
        static void Postfix(GameStartManager __instance)
        {
            if (!Plugin.SoloStart.Value) return;
            __instance.MinPlayers = 1;
            __instance.LastPlayerCount = -1;   // 次の Update で開始のボタンを作り直す
        }
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame))]
    internal static class NoGameEndPatch
    {
        static bool _logged;

        static bool Prefix(GameOverReason endReason)
        {
            if (TestPlay.AllowEnd()) { _logged = false; return true; }
            if (!_logged) Log.LogInfo($"endgame: {endReason} で終わるところを止めた（NoGameEnd）");
            _logged = true;
            return false;
        }
    }

    /// <summary>追放の後、「全滅で終わるはず」と判定されると操作が戻らないので、NoGameEnd のときは終わらない扱いにする</summary>
    [HarmonyPatch]
    internal static class NoGameOverDueToDeathPatch
    {
        static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(LogicGameFlowNormal), nameof(LogicGameFlowNormal.IsGameOverDueToDeath));
            yield return AccessTools.Method(typeof(LogicGameFlowHnS), nameof(LogicGameFlowHnS.IsGameOverDueToDeath));
        }

        static bool Prefix(ref bool __result)
        {
            if (TestPlay.AllowEnd()) return true;
            __result = false;
            return false;
        }
    }
}
