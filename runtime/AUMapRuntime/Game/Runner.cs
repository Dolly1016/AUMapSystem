using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AUMapRuntime
{
    /// <summary>毎フレームの処理: ロビーのホストが選んだマップを知らせ直す、マップを替えるキー、メインメニューのフリープレイのキー</summary>
    public class Runner : MonoBehaviour
    {
        public Runner(IntPtr ptr) : base(ptr) { }

        static Hotkey _freeplay, _nextMap;

        /// <summary>チャットを開いている（文字の入力をキー操作と取り違えない）</summary>
        internal static bool Typing => HudManager.Instance != null && HudManager.Instance.Chat != null && HudManager.Instance.Chat.IsOpenOrOpening;

        void Update()
        {
            try
            {
                AutoTest.Tick();
                VanillaShips.Tick();
                InvestigationDevices.Tick();
                DoorSystems.Tick();
                TestPlay.Tick();
                if (LobbyBehaviour.Instance != null && ShipStatus.Instance == null) { MapSelection.HostTick(); MapPicker.Tick(); }
                if ((_nextMap ??= new Hotkey(Plugin.NextMapKey)).Down() && LobbyBehaviour.Instance != null && ShipStatus.Instance == null && !Typing) MapPicker.Next();
                if ((_freeplay ??= new Hotkey(Plugin.FreeplayKey)).Down() && SceneManager.GetActiveScene().name == "MainMenu") StartFreeplay();
            }
            catch (Exception e) { Log.LogError(e); }
        }

        /// <summary>カメラが動いた後に、カメラの位置で決まる物を動かす（Update だと、1 フレーム前のカメラに合わせて震える）</summary>
        void LateUpdate()
        {
            try
            {
                MotionPlayer.Tick();
                DoorPictures.Tick();
                SceneryLoader.Tick();
            }
            catch (Exception e) { Log.LogError(e); }
        }

        /// <summary>メインメニューから、選んでいるマップ（無ければ最初のマップ）でフリープレイを始める</summary>
        internal static void StartFreeplay()
        {
            MapLibrary.Refresh();
            var pkg = MapSelection.Package ?? (MapLibrary.All.Count > 0 ? MapLibrary.All[0] : null);
            if (pkg == null) { Log.LogWarning($"freeplay: {MapLibrary.Folder} にマップの zip がありません"); return; }
            if (!OnlineReady) { Log.LogWarning("freeplay: ログインの処理が終わっていません。少し待ってからもう一度押してください"); return; }
            var pops = Resources.FindObjectsOfTypeAll<FreeplayPopover>();
            if (pops.Length == 0) { Log.LogWarning("freeplay: FreeplayPopover が見つかりません"); return; }
            MapSelection.LocalSelect(pkg);
            VanillaShips.Finish();
            var po = pops[0];
            for (var t = po.transform; t != null; t = t.parent) t.gameObject.SetActive(true);
            Log.LogInfo($"freeplay: {pkg.FileName}");
            po.PlayMap((MapNames)MapRegistry.Id);
        }

        /// <summary>起動直後は EOS のログインが終わっておらず、部屋を立てると暗転したまま止まる（フリープレイも内部では部屋を立てる）</summary>
        static bool OnlineReady
        {
            get
            {
                try { return EOSManager.Instance != null && !string.IsNullOrEmpty(EOSManager.Instance.ProductUserId); }
                catch { return false; }
            }
        }

        internal static void Notify(string message)
        {
            var hud = HudManager.Instance;
            if (hud != null && hud.Notifier != null) hud.Notifier.AddDisconnectMessage(message);
            Log.LogInfo($"notify: {message}");
        }
    }
}
