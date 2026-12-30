using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// tools/map_builder.py が出力する目録（MapManifest.json）。地面・出現位置・読み込む部屋と通路（描く順）・ミニマップ。
    /// 目録が無いときは null（プラグインの設定と、フォルダ内の全 JSON を使う従来の読み方になる）。
    /// </summary>
    internal sealed class MapManifest
    {
        internal const string FileName = "MapManifest.json";

        internal string Name;
        /// <summary>外の地面（市松模様の床）と外周の壁の範囲</summary>
        internal Rect? Ground;
        /// <summary>地面が床だけで、周りの囲い（通れない線・影・壁の見た目）が無い</summary>
        internal bool GroundOpen;
        /// <summary>地面の床（目録の ground.floor）。書いてなければ GroundFloorSet が偽（設定の色）。null なら描かない（GroundFloorColors が null）</summary>
        internal bool GroundFloorSet;
        internal List<string> GroundFloorColors;
        internal float GroundTile = 1f;
        /// <summary>地面の周りの壁（目録の ground.wall）。書いてなければ GroundWallSet が偽。null なら描かない（GroundWallColor が null。当たり判定は残す）</summary>
        internal bool GroundWallSet;
        internal string GroundWallColor;
        internal float GroundWallThickness = 0.5f;
        internal Vector2 SpawnCenter;
        /// <summary>会議後のスポーン地点（目録の spawn.meeting）。無ければ SpawnCenter</summary>
        internal Vector2? MeetingCenter;
        internal float? SpawnRadius;
        /// <summary>読み込む部屋・通路の JSON（目録のフォルダからの相対パス）</summary>
        internal readonly List<string> Objects = new();
        /// <summary>マップ全体の当たり判定と影の線の JSON（Colliders.json）。無ければ null（部屋などの JSON に入っている）</summary>
        internal string Colliders;
        internal string Minimap;
        /// <summary>ゲームの部屋（マップ全体）の JSON（Rooms.json）</summary>
        internal string Rooms;

        /// <summary>タスク 1 つ（元のマップの mapId と、その船のタスクの名前、上書きする部屋）</summary>
        internal sealed class TaskEntry
        {
            internal string Map, Task, TaskType, StartAt, Original;
            internal Dictionary<string, object> Minigame;
            internal int MapId;
        }

        /// <summary>マップのタスク（"common" / "long" / "short" → タスク）。目録に tasks が無ければ null</summary>
        internal Dictionary<string, List<TaskEntry>> Tasks;

        /// <summary>ベント（VentLoader）とサボタージュ（SabotageLoader）。無ければ null</summary>
        internal Dictionary<string, object> Vents;
        /// <summary>はしご・ジップライン・移動足場（TransportLoader）。無ければ null</summary>
        internal Dictionary<string, object> Transports;
        /// <summary>除染室と迷路（DoorSystems）。無ければ null</summary>
        internal Dictionary<string, object> DoorSystems;
        internal List<object> Sabotages;
        /// <summary>何も無い所の色と、景色（SceneryLoader）。無ければ null</summary>
        internal string BackgroundColor;
        internal Dictionary<string, object> Scenery;
        /// <summary>音（SoundLoader）。無ければ null</summary>
        internal Dictionary<string, object> Sounds;
        /// <summary>ゲームの画像を使う画像（GameSprites）。無ければ null</summary>
        internal Dictionary<string, object> GameImages;

        static float F(object v) => (float)(double)v;

        internal static MapManifest Load(string dir)
        {
            var path = Path.Combine(dir, FileName);
            if (!MapFiles.Exists(path)) return null;
            try
            {
                var d = (Dictionary<string, object>)MiniJson.Parse(MapFiles.ReadText(path));
                var m = new MapManifest { Name = d.TryGetValue("name", out var n) ? (string)n : "" };
                if (d.TryGetValue("ground", out var g) && g is Dictionary<string, object> gd)
                {
                    if (gd.TryGetValue("rect", out var r))
                    {
                        var l = (List<object>)r;
                        m.Ground = Rect.MinMaxRect(F(l[0]), F(l[1]), F(l[2]), F(l[3]));
                    }
                    m.GroundOpen = gd.TryGetValue("open", out var open) && open is true;
                    if (gd.TryGetValue("floor", out var fl))
                    {
                        m.GroundFloorSet = true;
                        if (fl is Dictionary<string, object> fd)
                        {
                            m.GroundFloorColors = fd.TryGetValue("colors", out var cs) ? ((List<object>)cs).Cast<string>().ToList() : new List<string>();
                            if (fd.TryGetValue("tile", out var t)) m.GroundTile = F(t);
                        }
                    }
                    if (gd.TryGetValue("wall", out var wl))
                    {
                        m.GroundWallSet = true;
                        if (wl is Dictionary<string, object> wd)
                        {
                            m.GroundWallColor = wd.TryGetValue("color", out var wc) ? wc as string ?? "" : "";
                            if (wd.TryGetValue("thickness", out var th)) m.GroundWallThickness = F(th);
                        }
                    }
                }
                if (d.TryGetValue("spawn", out var s))
                {
                    var sd = (Dictionary<string, object>)s;
                    if (sd.TryGetValue("center", out var c)) { var l = (List<object>)c; m.SpawnCenter = new Vector2(F(l[0]), F(l[1])); }
                    if (sd.TryGetValue("radius", out var rr)) m.SpawnRadius = F(rr);
                    if (sd.TryGetValue("meeting", out var mt) && mt is List<object> ml) m.MeetingCenter = new Vector2(F(ml[0]), F(ml[1]));
                }
                if (d.TryGetValue("objects", out var objs))
                    foreach (var o in (List<object>)objs) m.Objects.Add((string)((Dictionary<string, object>)o)["file"]);
                m.Minimap = d.TryGetValue("minimap", out var mm) ? (string)mm : null;
                m.Colliders = d.TryGetValue("colliders", out var cl) ? cl as string : null;
                m.Rooms = d.TryGetValue("rooms", out var rf) ? rf as string : null;
                m.Vents = d.TryGetValue("vents", out var vs) ? vs as Dictionary<string, object> : null;
                m.Transports = d.TryGetValue("transports", out var tp) ? tp as Dictionary<string, object> : null;
                m.DoorSystems = d.TryGetValue("doorSystems", out var ds) ? ds as Dictionary<string, object> : null;
                m.BackgroundColor = d.TryGetValue("backgroundColor", out var bc) ? bc as string : null;
                m.Scenery = d.TryGetValue("scenery", out var sc) ? sc as Dictionary<string, object> : null;
                m.Sounds = d.TryGetValue("sounds", out var sn) ? sn as Dictionary<string, object> : null;
                m.GameImages = d.TryGetValue("gameImages", out var gi) ? gi as Dictionary<string, object> : null;
                m.Sabotages = d.TryGetValue("sabotages", out var sb) ? sb as List<object> : null;
                if (d.TryGetValue("tasks", out var tk) && tk is Dictionary<string, object> td)
                {
                    m.Tasks = new Dictionary<string, List<TaskEntry>>();
                    foreach (var (key, list) in td)
                        m.Tasks[key] = ((List<object>)list).Cast<Dictionary<string, object>>().Select(e => new TaskEntry
                        {
                            Map = (string)e["map"], MapId = (int)(double)e["mapId"], Task = (string)e["task"], TaskType = (string)e["taskType"],
                            StartAt = e.TryGetValue("startAt", out var sa) ? sa as string : null,
                            Original = e.TryGetValue("original", out var og) ? og as string : null, Minigame = e.TryGetValue("minigame", out var mg) ? mg as Dictionary<string, object> : null,
                        }).ToList();
                }
                Log.LogInfo($"manifest: {m.Name} objects={m.Objects.Count} ground={m.Ground} spawn={m.SpawnCenter} meeting={m.MeetingCenter?.ToString() ?? "-"}");
                return m;
            }
            catch (Exception e)
            {
                Log.LogError($"manifest: {path} を読めません: {e.Message}");
                return null;
            }
        }
    }
}
