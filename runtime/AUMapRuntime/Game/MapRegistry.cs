using System.Linq;

namespace AUMapRuntime
{
    /// <summary>追加マップ（mapId 6）の登録と、「いま追加マップで遊んでいるか」の判定</summary>
    internal static class MapRegistry
    {
        /// <summary>追加マップの mapId（バニラは 0〜5）</summary>
        internal const byte Id = 6;
        /// <summary>土台にするバニラのマップ（Skeld）。ShipStatus・会議・追放の演出はこのマップの物を使う</summary>
        internal const byte BaseId = 0;

        /// <summary>
        /// AmongUsClient.ShipPrefabs[mapId] から船が作られるので、追加マップの所に土台マップの参照を置く。
        /// 作られた船は ShipStatus.Awake の後で ShipBuilder が作り替える。mapId で引くマップの名前（Constants.MapNames）も伸ばす
        /// </summary>
        internal static void Register(AmongUsClient client)
        {
            var prefabs = client.ShipPrefabs;
            if (prefabs == null || prefabs.Count <= BaseId) { Log.LogError($"ShipPrefabs が想定外です (count={prefabs?.Count})"); return; }
            while (prefabs.Count <= Id) prefabs.Add(prefabs[BaseId]);
            if (prefabs.Count != Id + 1) Log.LogWarning($"ShipPrefabs.Count={prefabs.Count}: mapId {Id} に別のマップがあるかもしれません");
            var names = Constants.MapNames;
            if (names != null && names.Length <= Id)
            {
                var list = names.ToList();
                while (list.Count <= Id) list.Add(Texts.DefaultMapName);
                Constants.MapNames = list.ToArray();
            }
            UpdateName();
            Log.LogInfo($"registered mapId={Id} (ShipPrefabs={prefabs.Count}, MapNames={Constants.MapNames.Length})");
        }

        /// <summary>
        /// マップの名前（Constants.MapNames[6]）を、選んでいるマップの名前にする。
        /// 配列の要素だけを書き換えると、入れた文字列がゲームの GC に回収されて別の文字列になる（実測: 「開始まであと2」になった）ので、配列ごと入れ替える
        /// </summary>
        internal static void UpdateName()
        {
            var names = Constants.MapNames;
            if (names == null || names.Length <= Id) return;
            var list = names.ToList();
            list[Id] = MapSelection.Name ?? Texts.DefaultMapName;
            Constants.MapNames = list.ToArray();
        }

        /// <summary>これから作られる／作られた船が追加マップの物か（オプションの mapId で判定）</summary>
        internal static bool IsSelected()
        {
            var client = AmongUsClient.Instance;
            if (client == null) return false;
            if (client.NetworkMode == NetworkModes.FreePlay) return client.TutorialMapId == Id;
            var opts = GameOptionsManager.Instance?.CurrentGameOptions;
            return opts != null && opts.MapId == Id;
        }

        /// <summary>いまの ShipStatus が追加マップとして作り替えた物か</summary>
        internal static bool IsActive => ShipBuilder.Current != null && ShipStatus.Instance != null
            && ShipBuilder.Current.Pointer == ShipStatus.Instance.Pointer;
    }
}
