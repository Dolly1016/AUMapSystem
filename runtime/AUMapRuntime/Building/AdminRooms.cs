using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// 部屋（ゲームの部屋名・アドミン）。マップ全体の部屋の一覧（Rooms.json。部屋を割り当てた所がアドミンに映る。
    /// 割り当てない所は、どの部屋でもない）から、PlainShipRoom（範囲 = トリガーの PolygonCollider2D）を作り、
    /// ShipStatus の AllRooms / FastRooms に登録する。アドミン（MapCountOverlay）は FastRooms[RoomType].roomArea に重なるプレイヤーを数えるので、
    ///   アドミンに映る区画を合わせた形 → FastRooms に入れる部屋（アドミンで数える）
    ///   映らない区画を合わせた形     → AllRooms にだけ入れる部屋（画面下の部屋名だけ）
    /// を、同じ RoomId で別々に作る。ミニマップのアドミンの表示（CounterArea）は MinimapLoader が部屋ごとに作る。
    /// </summary>
    internal static class AdminRooms
    {
        internal sealed class Room
        {
            internal string Name, Label;
            internal SystemTypes Type;
            internal Vector2 Center;
            /// <summary>アドミンの人数を出す所（ワールド座標）。無ければ Center から決める（MinimapLoader.CountOffset）</summary>
            internal Vector2? CountAt;
            internal PlainShipRoom Counted;   // アドミンで数える部屋（無ければ null）
        }

        internal static readonly List<Room> Loaded = new();
        static readonly List<PlainShipRoom> _created = new();
        static int _layer = -1;

        internal static void Clear()
        {
            Loaded.Clear();
            _created.Clear();
            _layer = -1;
        }

        static float F(object v) => (float)(double)v;

        /// <summary>
        /// マップ全体の部屋の一覧（Rooms.json）を読んで、map の下に部屋を作る。部屋 1 つに 1 つの PlainShipRoom（いくつかの建物にまたがってよい）。
        /// labelAt はミニマップの部屋名の位置、countAt はアドミンの人数の位置（どちらもワールド座標）
        /// </summary>
        internal static void LoadMap(Transform map, string path, ShipStatus ship)
        {
            if (!MapFiles.Exists(path)) { Log.LogWarning($"admin: {path} がありません"); return; }
            var d = (Dictionary<string, object>)MiniJson.Parse(MapFiles.ReadText(path));
            if (!d.TryGetValue("rooms", out var list)) return;
            if (_layer < 0) _layer = RoomAreaLayer(ship);
            foreach (Dictionary<string, object> r in (List<object>)list)
            {
                var name = (string)r["name"];
                var typeName = r["systemType"] as string;
                if (string.IsNullOrEmpty(typeName) || !CustomTypes.TryParseSystemType(typeName, out SystemTypes type))
                {
                    Log.LogWarning($"admin: {name} の systemType '{typeName}' は SystemTypes にありません");
                    continue;
                }
                if (Loaded.Any(x => x.Type == type))
                    Log.LogWarning($"admin: {name} の systemType {type} は別の部屋でも使われています（アドミンでは後の部屋が数えられます）");
                var la = (List<object>)r["labelAt"];
                var room = new Room
                {
                    Name = name, Label = r.TryGetValue("label", out var l) ? (string)l : name, Type = type, Center = new Vector2(F(la[0]), F(la[1])),
                    CountAt = r.TryGetValue("countAt", out var ca) && ca is List<object> cl ? new Vector2(F(cl[0]), F(cl[1])) : null,
                };
                room.Counted = Make(map, $"ShipRoom_{name}", type, (List<object>)r["admin"]);
                Loaded.Add(room);
                Log.LogInfo($"admin: room {name} ({type}) counted={(room.Counted != null)} label={room.Center} count={room.CountAt}");
            }
        }

        static PlainShipRoom Make(Transform root, string goName, SystemTypes type, List<object> paths)
        {
            if (paths == null || paths.Count == 0) return null;
            var go = new GameObject(goName) { layer = _layer };
            go.transform.SetParent(root, false);
            var col = go.AddComponent<PolygonCollider2D>();
            col.isTrigger = true;
            col.pathCount = paths.Count;
            for (int i = 0; i < paths.Count; i++)
                col.SetPath(i, new Il2CppStructArray<Vector2>(((List<object>)paths[i]).Select(p => { var q = (List<object>)p; return new Vector2(F(q[0]), F(q[1])); }).ToArray()));
            var room = go.AddComponent<PlainShipRoom>();
            room.RoomId = type;
            room.roomArea = col;
            _created.Add(room);
            return room;
        }

        /// <summary>土台の船の部屋の範囲と同じレイヤ（無ければ Default）。Ship レイヤに置くと当たり判定の線の検査に引っ掛かる</summary>
        static int RoomAreaLayer(ShipStatus ship)
        {
            foreach (var r in ship.AllRooms)
                if (r != null && r.roomArea != null) { Log.LogInfo($"admin: roomArea layer = {LayerMask.LayerToName(r.roomArea.gameObject.layer)}"); return r.roomArea.gameObject.layer; }
            return 0;
        }

        /// <summary>作った部屋を ShipStatus に登録する（AllRooms に足し、FastRooms はアドミンで数える部屋で上書き）</summary>
        internal static void Register(ShipStatus ship)
        {
            if (_created.Count == 0) return;
            ship.AllRooms = new Il2CppReferenceArray<PlainShipRoom>(ship.AllRooms.ToArray().Concat(_created).ToArray());
            foreach (var r in Loaded)
            {
                if (r.Counted == null) continue;
                if (ship.FastRooms.ContainsKey(r.Type)) ship.FastRooms[r.Type] = r.Counted;
                else ship.FastRooms.Add(r.Type, r.Counted);
            }
            Log.LogInfo($"admin: registered rooms={Loaded.Count} (AllRooms={ship.AllRooms.Length})");
        }
    }
}
