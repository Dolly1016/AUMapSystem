using HarmonyLib;
using Hazel;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// ジップラインと移動足場を使う RPC。ゲームの RPC は「その船の 1 つ」しか指せないので、何番目かを付けて送る。
    /// 使う人 → ホスト（CheckZipline・CheckPlatform）→ ホストが、ゲームと同じ条件で確かめる → 全員（UseZipline・UsePlatform）
    /// </summary>
    internal static class Transports
    {
        /// <summary>MapSelection の 213・214 の続き</summary>
        const byte CheckZiplineCall = 215, UseZiplineCall = 216, CheckPlatformCall = 217, UsePlatformCall = 218;
        /// <summary>ゲームの上限（ZiplineBehaviour.MAX_USE_DISTANCE、MovingPlatformBehaviour.Use）</summary>
        const float MaxDistance = 3f;

        static InnerNet.InnerNetClient Client => AmongUsClient.Instance;

        static bool Allowed(PlayerControl player) =>
            player != null && player.Data != null && !player.Data.IsDead && !player.Data.Disconnected && !player.inMovingPlat && !player.inVent && !player.onLadder
            && !AmongUsClient.Instance.IsGameOver && MeetingHud.Instance == null;

        static bool Near(PlayerControl player, Vector3 at) => Vector2.Distance(player.transform.position, at) <= MaxDistance;

        // ---------------------------------------------------------------- 使う人

        /// <summary>自分が乗る。番号は、TransportLoader の並び（目録の順なので、全員同じ）</summary>
        internal static void RequestZipline(PlayerControl player, int index, bool fromTop)
        {
            if (Client.AmHost) { CheckZipline(player, index, fromTop); return; }
            var w = Client.StartRpcImmediately(player.NetId, CheckZiplineCall, SendOption.Reliable, Client.HostId);
            w.Write((byte)index);
            w.Write(fromTop);
            Client.FinishRpcImmediately(w);
        }

        internal static void RequestPlatform(PlayerControl player, int index)
        {
            if (Client.AmHost) { CheckPlatform(player, index); return; }
            var w = Client.StartRpcImmediately(player.NetId, CheckPlatformCall, SendOption.Reliable, Client.HostId);
            w.Write((byte)index);
            Client.FinishRpcImmediately(w);
        }

        // ---------------------------------------------------------------- ホスト

        static bool Sends => Client.NetworkMode != NetworkModes.FreePlay;

        static void CheckZipline(PlayerControl player, int index, bool fromTop)
        {
            if (index >= TransportLoader.Ziplines.Count || !Allowed(player) || !Near(player, TransportLoader.Ziplines[index].GetHandlePos(fromTop))) return;
            if (Sends)
            {
                var w = Client.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, UseZiplineCall, SendOption.Reliable, -1);
                w.Write((byte)index);
                w.Write(player.PlayerId);
                w.Write(fromTop);
                Client.FinishRpcImmediately(w);
            }
            TransportLoader.Ziplines[index].Use(player, fromTop);
        }

        static void CheckPlatform(PlayerControl player, int index)
        {
            if (index >= TransportLoader.Platforms.Count) return;
            var platform = TransportLoader.Platforms[index];
            if (platform.InUse || !Allowed(player) || !Near(player, platform.transform.position)) return;
            bool isLeft = platform.IsLeft;
            if (Sends)
            {
                var w = Client.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, UsePlatformCall, SendOption.Reliable, -1);
                w.Write((byte)index);
                w.Write(player.PlayerId);
                w.Write(isLeft);
                Client.FinishRpcImmediately(w);
            }
            platform.StartCoroutine(platform.UsePlatform(player));
        }

        // ---------------------------------------------------------------- 受ける

        static PlayerControl PlayerOf(byte id)
        {
            foreach (var p in PlayerControl.AllPlayerControls) if (p != null && p.PlayerId == id) return p;
            return null;
        }

        /// <summary>RPC を受ける。このクラスの RPC なら true</summary>
        internal static bool Handle(PlayerControl sender, byte callId, MessageReader reader)
        {
            if (callId < CheckZiplineCall || callId > UsePlatformCall) return false;
            if (!MapRegistry.IsActive || sender == null) return true;
            int index = reader.ReadByte();
            if (callId is CheckZiplineCall or CheckPlatformCall)
            {
                if (!Client.AmHost) return true;
                if (callId == CheckZiplineCall) CheckZipline(sender, index, reader.ReadBoolean());
                else CheckPlatform(sender, index);
                return true;
            }
            // 全員に知らせるのはホストだけ
            if (Client.AmHost || sender.OwnerId != Client.HostId) return true;
            var player = PlayerOf(reader.ReadByte());
            bool flag = reader.ReadBoolean();
            if (player == null || MeetingHud.Instance != null) return true;
            if (callId == UseZiplineCall)
            {
                if (index < TransportLoader.Ziplines.Count) TransportLoader.Ziplines[index].Use(player, flag);
                return true;
            }
            if (index >= TransportLoader.Platforms.Count) return true;
            var platform = TransportLoader.Platforms[index];
            // こちらの表示が遅れて、まだ前の人が乗っていれば、そこで終わらせる。どちらの端から出るかはホストに合わせる
            if (platform.InUse) platform.MeetingCalled();
            platform.SetSide(flag);
            platform.StartCoroutine(platform.UsePlatform(player));
            return true;
        }

        // ---------------------------------------------------------------- 途中で止める

        internal static void MeetingCalled()
        {
            foreach (var z in TransportLoader.Ziplines) if (z != null) z.OnMeetingCalled();
            foreach (var p in TransportLoader.Platforms) if (p != null) p.MeetingCalled();
        }

        /// <summary>乗っている人が死んだ。ゲームは Fungle のジップラインだけを止める（PlayerControl.Die）</summary>
        internal static void Died(PlayerControl player)
        {
            if (!player.inMovingPlat) return;
            foreach (var p in TransportLoader.Platforms) if (p != null && p.InUse && p.Target.PlayerId == player.PlayerId) return;
            foreach (var z in TransportLoader.Ziplines)
                if (z != null && z.playerIdUseZiplineCoroutines.ContainsKey(player.PlayerId)) z.CancelZiplineUseForPlayer(player);
        }
    }

    [HarmonyPatch(typeof(PlatformConsole), nameof(PlatformConsole.Use))]
    internal static class PlatformConsoleUsePatch
    {
        static bool Prefix(PlatformConsole __instance)
        {
            int index = MapRegistry.IsActive && __instance.Platform != null ? TransportLoader.Platforms.FindIndex(p => p != null && p.Pointer == __instance.Platform.Pointer) : -1;
            if (index < 0) return true;
            __instance.CanUse(PlayerControl.LocalPlayer.Data, out bool canUse, out _);
            if (canUse) Transports.RequestPlatform(PlayerControl.LocalPlayer, index);
            return false;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CmdCheckUseZipline))]
    internal static class CheckUseZiplinePatch
    {
        static bool Prefix(PlayerControl target, ZiplineBehaviour ziplineBehaviour, bool fromTop)
        {
            int index = MapRegistry.IsActive && ziplineBehaviour != null ? TransportLoader.Ziplines.FindIndex(z => z != null && z.Pointer == ziplineBehaviour.Pointer) : -1;
            if (index < 0) return true;
            Transports.RequestZipline(target, index, fromTop);
            return false;
        }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.OnMeetingCalled))]
    internal static class TransportMeetingPatch
    {
        static void Postfix() { if (MapRegistry.IsActive) Transports.MeetingCalled(); }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Die))]
    internal static class TransportDiePatch
    {
        static void Prefix(PlayerControl __instance) { if (MapRegistry.IsActive) Transports.Died(__instance); }
    }
}
