using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AUMapRuntime
{
    /// <summary>
    /// 開発用の自動確認。環境変数 AUMAPRUNTIME_AUTOTEST のときだけ動く:
    ///   freeplay  メインメニューから、選んでいるマップでフリープレイを始め、組み立ての結果をログに出して撮る
    ///   lobby     ローカルの部屋を立て、設定のマップ選択を開き、追加マップのボタンを押す（2 回目は次の zip）。撮って、始める（StartGuard を通る）
    ///   host2     ローカルの部屋を立て、2 人目が入るのを待つ。追加マップ（1 つ目の zip）で始めようとし、2 回目の押下で次の zip にして、もう一度始める
    ///   join      127.0.0.1 のローカルの部屋に入る（host2 の相手）。ロビーと試合で、選ばれたマップをログに出す
    /// 撮影先は AUMAPRUNTIME_SHOTDIR（無ければ BepInEx/AUMapRuntimeShots）
    /// </summary>
    internal static class AutoTest
    {
        static readonly string Mode = Environment.GetEnvironmentVariable("AUMAPRUNTIME_AUTOTEST");
        static float _t, _mark;
        static int _step;

        static void Next() { _step++; _mark = _t; }
        static float Since => _t - _mark;
        static bool InMainMenu => SceneManager.GetActiveScene().name == "MainMenu";
        static bool InGame => ShipStatus.Instance != null && PlayerControl.LocalPlayer != null;
        static bool Ready => EOSManager.Instance != null && !string.IsNullOrEmpty(EOSManager.Instance.ProductUserId);

        static void Shot(string name)
        {
            var d = Environment.GetEnvironmentVariable("AUMAPRUNTIME_SHOTDIR");
            if (string.IsNullOrEmpty(d)) d = Path.Combine(BepInEx.Paths.BepInExRootPath, "AUMapRuntimeShots");
            Directory.CreateDirectory(d);
            var path = Path.Combine(d, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            Log.LogInfo("[autotest] shot " + path);
        }

        static void Done() { Log.LogInfo("[autotest] DONE"); _step = 100; }

        internal static void Tick()
        {
            if (string.IsNullOrEmpty(Mode) || _step >= 100) return;
            _t += Time.unscaledDeltaTime;
            try
            {
                if (Mode == "freeplay") Freeplay();
                else if (Mode == "lobby") Lobby();
                else if (Mode == "host2") Host2();
                else if (Mode == "join") Join();
            }
            catch (Exception e) { Log.LogError($"[autotest] step {_step}: {e}"); _step = 100; }
            if (_t > 400f && _step < 100) { Log.LogError($"[autotest] timeout at step {_step}"); _step = 100; }
        }

        static void Summary()
        {
            var ship = ShipStatus.Instance;
            var root = ship.transform.Find(ShipBuilder.RootName);
            Log.LogInfo($"[autotest] active={MapRegistry.IsActive} map={MapSelection.Name} sha={MapSelection.Sha?.Substring(0, 12)} root={(root != null ? root.childCount : -1)} children"
                + $" doors={ship.AllDoors.Length} consoles={ship.AllConsoles.Length} vents={ship.AllVents.Length} rooms={ship.AllRooms.Length}"
                + $" spawn={ship.InitialSpawnCenter} meeting={ship.MeetingSpawnCenter} radius={ship.SpawnRadius} me={PlayerControl.LocalPlayer.transform.position}"
                + $" mapName={Constants.MapNames[MapRegistry.Id]}");
        }

        static void Freeplay()
        {
            switch (_step)
            {
                case 0: if (InMainMenu && _t > 10f && Ready && Since > 3f) { Runner.StartFreeplay(); Next(); } break;
                case 1: if (InGame && Since > 8f) { Summary(); Shot("freeplay"); Next(); } break;
                case 2: if (Since > 1f) Done(); break;
            }
        }

        static GameOptionsMapPicker Picker => UnityEngine.Object.FindObjectsOfType<GameOptionsMapPicker>().FirstOrDefault();

        static void LogPicker(string label)
        {
            var p = Picker;
            if (p == null) { Log.LogInfo($"[autotest] {label}: picker なし"); return; }
            var cam = Camera.main;
            var bs = p.mapButtons.ToArray().Select(b =>
            {
                var sp = cam.WorldToScreenPoint(b.transform.position);
                return $"{b.MapID}@({sp.x:F0},{sp.y:F0}) s={b.transform.localScale.x:F3}";
            });
            var label2 = p.MapName != null ? p.MapName.transform.parent.Find("AUMapName") : null;
            Log.LogInfo($"[autotest] {label}: selected={p.selectedMapId} optMap={GameOptionsManager.Instance.CurrentGameOptions.MapId} map={MapSelection.Name}"
                + $" image={p.MapImage?.sprite?.name} nameImage={p.MapName?.sprite?.name ?? "-"} label={(label2 != null && label2.gameObject.activeSelf ? label2.GetComponent<TMPro.TextMeshPro>().text : "-")}"
                + $" screen={Screen.width}x{Screen.height} buttons=[{string.Join(" ", bs)}]");
        }

        static void Lobby()
        {
            switch (_step)
            {
                case 0: if (InMainMenu && _t > 10f && Ready && Since > 3f) { HostLocal(); Next(); } break;
                case 1: if (LobbyBehaviour.Instance != null && PlayerControl.LocalPlayer != null && GameStartManager.InstanceExists && Since > 4f) { GameStartManager.Instance.ClickEdit(); Next(); } break;
                case 2: if (GameSettingMenu.Instance != null && Since > 2f) { GameSettingMenu.Instance.ChangeTab(1, false); Next(); } break;
                case 3: if (Since > 2f) { LogPicker("opened"); Shot("lobby_picker"); Next(); } break;
                case 4: if (Since > 1f) { Click(); Next(); } break;
                case 5: if (Since > 1.5f) { LogPicker("custom"); Shot("lobby_custom"); Next(); } break;
                case 6: if (Since > 1f) { Click(MapRegistry.Id, 1); Next(); } break;
                case 7: if (Since > 1.5f) { LogPicker("next"); Shot("lobby_next"); Next(); } break;
                case 8: if (Since > 1f) { Click(2); Next(); } break;
                case 9: if (Since > 1.5f) { LogPicker("polus"); Next(); } break;
                case 10: if (Since > 1f) { Click(MapRegistry.Id, MapLibrary.All.Count - 1); Next(); } break;
                case 11: if (Since > 1.5f) { LogPicker("back"); Shot("lobby_last"); Next(); } break;
                case 12: if (Since > 1f) { GameSettingMenu.Instance?.Close(); Next(); } break;
                case 13: if (Since > 2f) { Shot("lobby_top"); GameStartManager.Instance.ReallyBegin(false); Next(); } break;
                case 14: if (InGame && Since > 10f) { Summary(); Shot("lobby_ingame"); Next(); } break;
                case 15: if (Since > 1f) { LogRole("start"); TestPlay.ChangeRole(false); Next(); } break;
                case 16: if (Since > 3f) { LogRole("toggle"); TestPlay.ChangeRole(true); Next(); } break;
                case 17: if (Since > 3f) { LogRole("next"); Shot("lobby_role"); Next(); } break;
                case 18: if (Since > 1f) Done(); break;
            }
        }

        static void HostLocal()
        {
            // メインメニューにあるのはフリープレイ用の 1 個だけなので、モードを差し替えてローカルの部屋を立てる
            var local = Resources.FindObjectsOfTypeAll<HostLocalGameButton>()[0];
            local.NetworkMode = NetworkModes.LocalGame;
            for (var t = local.transform; t != null; t = t.parent) t.gameObject.SetActive(true);
            local.OnClick();
        }

        static void Host2()
        {
            switch (_step)
            {
                case 0: if (InMainMenu && _t > 10f && Ready && Since > 3f) { HostLocal(); Next(); } break;
                case 1: if (LobbyBehaviour.Instance != null && PlayerControl.LocalPlayer != null && GameStartManager.InstanceExists && Since > 4f) { Log.LogInfo("[autotest] lobby ready, waiting for 2nd player"); Next(); } break;
                case 2: if (PlayerControl.AllPlayerControls.Count >= 2 && Since > 1f) { Log.LogInfo("[autotest] 2nd player joined"); GameStartManager.Instance.ClickEdit(); Next(); } else if (Since > 150f) Done(); break;
                case 3: if (GameSettingMenu.Instance != null && Since > 2f) { GameSettingMenu.Instance.ChangeTab(1, false); Next(); } break;
                case 4: if (Since > 2f) { Click(); Next(); } break;
                case 5: if (Since > 6f) { LogPicker("first"); Log.LogInfo($"[autotest] missing=[{string.Join(", ", MapSelection.Missing())}]"); GameSettingMenu.Instance?.Close(); Next(); } break;
                case 6: if (Since > 2f) { GameStartManager.Instance.ReallyBegin(false); Next(); } break;
                case 7: if (Since > 1f) { Shot("host2_blocked"); Log.LogInfo($"[autotest] after first start: inGame={ShipStatus.Instance != null}"); GameStartManager.Instance.ClickEdit(); Next(); } break;
                case 8: if (GameSettingMenu.Instance != null && Since > 2f) { GameSettingMenu.Instance.ChangeTab(1, false); Next(); } break;
                case 9: if (Since > 2f) { Click(MapRegistry.Id, 1); Next(); } break;
                case 10: if (Since > 6f) { LogPicker("second"); Log.LogInfo($"[autotest] missing=[{string.Join(", ", MapSelection.Missing())}]"); GameSettingMenu.Instance?.Close(); Next(); } break;
                case 11: if (Since > 2f) { GameStartManager.Instance.ReallyBegin(false); Next(); } break;
                case 12: if (InGame && Since > 12f) { Summary(); Shot("host2_ingame"); Next(); } else if (Since > 40f) { Log.LogWarning("[autotest] game did not start"); Done(); } break;
                case 13: if (Since > 1f) Done(); break;
            }
        }

        static void Join()
        {
            switch (_step)
            {
                case 0:
                    if (InMainMenu && _t > 10f && Since > 3f)
                    {
                        var c = AmongUsClient.Instance;
                        c.SetEndpoint("127.0.0.1", 22023, false);
                        c.GameId = 32;
                        c.NetworkMode = NetworkModes.LocalGame;
                        c.MainMenuScene = "MatchMaking";
                        c.OnlineScene = "OnlineGame";
                        c.Connect(InnerNet.MatchMakerModes.Client, null);
                        Log.LogInfo("[autotest] joining local game");
                        Next();
                    }
                    break;
                case 1:
                    if (LobbyBehaviour.Instance != null && PlayerControl.LocalPlayer != null && Since > 3f) { Log.LogInfo("[autotest] joined lobby"); Next(); }
                    else if (Since > 60f) { Log.LogWarning("[autotest] could not join"); Done(); }
                    break;
                case 2:
                    if (InGame) { Next(); break; }
                    if (Since > 5f) { Log.LogInfo($"[autotest] lobby: map={MapSelection.Name} sha={MapSelection.Sha?.Substring(0, 12)} have={MapSelection.Package != null} optMap={GameOptionsManager.Instance.CurrentGameOptions.MapId}"); _mark = _t; }
                    break;
                case 3: if (InGame && Since > 12f) { Summary(); Shot("join_ingame"); Next(); } break;
                case 4: if (Since > 1f) Done(); break;
            }
        }

        /// <summary>追加マップのボタンを押す（ボタンの OnClick を呼ぶ）</summary>
        static void LogRole(string label) => Log.LogInfo($"[autotest] role {label}: {PlayerControl.LocalPlayer.Data.Role.Role} tasks={PlayerControl.LocalPlayer.myTasks.Count}");

        /// <summary>マップ選択のボタンを押す。index は追加マップの何番目か。OnClick を直接呼ぶと、押せないボタンも押せてしまうので、クリックを受ける処理から通す</summary>
        static void Click(int mapId = MapRegistry.Id, int index = 0)
        {
            var b = mapId == MapRegistry.Id ? MapPicker.ButtonAt(index) : Picker?.mapButtons.ToArray().FirstOrDefault(x => x.MapID == mapId);
            if (b == null) { Log.LogWarning("[autotest] 追加マップのボタンがありません"); return; }
            b.Button.ReceiveClickDown();
            b.Button.ReceiveClickUp();
            Log.LogInfo($"[autotest] clicked map button {mapId} #{index}");
        }
    }
}
