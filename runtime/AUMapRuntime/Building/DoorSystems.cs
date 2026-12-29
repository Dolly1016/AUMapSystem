using System;
using System.Collections.Generic;
using System.Linq;
using AUMapSystem.Core;
using HarmonyLib;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;

namespace AUMapRuntime
{
    /// <summary>
    /// 除染室・迷路・近づくと開くドア（目録の doorSystems と、出力のドアの mechanism）。
    ///   除染室            ゲームの DeconSystem を使い、2〜16 枚のドアを動かす。ボタン・音・煙は Polus の除染室の物。
    ///                     送る状態の 1 バイトは、下の 3 ビットがゲームと同じ段階、InsideOnly が「内のボタンで、そのドアだけを開ける」、上の 4 ビットがドアの番号
    ///   迷路              ゲームの ElectricalDoors（ドアの状態を全員に送る）。開くドアは、試合の始めにホストが決める
    ///   近づくと開くドア  それぞれの画面で、近くにプレイヤーがいれば開ける。送らない
    /// 除染室と迷路は、ShipStatus.Systems に別々の番号で登録する
    /// </summary>
    internal static class DoorSystems
    {
        sealed class Sensor
        {
            internal PlainDoor Door;
            internal Vector2 At;
            internal float Distance;
        }

        /// <summary>除染室 1 つ</summary>
        sealed class Room
        {
            internal DeconSystem System;
            internal PlainDoor[] Doors;
            /// <summary>除染中だけ表示する物</summary>
            internal List<GameObject> Objects;
            internal bool Washing;
        }

        const float SensorInterval = 0.1f;
        /// <summary>煙は 1 回に約 2 秒なので、除染が長ければ、残りがこの秒数になるまで繰り返す</summary>
        const float SmokeEnd = 1f;
        const byte InsideOnly = 8;
        const int DoorShift = 4;

        static readonly List<Sensor> _sensors = new();
        static readonly Dictionary<string, PlainDoor> _washing = new();
        static readonly List<Room> _rooms = new();
        static readonly Dictionary<string, List<GameObject>> _washingObjects = new();
        static readonly Dictionary<string, StaticDoor> _maze = new();
        static readonly List<(SystemTypes Type, ISystemType System)> _systems = new();
        static readonly List<Action> _starts = new();
        static float _next;

        internal static void Clear()
        {
            _sensors.Clear();
            _washing.Clear();
            _rooms.Clear();
            _washingObjects.Clear();
            _maze.Clear();
            _systems.Clear();
            _starts.Clear();
        }

        static float F(object v) => (float)(double)v;
        static Vector2 P(object v) => new(F(((List<object>)v)[0]), F(((List<object>)v)[1]));
        static Dictionary<string, object> Map(object v) => (Dictionary<string, object>)v;
        static List<string> Names(object v) => ((List<object>)v).Cast<string>().ToList();

        // ---------------------------------------------------------------- ドアを置いたとき（DoorPlacer）

        internal static void AddSensor(PlainDoor door, Dictionary<string, object> d) => _sensors.Add(new Sensor { Door = door, At = P(d["at"]), Distance = F(d["distance"]) });
        internal static void AddWashing(PlainDoor door, string id) => _washing[id] = door;
        internal static void AddMaze(StaticDoor door, string id) => _maze[id] = door;

        /// <summary>除染中だけ表示する物。system は除染室の番号（使える除染室が無ければ空で、出てこない）</summary>
        internal static void AddWashingObject(GameObject go, string system)
        {
            go.SetActive(false);
            if (!_washingObjects.TryGetValue(system, out var list)) _washingObjects[system] = list = new List<GameObject>();
            list.Add(go);
        }

        /// <summary>MIRA HQ の、左右に開くガラスのドア。画像と音は部品のまま、反応する距離と大きさを合わせる</summary>
        internal static void PlaceSliding(ShipDoor part, Transform parent, Dictionary<string, object> d, Rect area, string name)
        {
            var ship = VanillaShips.Get(part.Ship);
            var template = ship == null ? null : ship.transform.Find(part.Path);
            if (template == null || template.GetComponent<SensorDoor>() == null) { Log.LogError($"doors: {part.Key} がありません"); return; }
            if (!d.ContainsKey("at")) return;   // 機能的でないドアは、開いたままで何も見えない
            var go = UnityEngine.Object.Instantiate(template.gameObject);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localRotation = Quaternion.identity;
            var door = go.GetComponent<SensorDoor>();
            Vector2 half = door.LeftSide.sprite.bounds.size;
            go.transform.localScale = new Vector3(area.width / (half.x * 2f), area.height / half.y, 1f);
            var at = P(d["at"]);
            go.transform.position = new Vector3(at.x, at.y, 0f);   // 距離は、ここから測る
            foreach (var (side, sign) in new[] { (door.LeftSide, -1f), (door.RightSide, 1f) })
            {
                side.transform.localScale = Vector3.one;
                side.transform.position = new Vector3(area.center.x + sign * area.width / 4f, area.center.y, 0f);
            }
            door.ActivationDistance = F(d["distance"]);
            go.SetActive(true);
            ZStrict.Register(go.transform, d.TryGetValue("zOffset", out var z) ? F(z) : 0f);
        }

        /// <summary>毎フレーム: 除染中だけ表示する物と、近づくと開くドア</summary>
        internal static void Tick()
        {
            foreach (var room in _rooms)
            {
                if (room.System == null) continue;
                bool washing = Has(room.System.CurState, DeconSystem.States.Closed);
                if (washing && room.Washing && room.System.timer > SmokeEnd)
                    foreach (var smoke in room.System.Particles)
                        if (smoke != null && !smoke.isPlaying) smoke.Play();
                if (washing == room.Washing) continue;
                room.Washing = washing;
                foreach (var go in room.Objects)
                {
                    if (go == null) continue;
                    if (washing) MotionPlayer.Restart(go.transform);
                    go.SetActive(washing);
                }
            }
            if (_sensors.Count == 0 || Time.time < _next) return;
            _next = Time.time + SensorInterval;
            foreach (var s in _sensors)
            {
                if (s.Door == null) continue;
                bool open = PhysicsHelpers.CircleContains(s.At, s.Distance, Constants.PlayersOnlyMask);
                if (s.Door.IsOpen != open) s.Door.SetDoorway(open);
            }
        }

        // ---------------------------------------------------------------- 仕組みを作る（ドアを置き終わってから）

        internal static void Apply(Transform map, Dictionary<string, object> systems)
        {
            if (systems == null) return;
            var holder = new GameObject("AUMapRuntime_DoorSystems").transform;
            holder.SetParent(map, false);
            holder.position = Vector3.zero;
            Each(systems, "decontaminations", o => AddDecontamination(holder, o));
            Each(systems, "mazes", o => AddMazeSystem(holder, o));
            Log.LogInfo($"doors: systems={string.Join(", ", _systems.Select(s => s.Type))} sensors={_sensors.Count}");
        }

        /// <summary>1 つが作れなくても、残りは作る</summary>
        static void Each(Dictionary<string, object> systems, string key, Action<Dictionary<string, object>> add)
        {
            if (!systems.TryGetValue(key, out var v) || v is not List<object> items) return;
            foreach (var o in items.Cast<Dictionary<string, object>>())
                try { add(o); }
                catch (Exception e) { Log.LogError($"doors: {key} {o["name"]}: {e}"); }
        }

        static SystemTypes TypeOf(Dictionary<string, object> o) =>
            CustomTypes.TryParseSystemType((string)o["system"], out var type) ? type : throw new InvalidOperationException($"SystemTypes {o["system"]}");

        static void AddDecontamination(Transform holder, Dictionary<string, object> o)
        {
            var polus = VanillaShips.Get(2);
            var template = polus == null ? null : polus.GetComponentsInChildren<DeconSystem>(true).FirstOrDefault();
            var button = template == null ? null : template.GetComponentsInChildren<DeconControl>(true).FirstOrDefault();
            if (button == null) { Log.LogError("doors: Polus の除染室がありません"); return; }

            var type = TypeOf(o);
            var go = new GameObject("Decontamination_" + o["name"]) { layer = template.gameObject.layer };
            go.SetActive(false);   // 値を入れ終わるまで動かさない
            go.transform.SetParent(holder, false);
            var area = go.AddComponent<PolygonCollider2D>();
            area.isTrigger = true;
            area.points = ((List<object>)o["area"]).Select(P).ToArray();

            var system = go.AddComponent<DeconSystem>();
            system.TargetSystem = type;
            system.DoorOpenTime = F(o["openSeconds"]);
            system.DeconTime = F(o["washSeconds"]);
            system.SpraySound = template.SpraySound;
            system.RoomArea = area;
            system.Particles = new Il2CppReferenceArray<ParticleSystem>(((List<object>)o["sprays"]).Select(p =>
            {
                var spray = UnityEngine.Object.Instantiate(template.Particles[0].gameObject, go.transform);
                var at = P(p);
                spray.transform.position = new Vector3(at.x, at.y, -1f);
                return spray.GetComponent<ParticleSystem>();
            }).ToArray());

            var ends = ((List<object>)o["doors"]).Select(Map).ToList();
            var doors = ends.Select(e => _washing[(string)e["door"]]).ToArray();
            for (int i = 0; i < ends.Count; i++)
            {
                Button(i, "Inside", P(ends[i]["inside"]), InsideOnly);
                Button(i, "Outside", P(ends[i]["outside"]), 0);
            }
            go.SetActive(true);
            _rooms.Add(new Room { System = system, Doors = doors, Objects = _washingObjects.TryGetValue((string)o["system"], out var shown) ? shown : new List<GameObject>() });
            _systems.Add((type, system.Cast<ISystemType>()));

            void Button(int index, string name, Vector2 at, byte inside)
            {
                var control = UnityEngine.Object.Instantiate(button.gameObject, go.transform).GetComponent<DeconControl>();
                control.name = $"Door{index}{name}";
                control.transform.position = new Vector3(at.x, at.y, at.y / 1000f);
                control.System = system;
                control.Image = doors[index].GetComponent<SpriteRenderer>();
                control.OnUse = new Button.ButtonClickedEvent();
                control.OnUse.AddListener((Action)(() =>
                {
                    if (system.CurState == DeconSystem.States.Idle) ShipStatus.Instance.RpcUpdateSystem(type, (byte)(index << DoorShift | inside));
                }));
            }
        }

        // ---------------------------------------------------------------- 除染室の動き（ゲームの DeconSystem は 2 枚のドアにしか使えないので、替える）

        static Room RoomOf(DeconSystem system)
        {
            foreach (var r in _rooms) if (r.System == system) return r;
            return null;
        }

        static bool Has(DeconSystem.States state, DeconSystem.States part) => ((byte)state & (byte)part) != 0;

        /// <summary>段階だけを替える（ドアの番号と InsideOnly は残す）</summary>
        static DeconSystem.States Next(DeconSystem.States state, DeconSystem.States step) => (DeconSystem.States)(byte)((byte)state & ~7 | (byte)step);

        /// <summary>入るときは選んだドア、除染の後はほかのドア、内のボタンなら選んだドアだけを開ける</summary>
        static void MoveDoors(Room room)
        {
            var state = room.System.CurState;
            int chosen = (byte)state >> DoorShift;
            bool enter = Has(state, DeconSystem.States.Enter), exit = Has(state, DeconSystem.States.Exit), inside = ((byte)state & InsideOnly) != 0;
            for (int i = 0; i < room.Doors.Length; i++)
            {
                bool open = enter ? i == chosen : exit && (inside ? i == chosen : i != chosen);
                if (room.Doors[i] != null && room.Doors[i].IsOpen != open) room.Doors[i].SetDoorway(open);
            }
        }

        [HarmonyPatch(typeof(DeconSystem), nameof(DeconSystem.UpdateSystem))]
        static class UsePatch
        {
            static bool Prefix(DeconSystem __instance, [HarmonyArgument(1)] MessageReader reader)
            {
                if (RoomOf(__instance) is not { } room) return true;
                byte command = reader.ReadByte();
                if (__instance.CurState != DeconSystem.States.Idle || command >> DoorShift >= room.Doors.Length) return false;
                var step = (command & InsideOnly) != 0 ? DeconSystem.States.Exit : DeconSystem.States.Enter;
                __instance.CurState = Next((DeconSystem.States)command, step);
                __instance.timer = __instance.DoorOpenTime;
                MoveDoors(room);
                __instance.IsDirty = true;
                return false;
            }
        }

        [HarmonyPatch(typeof(DeconSystem), nameof(DeconSystem.Deteriorate))]
        static class TimePatch
        {
            static bool Prefix(DeconSystem __instance, float dt)
            {
                if (RoomOf(__instance) is not { } room) return true;
                if (__instance.sprayers == null && Has(__instance.CurState, DeconSystem.States.Closed)) __instance.sprayers = __instance.StartCoroutine(__instance.CoRunSprayers());
                int before = Mathf.CeilToInt(__instance.timer);
                __instance.timer = Mathf.Max(0f, __instance.timer - dt);
                int after = Mathf.CeilToInt(__instance.timer);
                if (before == after) return false;
                if (after == 0)
                {
                    var state = __instance.CurState;
                    if (Has(state, DeconSystem.States.Enter)) (__instance.CurState, __instance.timer) = (Next(state, DeconSystem.States.Closed), __instance.DeconTime);
                    else if (Has(state, DeconSystem.States.Closed)) (__instance.CurState, __instance.timer) = (Next(state, DeconSystem.States.Exit), __instance.DoorOpenTime);
                    else __instance.CurState = DeconSystem.States.Idle;
                }
                MoveDoors(room);
                __instance.IsDirty = true;
                return false;
            }
        }

        [HarmonyPatch(typeof(DeconSystem), nameof(DeconSystem.Deserialize))]
        static class ReceivePatch
        {
            static bool Prefix(DeconSystem __instance, [HarmonyArgument(0)] MessageReader reader)
            {
                if (RoomOf(__instance) is not { } room) return true;
                __instance.timer = reader.ReadByte();
                __instance.CurState = (DeconSystem.States)reader.ReadByte();
                MoveDoors(room);
                return false;
            }
        }

        // ---------------------------------------------------------------- 迷路

        static void AddMazeSystem(Transform holder, Dictionary<string, object> o)
        {
            var type = TypeOf(o);
            List<string> doors = Names(o["doors"]), exits = Names(o["exits"]);
            var rooms = ((List<object>)o["rooms"]).Select(Names).ToList();
            var go = new GameObject("Maze_" + o["name"]);
            go.transform.SetParent(holder, false);
            var maze = go.AddComponent<ElectricalDoors>();
            maze.Doors = new Il2CppReferenceArray<StaticDoor>(doors.Concat(exits).Select(id => _maze[id]).ToArray());
            maze.Rooms = new Il2CppReferenceArray<ElectricalDoors.DoorSet>(0);
            foreach (var id in doors.Concat(exits)) _maze[id].SetOpen(false);
            _systems.Add((type, maze.Cast<ISystemType>()));
            _starts.Add(() =>
            {
                foreach (var id in Open(doors, rooms, exits)) _maze[id].SetOpen(true);
                maze.IsDirty = true;
            });
        }

        /// <summary>
        /// 開けるドア。小部屋を 1 つずつ、行ける所に足していくので、どの小部屋へも行ける。出口は 1 枚だけ。
        /// ゲーム（ElectricalDoors.Initialize）は、出口がちょうど 2 枚のときしか使えないので、代わりに決める
        /// </summary>
        static IEnumerable<string> Open(List<string> doors, List<List<string>> rooms, List<string> exits)
        {
            var random = new System.Random();
            var open = new List<string>();
            if (rooms.Count > 0)
            {
                var reached = new HashSet<int> { random.Next(rooms.Count) };
                while (reached.Count < rooms.Count)
                {
                    var next = doors.Where(d => rooms.Where((r, i) => reached.Contains(i) && r.Contains(d)).Count() == 1).ToList();
                    if (next.Count == 0) break;
                    var door = next[random.Next(next.Count)];
                    open.Add(door);
                    for (int i = 0; i < rooms.Count; i++) if (rooms[i].Contains(door)) reached.Add(i);
                }
            }
            if (exits.Count > 0) open.Add(exits[random.Next(exits.Count)]);
            return open;
        }

        [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.OnEnable))]
        static class SystemsPatch
        {
            /// <summary>船の仕組みができた後に、除染室と迷路を登録する。迷路は、ホストが開くドアを決める</summary>
            static void Postfix(ShipStatus __instance)
            {
                if (!MapRegistry.IsActive || __instance != ShipBuilder.Current || __instance.Systems == null) return;
                foreach (var (type, system) in _systems)
                    if (system.TryCast<DeconSystem>() == null) __instance.Systems[type] = system;   // 除染室は、ゲームが ShipStatus.Start で登録する
                if (AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost) foreach (var start in _starts) start();
                _starts.Clear();   // 1 回の試合に 1 度だけ
            }
        }
    }
}
