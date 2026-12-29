using System.Collections.Generic;
using System.Linq;
using Hazel;

namespace AUMapRuntime
{
    /// <summary>
    /// どのマップの zip で遊ぶか。ホストが選び、RPC で全員に知らせる（mapId は 6 のまま。ゲームの設定の同期とは別の経路）。
    ///   SelectCall（ホスト → 全員）: zip の sha256 と、マップの名前
    ///   HaveCall  （各自 → 全員）: 受け取った sha256 と、その zip を持っているか
    /// ホストは、全員から「持っている」が返ってくるまで、追加マップでは始めさせない（StartGuard）。
    /// プラグインの無い人は返事をしないので、始められない
    /// </summary>
    internal static class MapSelection
    {
        /// <summary>RPC の番号（PlayerControl の RPC。Nebula は 128〜132 を使う）</summary>
        internal const byte SelectCall = 213, HaveCall = 214;

        /// <summary>選んでいる zip の sha256（ホストが決める）と、マップの名前</summary>
        internal static string Sha { get; private set; }
        internal static string Name { get; private set; }
        internal static MapPackage Package => MapLibrary.Find(Sha);

        /// <summary>ホスト: 各クライアント（clientId）が「持っている」と返した sha256</summary>
        static readonly Dictionary<int, string> _have = new();
        /// <summary>ホスト: 選んだマップを最後に知らせた時刻（clientId → Time.time）</summary>
        static readonly Dictionary<int, float> _sent = new();

        static bool AmHost => AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;

        static void Set(string sha, string name)
        {
            bool changed = sha != Sha;
            Sha = string.IsNullOrEmpty(sha) ? null : sha;
            Name = string.IsNullOrEmpty(name) ? null : name;
            CustomTypes.Apply(Package);
            MapRegistry.UpdateName();
            MapPicker.Refresh();
            if (changed) Log.LogInfo($"select: {Name ?? "-"} ({Sha?.Substring(0, 12) ?? "-"}) have={Package != null}");
        }

        /// <summary>ホスト: マップを選んで、全員に知らせる</summary>
        internal static void HostSelect(MapPackage p)
        {
            Set(p?.Sha256, p?.DisplayName(Texts.Language));
            _have.Clear();
            _sent.Clear();
            Broadcast();
        }

        /// <summary>ホスト: 手元にある zip から選んでいなければ、最初の zip を選ぶ</summary>
        internal static void HostEnsure()
        {
            if (Package != null || MapLibrary.All.Count == 0) return;
            HostSelect(MapLibrary.All[0]);
        }

        /// <summary>フリープレイ: 自分だけで選ぶ</summary>
        internal static void LocalSelect(MapPackage p) => Set(p?.Sha256, p?.DisplayName(Texts.Language));

        /// <summary>
        /// ホスト: ゲームの設定（mapId）を全員に送る。ふつうは設定の画面（GameOptionsMenu.ValueChanged）が送るが、
        /// 設定の画面の初期化が途中の例外（ローカルの部屋で NumberOption.SetUpFromData が IndexOutOfRange。実測）で止まると、
        /// マップ選択に ValueChanged がつながらず、mapId が送られない（クライアントは前のマップのまま始めて失敗した）
        /// </summary>
        internal static void SyncOptions()
        {
            if (!AmHost) return;
            var gm = GameOptionsManager.Instance;
            if (gm == null || GameManager.Instance == null || GameManager.Instance.LogicOptions == null) return;
            gm.GameHostOptions = gm.CurrentGameOptions;
            GameManager.Instance.LogicOptions.SyncOptions();
        }

        /// <summary>ホスト: 選んでいるマップを全員に知らせる</summary>
        internal static void Broadcast()
        {
            var client = AmongUsClient.Instance;
            var me = PlayerControl.LocalPlayer;
            if (!AmHost || me == null || client.NetworkMode == NetworkModes.FreePlay) return;
            var w = client.StartRpcImmediately(me.NetId, SelectCall, SendOption.Reliable, -1);
            w.Write(Sha ?? "");
            w.Write(Name ?? "");
            client.FinishRpcImmediately(w);
            foreach (var p in PlayerControl.AllPlayerControls) if (p != null) _sent[p.OwnerId] = UnityEngine.Time.time;
        }

        static void SendHave()
        {
            var client = AmongUsClient.Instance;
            var me = PlayerControl.LocalPlayer;
            if (client == null || me == null) return;
            var w = client.StartRpcImmediately(me.NetId, HaveCall, SendOption.Reliable, -1);
            w.Write(Sha ?? "");
            w.Write(Package != null);
            client.FinishRpcImmediately(w);
        }

        /// <summary>RPC を受ける。このプラグインの RPC なら true</summary>
        internal static bool Handle(PlayerControl sender, byte callId, MessageReader reader)
        {
            if (callId == SelectCall)
            {
                string sha = reader.ReadString(), name = reader.ReadString();
                var client = AmongUsClient.Instance;
                if (client == null || sender == null || sender.OwnerId != client.HostId || client.AmHost) return true;
                Set(sha, name);
                SendHave();
                return true;
            }
            if (callId == HaveCall)
            {
                string sha = reader.ReadString();
                bool has = reader.ReadBoolean();
                if (AmHost && sender != null)
                {
                    if (has && sha == Sha) _have[sender.OwnerId] = sha; else _have.Remove(sender.OwnerId);
                    Log.LogInfo($"select: client {sender.OwnerId} has={has} ({sha.Substring(0, System.Math.Min(12, sha.Length))})");
                }
                return true;
            }
            return false;
        }

        /// <summary>ホスト（ロビーで毎フレーム）: まだ返事の無い人に、5 秒おきに知らせ直す（入ってきた人にも届く）</summary>
        internal static void HostTick()
        {
            if (!AmHost || Sha == null) return;
            var client = AmongUsClient.Instance;
            foreach (var p in PlayerControl.AllPlayerControls)
            {
                if (p == null || p.OwnerId == client.ClientId || _have.ContainsKey(p.OwnerId)) continue;
                if (_sent.TryGetValue(p.OwnerId, out var t) && UnityEngine.Time.time - t < 5f) continue;
                Broadcast();
                return;
            }
        }

        /// <summary>ホスト: 選んでいるマップを持っていると返していない人の名前</summary>
        internal static List<string> Missing()
        {
            var client = AmongUsClient.Instance;
            return PlayerControl.AllPlayerControls.ToArray()
                .Where(p => p != null && p.OwnerId != client.ClientId && !(_have.TryGetValue(p.OwnerId, out var s) && s == Sha))
                .Select(p => p.Data != null ? p.Data.PlayerName : p.OwnerId.ToString()).ToList();
        }
    }
}
