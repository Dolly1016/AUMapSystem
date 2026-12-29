using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;

namespace AUMapRuntime
{
    /// <summary>
    /// AUMapEditor で作ったマップ（zip）で遊ぶためのプラグイン。
    /// 追加マップは mapId 6 の 1 つで、どのマップの zip を使うかは、ホストが選んで全員に知らせる（MapSelection）。
    /// いずれ Nebula on the Ship の機能にする。マップを組み立てる処理（Building）は BepInEx の設定や操作に頼らないようにしてある
    /// </summary>
    [BepInPlugin(Id, "AUMap Runtime", "0.1.0")]
    [BepInProcess("Among Us.exe")]
    [BepInIncompatibility("local.research.originalmap")]   // 研究用のプラグインも mapId 6 を使う
    public class Plugin : BasePlugin
    {
        public const string Id = "local.research.aumapruntime";

        /// <summary>マップの zip を置くフォルダー（相対パスなら BepInEx フォルダーから）</summary>
        internal static ConfigEntry<string> MapsFolder;
        /// <summary>メインメニューで押すと、選んでいるマップでフリープレイを始めるキー</summary>
        internal static ConfigEntry<string> FreeplayKey;
        /// <summary>ロビーでホストが押すと、次のマップにするキー</summary>
        internal static ConfigEntry<string> NextMapKey;
        /// <summary>ゲーム中にホストが押すと、自分の役職を替えるキー（インポスター ⇔ クルーメイト、次の役職）</summary>
        internal static ConfigEntry<string> RoleToggleKey, NextRoleKey;
        /// <summary>ゲーム中にホストが押すと、ゲームを終えるキー（NoGameEnd のときの唯一の終え方）</summary>
        internal static ConfigEntry<string> EndGameKey;
        /// <summary>ロビーで 1 人から始められるようにする</summary>
        internal static ConfigEntry<bool> SoloStart;
        /// <summary>勝ち負けの判定でゲームを終えない（EndGameKey でだけ終える）</summary>
        internal static ConfigEntry<bool> NoGameEnd;

        public override void Load()
        {
            AUMapRuntime.Log.Source = base.Log;
            MapsFolder = Config.Bind("General", "MapsFolder", "AUMaps",
                "マップの zip（aumap-render build --zip の出力）を置くフォルダー。相対パスなら BepInEx フォルダーから。");
            FreeplayKey = Config.Bind("Keys", "Freeplay", "LeftShift+M",
                "メインメニューで押すと、選んでいるマップ（無ければ最初のマップ）でフリープレイを始める。'+' 区切りで KeyCode 名を並べる。空にすると無効。");
            NextMapKey = Config.Bind("Keys", "NextMap", "LeftShift+M",
                "ロビーでホストが押すと、次のマップにする。'+' 区切りで KeyCode 名を並べる。空にすると無効。");
            RoleToggleKey = Config.Bind("Keys", "RoleToggle", "LeftShift+I",
                "ゲーム中にホストが押すと、自分の役職をインポスターとクルーメイトで切り替える。'+' 区切りで KeyCode 名を並べる。空にすると無効。");
            NextRoleKey = Config.Bind("Keys", "NextRole", "LeftShift+U",
                "ゲーム中にホストが押すと、自分の役職を次の役職にする。'+' 区切りで KeyCode 名を並べる。空にすると無効。");
            EndGameKey = Config.Bind("Keys", "EndGame", "LeftShift+F10",
                "ゲーム中にホストが押すと、ゲームを終える。'+' 区切りで KeyCode 名を並べる。空にすると無効。");
            SoloStart = Config.Bind("Test", "SoloStart", false,
                "true なら、ロビーで 1 人から始められる。");
            NoGameEnd = Config.Bind("Test", "NoGameEnd", false,
                "true なら、勝ち負けの判定（全滅・人数・タスク・サボタージュ）でゲームを終えない。Keys.EndGame を押したときだけ終える。");

            ClassInjector.RegisterTypeInIl2Cpp<Runner>();
            ClassInjector.RegisterTypeInIl2Cpp<MinigameImages>();
            new Harmony(Id).PatchAll();
            AddComponent<Runner>();
            MapLibrary.Refresh();
            AUMapRuntime.Log.LogInfo($"AUMapRuntime loaded: mapId={MapRegistry.Id} maps={MapLibrary.All.Count} folder={MapLibrary.Folder}");
        }
    }
}
