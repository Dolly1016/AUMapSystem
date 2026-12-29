using System.Collections.Generic;
using AUMapSystem.Core;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// room_builder の出力の doors に、Polus の扉（PlainDoor）を複製して置く。
    /// Polus の船のプレハブを Addressables で読み込み（インスタンスは作らない）、扉の部品だけを複製する。
    ///
    /// 置き方（Polus の素材の実測から。扉の絵を基準に合わせる。当たり判定の箱は絵の中央にないので基準にしない）:
    ///   水平な壁（front, Electrical/BottomDoor を複製）: 絵の左右を開口の両端（±0.01）に、上下を壁の厚み + 高さに合わせる。
    ///     南の壁なら床の縁 y0 〜 外壁面の下端 y0 − T − H、北の壁なら y0 〜 y0 + H + T。
    ///   垂直な壁（side, Office/RightDoor を複製）: 開いた絵・閉じた絵の上端を開口の上端 + H（開口の上に見える壁の端の面の上端）に、
    ///     閉じた絵の下端を開口の下端 − 0.05 に合わせる。横は壁の厚みの中央。
    ///   閉じたときの当たり判定の箱と影の線は、開口の両端より外まで引き直す（壁側の判定・影と隙間ができないように）。
    ///   前後関係: 南北の扉は z 厳格（ZStrict）。扉の絵の中心の y（+ 扉の種類の zOffset）より下にいるプレイヤーが手前に描かれる。
    ///     東西の扉は Polus と同じく常にプレイヤーより奥（z = 1）。
    ///   閉じたときの当たり判定・影の下端は、出力に colliderFrom があればそこ（区画の境界の垂直な扉。壁を開口より下まで抜いている）。
    ///   機能的でない扉（"functional": false）: 同じ位置・大きさに、開いた扉の絵だけを置く（当たり判定・影・開け閉めは無し）。
    /// </summary>
    internal static class DoorPlacer
    {
        const int PolusMapId = 2;
        const string FrontDoorPath = "Electrical/BottomDoor";
        const string SideDoorPath = "Office/RightDoor";

        static GameObject _polus;

        /// <summary>置いた扉（デバッグ用の開け閉めに使う）</summary>
        internal static readonly List<PlainDoor> Doors = new();

        /// <summary>機能的な扉と、開け方が auto（10 秒で開く）か。扉のサボタージュで ShipStatus.AllDoors に並べる（DoorSabotage）</summary>
        internal static readonly List<(PlainDoor Door, bool Auto, float CloseSeconds)> Functional = new();

        /// <summary>マップを作り直す前に、前のマップの扉を忘れる</summary>
        internal static void Clear()
        {
            Doors.Clear();
            Functional.Clear();
            DoorPictures.Clear();
        }

        /// <summary>扉のミニゲーム（Polus の扉の DoorConsole の MinigamePrefab）。扉の部品に DoorConsole が無ければ、これで足す</summary>
        static Minigame DoorMinigame()
        {
            foreach (var c in Polus().GetComponentsInChildren<DoorConsole>(true))
                if (c.MinigamePrefab != null) return c.MinigamePrefab;
            return null;
        }

        static GameObject Polus()
        {
            if (_polus != null) return _polus;
            _polus = VanillaShips.Get(PolusMapId)?.gameObject;
            Log.LogInfo($"doors: loaded {(_polus != null ? _polus.name : "null")} for door templates");
            return _polus;
        }

        static float F(object v) => (float)(double)v;

        /// <summary>水平な壁の扉の絵を、開口の両端からこれだけ外へはみ出させる（壁の切り口を覆う）</summary>
        const float EdgeOverlap = 0.01f;
        /// <summary>横向きの扉の閉じた絵を、開口の下端からこれだけ下へ伸ばす（Polus は約 0.06）</summary>
        const float SideBottomOverlap = 0.05f;
        /// <summary>閉じたときの当たり判定・影を開口の両端からはみ出させる量</summary>
        const float ColliderMargin = 0.05f, ShadowMargin = 0.1f;

        /// <summary>スプライトの範囲を、扉の座標系（縮尺 1、反転を考慮）で返す</summary>
        static Rect LocalRect(SpriteRenderer sr, Sprite sp)
        {
            var b = sp.bounds;
            float x0 = b.min.x, x1 = b.max.x, y0 = b.min.y, y1 = b.max.y;
            if (sr.flipX) { var t = x0; x0 = -x1; x1 = -t; }
            if (sr.flipY) { var t = y0; y0 = -y1; y1 = -t; }
            return Rect.MinMaxRect(x0, y0, x1, y1);
        }

        /// <summary>
        /// アニメーションの最後のコマを扉に当てて、そのときの絵を返す（閉じきった絵・開ききった絵を測るため）。
        /// 閉じた絵のスプライトはアニメーションが再生されるまで読み込まれないことがあり、名前で探すと見つからなかった（実測）。
        /// </summary>
        static Sprite SampleLastFrame(GameObject go, AnimationClip clip, SpriteRenderer sr)
        {
            if (clip == null) return null;
            clip.SampleAnimation(go, clip.length);
            return sr.sprite;
        }

        /// <summary>BoxCollider2D をワールド座標の範囲に合わせる（null の軸はそのまま）</summary>
        static void FitBox(BoxCollider2D box, float? xMin, float? xMax, float? yMin, float? yMax)
        {
            if (box == null) return;
            var t = box.transform;
            Vector2 c = t.TransformPoint(box.offset);
            var ls = t.lossyScale;
            float w = Mathf.Abs(box.size.x * ls.x), h = Mathf.Abs(box.size.y * ls.y);
            float x0 = xMin ?? c.x - w / 2f, x1 = xMax ?? c.x + w / 2f;
            float y0 = yMin ?? c.y - h / 2f, y1 = yMax ?? c.y + h / 2f;
            box.offset = t.InverseTransformPoint(new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, t.position.z));
            box.size = new Vector2((x1 - x0) / Mathf.Abs(ls.x), (y1 - y0) / Mathf.Abs(ls.y));
        }

        /// <summary>閉じたときの影の線（EdgeCollider2D）を、horizontal なら x、そうでなければ y の範囲 [a, b] に引き直す</summary>
        static void FitShadow(Collider2D shadow, bool horizontal, float a, float b)
        {
            var e = shadow != null ? shadow.TryCast<EdgeCollider2D>() : null;
            if (e == null) { Log.LogWarning("doors: 扉の影が EdgeCollider2D ではないので調整しません"); return; }
            var t = e.transform;
            var pts = e.points;
            Vector2 mid = Vector2.zero;
            foreach (var p in pts) mid += (Vector2)t.TransformPoint(p + e.offset);
            mid /= pts.Length;
            Vector3 w0 = horizontal ? new Vector3(a, mid.y, 0f) : new Vector3(mid.x, a, 0f);
            Vector3 w1 = horizontal ? new Vector3(b, mid.y, 0f) : new Vector3(mid.x, b, 0f);
            e.points = new[] { (Vector2)t.InverseTransformPoint(w0) - e.offset, (Vector2)t.InverseTransformPoint(w1) - e.offset };
        }

        /// <summary>画像を切り替えるドアの部品の、画像だけの物</summary>
        static GameObject Pictures(Transform template)
        {
            var image = template.GetComponent<SpriteRenderer>();
            var go = new GameObject { layer = template.gameObject.layer };
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sharedMaterial = image.sharedMaterial;
            sr.color = image.color;
            sr.sortingLayerID = image.sortingLayerID;
            sr.sortingOrder = image.sortingOrder;
            return go;
        }

        /// <summary>置き終わったドア go と同じ所に、開いた画像と閉じた画像を切り替えるドア（StaticDoor）を作る。body は閉じたときにふさぐ範囲</summary>
        static StaticDoor MakeStatic(GameObject go, SpriteRenderer sr, Sprite open, Sprite closed, Rect body, bool horizontal, bool shadow)
        {
            var made = new GameObject(go.name) { layer = go.layer };
            made.transform.SetParent(go.transform.parent, false);
            made.transform.localScale = go.transform.localScale;
            made.transform.position = go.transform.position;
            var image = made.AddComponent<SpriteRenderer>();
            image.sharedMaterial = sr.sharedMaterial;
            image.flipX = sr.flipX; image.flipY = sr.flipY; image.color = sr.color;
            image.sortingLayerID = sr.sortingLayerID; image.sortingOrder = sr.sortingOrder;
            var box = made.AddComponent<BoxCollider2D>();
            box.size = Vector2.one;
            FitBox(box, body.xMin, body.xMax, body.yMin, body.yMax);
            if (shadow)
            {
                var line = new GameObject("Shadow") { layer = LayerMask.NameToLayer("Shadow") };
                line.transform.SetParent(made.transform, false);
                Vector2 a = horizontal ? new Vector2(body.xMin - ShadowMargin, body.center.y) : new Vector2(body.center.x, body.yMin - ShadowMargin);
                Vector2 b = horizontal ? new Vector2(body.xMax + ShadowMargin, body.center.y) : new Vector2(body.center.x, body.yMax + ShadowMargin);
                line.AddComponent<EdgeCollider2D>().points = new[] { (Vector2)line.transform.InverseTransformPoint(a), (Vector2)line.transform.InverseTransformPoint(b) };
            }
            var door = made.AddComponent<StaticDoor>();
            door.OpenDoorImage = open;
            door.CloseDoorImage = closed;
            door.SetOpen(false);
            return door;
        }

        /// <summary>出力の doors の 1 つ</summary>
        sealed class Written
        {
            readonly Dictionary<string, object> d;
            public readonly bool Front;
            public readonly string Side, Path;
            /// <summary>ドアの両端（横の壁なら x、縦の壁なら y）と、中心</summary>
            public readonly float From, To, X, Y;
            public readonly float WallHeight, WallThickness;

            /// <summary>height・thickness は、辺の壁が建物の壁と違うときだけ書いてある</summary>
            public Written(Dictionary<string, object> d, float buildingHeight, float buildingThickness)
            {
                this.d = d;
                var center = (List<object>)d["center"]; var opening = (List<object>)d["opening"];
                Front = (string)d["kind"] == "front";
                Side = (string)d["side"];
                (X, Y, From, To) = (F(center[0]), F(center[1]), F(opening[0]), F(opening[1]));
                (WallHeight, WallThickness) = (Number("height", buildingHeight), Number("thickness", buildingThickness));
                // 種類に template（ゲームのドアの部品のパス）が無ければ、向きで決まる既定
                Path = Text("template") is { Length: > 0 } path ? path : Front ? FrontDoorPath : SideDoorPath;
            }

            public Dictionary<string, object> Json => d;
            public string Name => $"Door_{Side}_{d["edge"]}";
            public string Id => Text("id");
            public string Mechanism => Text("mechanism");
            public bool Functional => !IsFalse("functional");
            public bool Shadow => !IsFalse("shadow");
            /// <summary>壁の足元の下端</summary>
            public float Foot => Side == "south" ? Y - WallThickness - WallHeight : Y;
            /// <summary>領域の境界の垂直なドアは、壁をドアより下まで抜いているので、そこ（colliderFrom）から閉じる</summary>
            public float ColliderFrom => Number("colliderFrom", From);

            public float Number(string key, float usual) => d.TryGetValue(key, out var v) ? F(v) : usual;
            public string Text(string key) => d.TryGetValue(key, out var v) ? v as string : null;
            bool IsFalse(string key) => d.TryGetValue(key, out var v) && v is false;
        }

        /// <summary>ドアの部品を複製した物と、開いた画像・閉じた画像</summary>
        sealed class Copy
        {
            public GameObject Go; public SpriteRenderer Renderer; public PlainDoor Door;   // 画像を切り替えるだけの部品には PlainDoor が無い
            public Sprite Open, Closed;
            public Vector3 BaseScale;
        }

        internal static void PlaceAll(Transform roomRoot, List<object> doors, float buildingHeight, float buildingThickness)
        {
            foreach (Dictionary<string, object> d in doors) Place(roomRoot, new Written(d, buildingHeight, buildingThickness));
        }

        static void Place(Transform roomRoot, Written d)
        {
            var part = ShipDoor.Of(d.Path);   // Polus のほかの船の部品
            if (part is { Kind: ShipDoorKind.Sliding })
            {
                DoorSystems.PlaceSliding(part, roomRoot, d.Json, Rect.MinMaxRect(d.From - EdgeOverlap, d.Foot, d.To + EdgeOverlap, d.Foot + d.WallThickness + d.WallHeight), d.Name);
                return;
            }
            if (CopyOf(part, d, roomRoot) is not { } copy) return;
            Fit(copy, d);
            float zOffset = d.Number("zOffset", 0f);
            if (d.Mechanism is DoorMechanisms.Maze or DoorMechanisms.MazeExit) { PlaceMaze(copy, d, zOffset); return; }
            FitColliders(copy.Door, d);
            if (!d.Functional || copy.Door == null) { PlaceStill(copy, d, roomRoot, zOffset); return; }

            var door = copy.Door;
            if (d.Front) ZStrict.Register(copy.Go.transform, zOffset);
            // ドアの種類の音（無ければ、もとの部品の音のまま）
            if (SoundLoader.Clip(d.Json, "openSound") is { } openSound) door.OpenSound = openSound;
            if (SoundLoader.Clip(d.Json, "closeSound") is { } closeSound) door.CloseSound = closeSound;
            if (!d.Shadow && door.shadowCollider != null)
            {
                door.shadowCollider.enabled = false;
                door.shadowCollider = null;
            }
            if (d.Mechanism is DoorMechanisms.Decontamination or DoorMechanisms.Sensor) StartClosed(copy.Go, door, d);
            else ArrangeSabotage(copy.Go, door, d);
            Doors.Add(door);
        }

        /// <summary>部品を複製する。部品が無ければ、知らせて null</summary>
        static Copy CopyOf(ShipDoor part, Written d, Transform roomRoot)
        {
            var ship = part == null ? Polus() : VanillaShips.Get(part.Ship)?.gameObject;
            var template = ship == null ? null : ship.transform.Find(d.Path[(d.Path.IndexOf(':') + 1)..]);
            bool switched = part is { Kind: ShipDoorKind.Switched };
            if (template == null || (switched ? template.GetComponent<StaticDoor>() == null : template.GetComponent<PlainDoor>() == null))
            {
                Log.LogError($"doors: ドアの部品 {d.Path} がありません");
                return null;
            }
            var go = switched ? Pictures(template) : Object.Instantiate(template.gameObject);
            go.name = d.Name;
            go.transform.SetParent(roomRoot, false);
            go.transform.localRotation = Quaternion.identity;
            var copy = new Copy { Go = go, Renderer = go.GetComponent<SpriteRenderer>(), Door = go.GetComponent<PlainDoor>(), BaseScale = template.lossyScale };
            var pictures = switched ? template.GetComponent<StaticDoor>() : null;
            copy.Open = switched ? pictures.OpenDoorImage : SampleLastFrame(go, copy.Door.OpenDoorAnim, copy.Renderer) ?? copy.Renderer.sprite;
            copy.Closed = switched ? pictures.CloseDoorImage : SampleLastFrame(go, copy.Door.CloseDoorAnim, copy.Renderer);
            if (part == null) return copy;
            (copy.Open, copy.Closed) = (DoorPictures.Cut(copy.Open, part.Open, part.PivotY), DoorPictures.Cut(copy.Closed, part.Closed, part.PivotY));
            if (!switched) DoorPictures.Watch(copy.Renderer, part);
            return copy;
        }

        /// <summary>画像を、壁のドアの所に合わせる。開いた画像と閉じた画像で大きさが違う（横向きのドアは閉じた画像の方が長い）</summary>
        static void Fit(Copy copy, Written d)
        {
            var open = LocalRect(copy.Renderer, copy.Open);
            var closed = copy.Closed != null ? LocalRect(copy.Renderer, copy.Closed) : open;
            if (copy.Closed == null) Log.LogWarning($"doors: {d.Path} の閉じた画像が取れません。開いた画像で合わせます");
            copy.Renderer.sprite = copy.Open;

            float sx, sy, px, py, z;
            if (d.Front)
            {
                // 画像の左右をドアの両端に（わずかに重ねて）、上下を壁の厚み + 高さ（床の縁〜外壁面の下端）に合わせる
                var both = Rect.MinMaxRect(Mathf.Min(open.xMin, closed.xMin), Mathf.Min(open.yMin, closed.yMin), Mathf.Max(open.xMax, closed.xMax), Mathf.Max(open.yMax, closed.yMax));
                sx = (d.To - d.From + 2f * EdgeOverlap) / both.width;
                sy = (d.WallThickness + d.WallHeight) / both.height;
                px = d.From - EdgeOverlap - both.xMin * sx;
                py = d.Foot - both.yMin * sy;
                z = 0f;   // 南北のドアは z 厳格（ZStrict.Register）。生成の最後にドアの中心の y から z を決める
            }
            else
            {
                // 開いた画像・閉じた画像の上端（同じ位置）を、ドアの上に見える壁の端の面の上端（ドアの上端 + 壁の高さ）に、
                // 閉じた画像の下端をドアの下端より少し下に合わせる。横は壁の厚みの中央
                float top = d.To + d.WallHeight, bottom = d.From - SideBottomOverlap;
                sx = d.Number("scaleX", copy.BaseScale.x);   // 書いていなければ、部品の縮尺のまま（Office/RightDoor は 0.743 倍に縮められている）
                sy = (top - bottom) / (closed.yMax - closed.yMin);
                px = (d.Side == "east" ? d.X + d.WallThickness / 2f : d.X - d.WallThickness / 2f) - closed.center.x * sx;
                py = top - closed.yMax * sy;
                z = 1f;   // Polus の横向きのドアと同じく、常にプレイヤーより奥
            }
            // 部屋の親はワールドと同じ xy 縮尺（ShipBuilder の map）なので、lossy = local
            copy.Go.transform.localScale = new Vector3(sx, sy, 1f);
            copy.Go.transform.position = new Vector3(px, py, z);
        }

        /// <summary>閉じたときの当たり判定と影を、ドアの両端より外まで伸ばす（壁側の判定と隙間ができないように。重なりは構わない）</summary>
        static void FitColliders(PlainDoor door, Written d)
        {
            if (door == null) return;   // 迷路の部品は、迷路のほかでは開いた画像だけに使う
            if (d.Front)
            {
                FitBox(door.myCollider, d.From - ColliderMargin, d.To + ColliderMargin, null, null);
                FitShadow(door.shadowCollider, true, d.From - ShadowMargin, d.To + ShadowMargin);
                return;
            }
            FitBox(door.myCollider, null, null, d.ColliderFrom - ColliderMargin, d.To + d.WallHeight);
            FitShadow(door.shadowCollider, false, d.ColliderFrom - ShadowMargin, d.To + d.WallHeight + ShadowMargin);
        }

        /// <summary>迷路のドア（動かず、画像を切り替える）</summary>
        static void PlaceMaze(Copy copy, Written d, float zOffset)
        {
            float left = d.Side == "east" ? d.X : d.X - d.WallThickness;
            var body = d.Front ? Rect.MinMaxRect(d.From - ColliderMargin, d.Foot, d.To + ColliderMargin, d.Foot + d.WallThickness)
                : Rect.MinMaxRect(left, d.ColliderFrom - ColliderMargin, left + d.WallThickness, d.To + d.WallHeight);
            var made = MakeStatic(copy.Go, copy.Renderer, copy.Open, copy.Closed, body, d.Front, d.Shadow);
            if (d.Front) ZStrict.Register(made.transform, zOffset);
            if (d.Id != null) DoorSystems.AddMaze(made, d.Id);
            Object.Destroy(copy.Go);
        }

        /// <summary>機能的でないドア: 開いた画像だけの物を作り、ドアの部品（PlainDoor・当たり判定・影・アニメーション）は捨てる</summary>
        static void PlaceStill(Copy copy, Written d, Transform roomRoot, float zOffset)
        {
            var (go, from) = (copy.Go, copy.Renderer);
            var still = new GameObject(go.name + "_open") { layer = go.layer };
            still.transform.SetParent(roomRoot, false);
            still.transform.localRotation = Quaternion.identity;
            still.transform.localScale = go.transform.localScale;
            still.transform.position = go.transform.position;
            var to = still.AddComponent<SpriteRenderer>();
            to.sprite = copy.Open;
            to.sharedMaterial = from.sharedMaterial;
            to.flipX = from.flipX; to.flipY = from.flipY; to.color = from.color;
            to.sortingLayerID = from.sortingLayerID; to.sortingOrder = from.sortingOrder;
            if (d.Front) ZStrict.Register(still.transform, zOffset);
            Object.Destroy(go);
            Log.LogInfo($"doors: {still.name} ({d.Path}, open sprite only) at {still.transform.position} scale={still.transform.localScale}");
        }

        /// <summary>除染室のドアと、近づくと開くドア: 閉じて始まり、サボタージュでは閉まらない</summary>
        static void StartClosed(GameObject go, PlainDoor door, Written d)
        {
            var unused = go.GetComponent<DoorConsole>();
            if (unused != null) Object.Destroy(unused);
            door.myCollider.isTrigger = false;
            door.Open = false;
            go.SetActive(true);
            if (d.Mechanism == DoorMechanisms.Sensor) DoorSystems.AddSensor(door, d.Json);
            else DoorSystems.AddWashing(door, d.Id);
        }

        /// <summary>ドアサボタージュ: 閉める部屋と開け方。auto（時間がたつと開く）はミニゲームで開けないので DoorConsole を外す</summary>
        static void ArrangeSabotage(GameObject go, PlainDoor door, Written d)
        {
            if (d.Text("room") is { } room)
            {
                if (CustomTypes.TryParseSystemType(room, out var type)) door.Room = type;
                else Log.LogWarning($"doors: {go.name} の部屋 {room} は SystemTypes にありません");
            }
            bool auto = d.Text("doorOpening") != "minigame";
            float closeSeconds = d.Number("closeSeconds", 0f) is > 0f and var seconds ? seconds : DoorSabotage.DefaultCloseSeconds;
            var console = go.GetComponent<DoorConsole>();
            if (auto && console != null) Object.Destroy(console);
            else if (!auto && console == null)
            {
                var minigame = DoorMinigame();
                if (minigame != null) go.AddComponent<DoorConsole>().MinigamePrefab = minigame;
                else Log.LogWarning("doors: ドアのミニゲームが見つかりません（ミニゲームで開けるドアを開けられません）");
            }
            go.SetActive(true);
            door.SetDoorway(true);
            Functional.Add((door, auto, closeSeconds));
            Log.LogInfo($"doors: {go.name} ({d.Path}, room={door.Room}, {(auto ? $"auto {closeSeconds}s" : "minigame")}) at {go.transform.position} scale={go.transform.localScale}");
        }

        /// <summary>デバッグ用: 置いた扉をまとめて開け閉めする（このクライアントの見た目と当たり判定だけ。同期はしない）</summary>
        internal static void ToggleAll()
        {
            Doors.RemoveAll(d => d == null);
            if (Doors.Count == 0) { Log.LogInfo("doors: 扉がありません"); return; }
            bool open = !Doors[0].IsOpen;
            foreach (var d in Doors) d.SetDoorway(open);
            Log.LogInfo($"doors: {(open ? "open" : "close")} x{Doors.Count}");
        }
    }
}
