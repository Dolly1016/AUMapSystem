using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace AUMapRuntime
{
    /// <summary>
    /// ゲームのマップの船（ShipStatus のプレハブ）の控え。タスク・ミニゲーム・サボタージュ・ベント・扉の部品は、マップを組み立てるときにここからもらう。
    /// Nebula on the Ship の VanillaAsset.MapAsset と同じ方法: タイトル画面で 1 つずつ順に読み込み、解放しない（Nebula に入れるときは MapAsset に替えられる）。
    /// 組み立ての中では読み込まない。船の Awake は読み込みの完了の処理の中で呼ばれるので、そこで待つと、船がもう 1 つ作られ、作りかけの船で試合が始まる（実測）
    /// </summary>
    internal static class VanillaShips
    {
        /// <summary>Skeld・Mira・Polus・Airship・Fungle（3 は左右を反転した Skeld なので使わない）</summary>
        static readonly int[] Ids = { 0, 1, 2, 4, 5 };
        static readonly Dictionary<int, ShipStatus> _ships = new();
        static AsyncOperationHandle<GameObject> _handle;
        static bool _loading;
        static int _next;

        /// <summary>控えた船。まだ無ければ null（待たない）</summary>
        internal static ShipStatus Get(int mapId)
        {
            if (_ships.TryGetValue(mapId, out var s) && s != null) return s;
            Log.LogError($"ships: mapId {mapId} の船の控えがありません");
            return null;
        }

        /// <summary>毎フレーム: 読み込みを進める</summary>
        internal static void Tick()
        {
            if (_next >= Ids.Length) return;
            if (!_loading) { Start(); return; }
            if (_handle.IsDone) Keep();
        }

        /// <summary>残りを全部読み込み終わるまで待つ。試合を始める直前に、ボタンやキーの処理から呼ぶ（組み立ての中から呼ばない）</summary>
        internal static void Finish()
        {
            while (_next < Ids.Length)
            {
                if (!_loading && !Start()) return;
                if (!_handle.IsDone) _handle.WaitForCompletion();
                Keep();
            }
        }

        static bool Start()
        {
            var prefabs = AmongUsClient.Instance == null ? null : AmongUsClient.Instance.ShipPrefabs;
            if (prefabs == null || prefabs.Count <= Ids.Max()) return false;
            _handle = Addressables.LoadAssetAsync<GameObject>(prefabs[Ids[_next]].RuntimeKey);
            return _loading = true;
        }

        static void Keep()
        {
            var id = Ids[_next++];
            _loading = false;
            var go = _handle.Result;
            var ship = go == null ? null : go.GetComponent<ShipStatus>();
            if (ship == null) Log.LogError($"ships: mapId {id} の船を読み込めません");
            else _ships[id] = ship;
            if (_next == Ids.Length) Log.LogInfo($"ships: 控え {string.Join(", ", _ships.Select(kv => $"{kv.Key}={kv.Value.name}"))}");
        }
    }
}
