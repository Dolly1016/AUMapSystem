using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// tools/minimap_builder.py が出力したミニマップ（Minimap.json + Minimap.png）を読み込み、追加マップのミニマップにする。
    ///   - 生成時（Load）: 画像をスプライトにし、ShipStatus.MapScale を合わせる
    ///   - ミニマップを開くとき（MapBehaviour.Awake の後、Apply）: 土台（Skeld）のミニマップの背景を差し替え、
    ///     Skeld の部屋名とサボタージュのボタンを隠し、自分の部屋名と、扉のサボタージュのボタン（doorButtons）を置く
    /// 画像は Polus などと同じ「着色用のマスク」なので、背景のマテリアル（MapMat / Unlit/MapShader）と ColorControl が
    /// 通常時は青、サボタージュ時は赤に着色する。
    /// </summary>
    internal static class MinimapLoader
    {
        internal const string FileName = "Minimap.json";

        internal static Sprite Sprite;
        static float _mapScale;
        static readonly List<(string text, string systemType, Vector2 world)> _labels = new();
        /// <summary>扉のサボタージュのボタン（部屋の種類と、ワールド座標の位置）</summary>
        static readonly List<(string systemType, Vector2 world)> _doorButtons = new();

        /// <summary>サボタージュのボタン（種類と、ワールド座標の位置）</summary>
        static readonly List<(string kind, Vector2 world)> _sabotageButtons = new();

        static float F(object v) => (float)(double)v;

        internal static void Load(ShipStatus ship, string dir, string fileName = null)
        {
            if (Sprite != null) { UnityEngine.Object.Destroy(Sprite.texture); UnityEngine.Object.Destroy(Sprite); }
            Sprite = null;
            _labels.Clear();
            _doorButtons.Clear();
            _sabotageButtons.Clear();
            var path = Path.Combine(dir ?? "", fileName ?? FileName);
            if (!MapFiles.Exists(path)) { Log.LogInfo($"minimap: {path} がありません（ミニマップは開けません）"); return; }
            try
            {
                var d = (Dictionary<string, object>)MiniJson.Parse(MapFiles.ReadText(path));
                var size = (List<object>)d["size"];
                var origin = (List<object>)d["origin"];
                float ppu = F(d["ppu"]), w = F(size[0]), h = F(size[1]);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "AUMapMinimap" };
                ImageConversion.LoadImage(tex, MapFiles.ReadBytes(Path.Combine(dir, (string)d["image"])));
                tex.wrapMode = TextureWrapMode.Clamp;
                // ピボット = ワールド原点の画素（画像の y は下向きなので反転）
                var pivot = new Vector2(F(origin[0]) / w, 1f - F(origin[1]) / h);
                Sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), pivot, ppu);
                Sprite.name = "AUMapMinimap";
                // ミニマップを開くまでは、シーンのどこからも使われない。印が無いと、その間に Unity が消す（消えるとミニマップが開かない。実測）
                tex.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                Sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                _mapScale = F(d["mapScale"]);
                ship.MapScale = _mapScale;
                foreach (Dictionary<string, object> l in (List<object>)d["labels"])
                {
                    var wpos = (List<object>)l["world"];
                    _labels.Add(((string)l["text"], l.TryGetValue("systemType", out var st) ? st as string : null, new Vector2(F(wpos[0]), F(wpos[1]))));
                }
                if (d.TryGetValue("doorButtons", out var dbs))
                    foreach (Dictionary<string, object> b in (List<object>)dbs)
                    {
                        var wpos = (List<object>)b["world"];
                        _doorButtons.Add(((string)b["systemType"], new Vector2(F(wpos[0]), F(wpos[1]))));
                    }
                if (d.TryGetValue("sabotageButtons", out var sbs))
                    foreach (Dictionary<string, object> b in (List<object>)sbs)
                    {
                        var wpos = (List<object>)b["world"];
                        _sabotageButtons.Add(((string)b["kind"], new Vector2(F(wpos[0]), F(wpos[1]))));
                    }
                Log.LogInfo($"minimap: {tex.width}x{tex.height}px mapScale={_mapScale} labels={_labels.Count} doorButtons={_doorButtons.Count}");
            }
            catch (Exception e) { Sprite = null; Log.LogError($"minimap: {path} を読めません: {e.Message}"); }
        }

        internal static void Apply(MapBehaviour map)
        {
            var ship = ShipStatus.Instance;
            var here = map.HerePoint.transform.parent;   // ワールド / MapScale がこの座標系での位置になる
            float flip = Mathf.Sign(ship.transform.localScale.x);

            // 背景を差し替え、1 単位 = HerePoint の親の座標系の 1 単位 になるよう置く
            SpriteRenderer bg = null;
            foreach (var r in map.GetComponentsInChildren<SpriteRenderer>(true))
                if (r.name == "Background") { bg = r; break; }
            if (bg == null) { Log.LogWarning("minimap: Background がありません"); return; }
            var originalCenter = bg.bounds.center; // 土台の絵の中心（画面の中央に来るように作られている）
            bg.sprite = Sprite;
            var t = bg.transform;
            var pl = t.parent != null ? t.parent.lossyScale : Vector3.one;
            t.localScale = new Vector3(here.lossyScale.x / pl.x * flip, here.lossyScale.y / pl.y, 1f);
            var o = here.TransformPoint(Vector3.zero);
            t.position = new Vector3(o.x, o.y, t.position.z);
            // 土台では原点が絵の中心からずれている（Skeld は右に 0.54、上に 1.25）。自分の絵の中心が元の絵の中心に来るよう、
            // 背景と HerePoint の親（現在地の印の座標系）をまとめて平行移動する
            var delta = originalCenter - bg.bounds.center;
            delta.z = 0f;
            t.position += delta;
            here.position += delta;

            // サボタージュのボタン（土台の部屋のもの）を隠す
            if (map.infectedOverlay != null)
                for (int i = 0; i < map.infectedOverlay.transform.childCount; i++)
                    map.infectedOverlay.transform.GetChild(i).gameObject.SetActive(false);

            // 土台の部屋名を隠し、その 1 つを複製して自分の部屋名にする
            TMPro.TextMeshPro template = null;
            for (int i = 0; i < map.transform.childCount; i++)
            {
                var c = map.transform.GetChild(i);
                if (!c.name.StartsWith("RoomNames")) continue;
                if (template == null) template = c.GetComponentInChildren<TMPro.TextMeshPro>(true);
                c.gameObject.SetActive(false);
            }
            if (template != null)
            {
                var parent = new GameObject("AUMapRoomNames").transform;
                parent.SetParent(map.transform, false);
                foreach (var (text0, systemType, world) in _labels)
                {
                    var go = UnityEngine.Object.Instantiate(template.gameObject, parent);
                    // 翻訳で文字を書き換える部品を外す（Start より前に消える）
                    foreach (var comp in go.GetComponents<Component>())
                        if (comp.GetIl2CppType().Name.Contains("Translat")) UnityEngine.Object.Destroy(comp);
                    var tmp = go.GetComponent<TMPro.TextMeshPro>();
                    // 部屋の種類があれば、その訳（ゲームの言語の部屋名。マップ定義で足した種類も訳す）。無ければ JSON の文字
                    var text = CustomTypes.TryParseSystemType(systemType, out var type) ? TranslationController.Instance.GetString(type) : text0;
                    if (string.IsNullOrEmpty(text) || text == "STRMISS") text = text0;
                    go.name = text0;
                    tmp.text = text;
                    var p = here.TransformPoint(new Vector3(world.x / _mapScale * flip, world.y / _mapScale, 0f));
                    go.transform.position = new Vector3(p.x, p.y, template.transform.position.z);
                    go.SetActive(true);
                }
            }
            ApplyCountAreas(map, here, flip);
            ApplyDoorButtons(map, here, flip);
            ApplySabotageButtons(map, here, flip);
            Log.LogInfo($"minimap: applied to {map.name} (labels={_labels.Count})");
        }

        /// <summary>
        /// 扉のサボタージュのボタン: 土台の部屋（MapRoom）のうち扉のボタンを持つ物を 1 つ複製し、部屋の種類と位置を変える。
        /// ボタンを押すと MapRoom.SabotageDoors（複製の中のボタンの OnClick は、複製した MapRoom を指す）が RpcCloseDoorsOfType を送る。
        /// 扉のボタン以外（照明などの特別なサボタージュ）は隠す。InfectedOverlay.rooms を作った物だけにする（待ち時間の表示も、これで更新される）
        /// </summary>
        static void ApplyDoorButtons(MapBehaviour map, Transform here, float flip)
        {
            var overlay = map.infectedOverlay;
            if (overlay == null) return;
            MapRoom template = null;
            foreach (var r in overlay.rooms) if (r != null && r.door != null) { template = r; break; }
            var list = new List<MapRoom>();
            if (template == null) { if (_doorButtons.Count > 0) Log.LogWarning("minimap: 扉のボタンを持つ土台の部屋がありません"); }
            else
                foreach (var (systemType, world) in _doorButtons)
                {
                    if (!CustomTypes.TryParseSystemType(systemType, out var type)) { Log.LogWarning($"minimap: 扉のボタンの部屋 {systemType} は SystemTypes にありません"); continue; }
                    var go = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
                    go.name = "DoorButton_" + systemType;
                    var mr = go.GetComponent<MapRoom>();
                    mr.room = type;
                    mr.Parent = overlay;
                    // 扉のボタンだけを出す
                    for (int i = 0; i < go.transform.childCount; i++)
                    {
                        var c = go.transform.GetChild(i);
                        c.gameObject.SetActive(mr.door != null && (c == mr.door.transform || mr.door.transform.IsChildOf(c)));
                    }
                    var p = here.TransformPoint(new Vector3(world.x / _mapScale * flip, world.y / _mapScale, 0f));
                    var dt = mr.door.transform;
                    dt.position = new Vector3(p.x, p.y, dt.position.z);
                    go.SetActive(true);
                    list.Add(mr);
                }
            overlay.rooms = list.ToArray();
            Log.LogInfo($"minimap: door buttons = {string.Join(", ", list.Select(r => r.room.ToString()))}");
        }

        /// <summary>
        /// サボタージュのボタン: 種類ごとに、そのボタンを持つ船（SabotageLoader の mapId の船）のミニマップの部屋（MapRoom）を複製し、ボタンだけを出す。
        /// 押したときの動き（MapRoom.SabotageReactor など）と待ち時間の表示は、もとのボタンの物。大きさは土台のボタンにそろえる
        /// </summary>
        static void ApplySabotageButtons(MapBehaviour map, Transform here, float flip)
        {
            var overlay = map.infectedOverlay;
            if (overlay == null || _sabotageButtons.Count == 0) return;
            float height = 0f;
            var list = overlay.rooms.ToList();
            foreach (var (kind, world) in _sabotageButtons)
            {
                var e = SabotageLoader.Loaded.FirstOrDefault(x => x.Kind == kind);
                if (e == null) continue;
                // コミュのボタンはどの復旧方法でも同じ。Mira ではなく Skeld の物を使う
                var prefab = VanillaShips.Get(kind == "comms" ? 0 : e.MapId)?.MapPrefab;
                var template = prefab == null ? null : prefab.infectedOverlay.rooms.FirstOrDefault(r => r != null && r.special != null && (r.room == e.System || kind == "heli"));
                if (template == null) { Log.LogWarning($"minimap: サボタージュのボタン {kind} がありません"); continue; }
                var go = UnityEngine.Object.Instantiate(template.gameObject, overlay.transform);
                go.name = "SabotageButton_" + kind;
                go.transform.localPosition = Vector3.zero;
                var mr = go.GetComponent<MapRoom>();
                mr.room = e.System;
                mr.door = null;
                mr.Parent = overlay;
                for (int i = 0; i < go.transform.childCount; i++)
                {
                    var c = go.transform.GetChild(i);
                    c.gameObject.SetActive(c == mr.special.transform || mr.special.transform.IsChildOf(c));
                }
                go.SetActive(true);
                var st = mr.special.transform;
                float own = mr.special.bounds.size.y;
                if (height <= 0f) height = own;
                else if (own > 0f) st.localScale *= height / own;
                var p = here.TransformPoint(new Vector3(world.x / _mapScale * flip, world.y / _mapScale, 0f));
                st.position = new Vector3(p.x, p.y, st.position.z);
                list.Add(mr);
            }
            overlay.rooms = list.ToArray();
            Log.LogInfo($"minimap: sabotage buttons = {string.Join(", ", _sabotageButtons.Select(b => b.kind))}");
        }

        /// <summary>
        /// アドミンの人数を出す所（ミニマップでの部屋名からのずれ）。CounterArea.UpdateCount は各行をこの位置を中心に
        /// 中央揃えで並べる（2 行目以降は上に積む）ので、横は部屋名と同じ（0）にして、部屋名の真下に置く
        /// </summary>
        internal static Vector2 CountOffset = new(0f, -0.28f);

        /// <summary>
        /// アドミン（MapCountOverlay）の数える部屋（CounterArea）を、追加マップの部屋（AdminRooms）ごとに作り直す。
        /// 土台の CounterArea を 1 つ複製して RoomType と位置を変え、土台のものは隠して数える対象（CountAreas）から外す
        /// </summary>
        static void ApplyCountAreas(MapBehaviour map, Transform here, float flip)
        {
            var overlay = map.countOverlay;
            if (overlay == null || overlay.CountAreas == null || overlay.CountAreas.Length == 0) { Log.LogWarning("minimap: CountOverlay がありません"); return; }
            var template = overlay.CountAreas[0];
            foreach (var a in overlay.CountAreas) a.gameObject.SetActive(false);
            var list = new List<CounterArea>();
            foreach (var r in AdminRooms.Loaded)
            {
                if (r.Counted == null) continue;                      // アドミンに映る区画が無い部屋
                var go = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
                go.name = "Count_" + r.Name;
                var area = go.GetComponent<CounterArea>();
                area.RoomType = r.Type;
                // 人数の位置: 書いてあればその所（ワールド座標）、無ければ部屋名の少し下
                var p = r.CountAt is Vector2 at
                    ? here.TransformPoint(new Vector3(at.x / _mapScale * flip, at.y / _mapScale, 0f))
                    : here.TransformPoint(new Vector3(r.Center.x / _mapScale * flip + CountOffset.x, r.Center.y / _mapScale + CountOffset.y, 0f));
                go.transform.position = new Vector3(p.x, p.y, template.transform.position.z);
                go.SetActive(true);
                list.Add(area);
            }
            overlay.CountAreas = list.ToArray();
            Log.LogInfo($"minimap: count areas = {string.Join(", ", list.Select(a => a.RoomType.ToString()))}");
        }
    }
}
