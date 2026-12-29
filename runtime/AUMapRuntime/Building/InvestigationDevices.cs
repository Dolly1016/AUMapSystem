using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// 調べる装置（部屋の出力の objects[].device）: 緊急ボタン・アドミン・カメラのモニター・カメラ・バイタル。
    /// 画像は ObjectLoader が置いた物を使い、開く画面（ミニゲーム）とボタンの画像は、ゲームの船の控え（VanillaShips）の同じ装置からもらう。
    ///   4 画面のモニター（Skeld）  ゲームは、ShipStatus.AllRooms のうちカメラを持つ部屋を写す。開く間だけ、カメラごとに作った部屋の一覧に差し替える
    ///   切り替えるモニター（Polus） ゲームは、ShipStatus.AllCameras を写すが、大きさ（CamSize）を見ない。カメラを替えるたびに合わせる
    /// </summary>
    internal static class InvestigationDevices
    {
        /// <summary>4 画面のモニターの、1 つの枠の縦横比（ゲームの画面の実測）。同じ比で写すと、伸びない</summary>
        const float GridAspect = 2.6f / 1.75f;
        /// <summary>使われている間の、カメラの画像を替える間隔（秒）。ゲームのアニメーションと同じ</summary>
        const float Blink = 0.25f;

        sealed class PlacedCamera
        {
            internal SurvCamera Camera;
            internal PlainShipRoom Room;
            internal SpriteRenderer Image;
            internal Sprite Off, On;
        }

        static readonly List<PlacedCamera> _cameras = new();
        static bool _emergency;

        static float F(object v) => (float)(double)v;

        internal static void Clear()
        {
            _cameras.Clear();
            _emergency = false;
        }

        internal static void Add(GameObject go, SpriteRenderer image, Dictionary<string, object> d, string dir, string id)
        {
            var ship = ShipBuilder.Current;
            switch ((string)d["kind"])
            {
                case "emergencyButton":
                    var button = Console(go, image, d, ship.EmergencyButton);
                    if (button == null) break;
                    ship.EmergencyButton = button;
                    _emergency = true;
                    break;
                case "adminMap":
                    var map = go.AddComponent<MapConsole>();
                    map.Image = image;
                    map.usableDistance = F(d["usableDistance"]);
                    var own = Of<MapConsole>(0).FirstOrDefault();
                    if (own != null) map.useIcon = own.useIcon;
                    break;
                case "monitor":
                    Console(go, image, d, (string)d["screen"] == "grid" ? Opens<SurveillanceMinigame>(0) : Opens<PlanetSurveillanceMinigame>(2));
                    break;
                case "vitals":
                    Console(go, image, d, Opens<VitalsMinigame>(2));
                    break;
                case "camera":
                    Camera(go, image, d, dir);
                    break;
                default:
                    Log.LogWarning($"devices: {id} の種類 {d["kind"]} は分かりません");
                    return;
            }
            Log.LogInfo($"devices: {d["kind"]} {id} at {go.transform.position}");
        }

        static IEnumerable<T> Of<T>(int mapId) where T : Component
        {
            var ship = VanillaShips.Get(mapId);
            return ship == null ? Enumerable.Empty<T>() : ship.GetComponentsInChildren<T>(true);
        }

        /// <summary>控えの船の、画面 T を開く装置</summary>
        static SystemConsole Opens<T>(int mapId) where T : Minigame =>
            Of<SystemConsole>(mapId).FirstOrDefault(c => c.MinigamePrefab != null && c.MinigamePrefab.TryCast<T>() != null);

        static SystemConsole Console(GameObject go, SpriteRenderer image, Dictionary<string, object> d, SystemConsole source)
        {
            if (source == null) { Log.LogError($"devices: {d["kind"]} のもとの装置がありません"); return null; }
            var c = go.AddComponent<SystemConsole>();
            c.Image = image;
            c.useIcon = source.useIcon;
            c.MinigamePrefab = source.MinigamePrefab;
            c.usableDistance = F(d["usableDistance"]);
            c.onlyFromBelow = (bool)d["onlyFromBelow"];
            c.FreeplayOnly = false;
            return c;
        }

        static void Camera(GameObject go, SpriteRenderer image, Dictionary<string, object> d, string dir)
        {
            var view = (List<object>)d["view"];
            var center = new Vector3(F(view[0]), F(view[1]), go.transform.position.z);
            var cam = go.AddComponent<SurvCamera>();
            cam.CamName = (string)d["name"];
            cam.NewName = StringNames.None;
            cam.CamSize = F(d["size"]);
            cam.CamAspect = GridAspect;
            cam.Offset = center - go.transform.position;
            cam.Images = new Il2CppReferenceArray<PowerTools.SpriteAnim>(0);   // 点滅は Tick が画像を替える

            // 4 画面のモニターは「部屋の位置 + Offset」を写すので、部屋を、カメラと同じ所に置く
            var room = new GameObject("CameraRoom_" + (string)d["name"]);
            room.transform.SetParent(go.transform.parent, false);
            room.transform.position = go.transform.position;
            var ship = room.AddComponent<PlainShipRoom>();
            ship.RoomId = SystemTypes.Hallway;
            ship.survCamera = cam;

            Sprite on = null;
            if (d.TryGetValue("activeImage", out var file) && file is string path)
            {
                var (tex, off) = (ObjectLoader.Texture(Path.Combine(dir, path)), image.sprite);
                on = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(off.pivot.x / off.rect.width, off.pivot.y / off.rect.height), off.pixelsPerUnit);
            }
            _cameras.Add(new PlacedCamera { Camera = cam, Room = ship, Image = image, Off = image.sprite, On = on });
        }

        /// <summary>置き終わった後: カメラの一覧を船に付ける。緊急ボタンを置いたかを返す</summary>
        internal static bool Register(ShipStatus ship)
        {
            ship.AllCameras = new Il2CppReferenceArray<SurvCamera>(_cameras.Select(c => c.Camera).ToArray());
            if (_cameras.Count > 0) Log.LogInfo($"devices: cameras {string.Join(", ", _cameras.Select(c => $"{c.Camera.CamName} {c.Camera.Offset} size={c.Camera.CamSize}"))}");
            return _emergency;
        }

        /// <summary>毎フレーム: カメラが使われている間、画像を点滅させる</summary>
        internal static void Tick()
        {
            if (_cameras.Count == 0 || ShipStatus.Instance == null || _cameras[0].Image == null) return;
            var system = ShipStatus.Instance.Systems.TryGetValue(SystemTypes.Security, out var s) ? s.TryCast<SecurityCameraSystemType>() : null;
            bool on = system != null && system.InUse && (int)(Time.time / Blink) % 2 == 0;
            foreach (var c in _cameras)
            {
                var next = on && c.On != null ? c.On : c.Off;
                if (c.Image.sprite != next) c.Image.sprite = next;
            }
        }

        /// <summary>4 画面のモニター: 開く間だけ、部屋の一覧を、カメラごとの部屋に差し替える。余った枠は外す（残すと、コミュの復旧のときに配列の外を読む）</summary>
        [HarmonyPatch(typeof(SurveillanceMinigame), nameof(SurveillanceMinigame.Begin))]
        static class GridPatch
        {
            static void Prefix(SurveillanceMinigame __instance, out Il2CppReferenceArray<PlainShipRoom> __state)
            {
                __state = null;
                if (!MapRegistry.IsActive || _cameras.Count == 0) return;
                __state = ShipStatus.Instance.AllRooms;
                int n = Mathf.Min(_cameras.Count, __instance.ViewPorts.Length);
                ShipStatus.Instance.AllRooms = new Il2CppReferenceArray<PlainShipRoom>(_cameras.Take(n).Select(c => c.Room).ToArray());
                for (int i = n; i < __instance.ViewPorts.Length; i++)
                {
                    __instance.ViewPorts[i].gameObject.SetActive(false);
                    __instance.SabText[i].gameObject.SetActive(false);
                }
                __instance.ViewPorts = new Il2CppReferenceArray<MeshRenderer>(__instance.ViewPorts.Take(n).ToArray());
                __instance.SabText = new Il2CppReferenceArray<TMPro.TextMeshPro>(__instance.SabText.Take(n).ToArray());
            }

            /// <summary>途中で例外が出ても、部屋の一覧は必ず戻す</summary>
            static void Finalizer(Il2CppReferenceArray<PlainShipRoom> __state)
            {
                if (__state != null) ShipStatus.Instance.AllRooms = __state;
            }
        }

        /// <summary>切り替えるモニター: 写す範囲の大きさを、カメラに合わせる</summary>
        [HarmonyPatch(typeof(PlanetSurveillanceMinigame), nameof(PlanetSurveillanceMinigame.NextCamera))]
        static class SwitchPatch
        {
            static void Postfix(PlanetSurveillanceMinigame __instance)
            {
                if (MapRegistry.IsActive && __instance.currentCamera < _cameras.Count) __instance.Camera.orthographicSize = _cameras[__instance.currentCamera].Camera.CamSize;
            }
        }
    }
}
