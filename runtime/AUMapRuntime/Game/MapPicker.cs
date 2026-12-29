using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// ロビーの設定のマップ選択（GameOptionsMapPicker）に、追加マップのボタンを足す。
    ///   ボタン      マップの zip ごとに 1 つ足し、全部が元の 6 つと同じ幅に収まるように間隔と大きさを縮める。
    ///               1 つ目はゲームが作るボタン（mapId 6）、2 つ目からはその複製。
    ///   選ぶ        押した zip を選び、mapId を 6 にする（ホスト）。選択中のボタンを押し直す方式は、実際のクリックでは効かなかった。
    ///   絵          ボタンはそれぞれの zip、大きな絵は選んでいる zip のミニマップの絵（無ければ土台の Skeld の絵）。
    ///               マップ名の絵（NameImage）の代わりに、マップの名前を文字で出す
    /// </summary>
    internal static class MapPicker
    {
        /// <summary>足したマップの行と、その表の土台（Skeld）の行（表ごとに絵の大きさが違う。絵を替えるときに全部替える）</summary>
        static readonly List<(MapIconByName Entry, MapIconByName Base)> _entries = new();
        static GameOptionsMapPicker _picker;
        static TextMeshPro _label;
        static readonly Dictionary<string, Texture2D> _tex = new();
        static readonly Dictionary<(string Sha, int Like), Sprite> _fitted = new();
        /// <summary>追加マップのボタン（1 つ目はゲームが作った物）と、その zip</summary>
        static readonly List<(MapSelectButton Button, MapPackage Package)> _buttons = new();
        static bool _customBefore;
        /// <summary>複製のボタンから、ゲームが作ったボタンの処理を呼んでいる間</summary>
        static bool _forwarding;
        /// <summary>押されて、これから選ぶ zip</summary>
        static MapPackage _choosing;

        /// <summary>土台の行から、追加マップの行を作る（list に既にあれば作らない）</summary>
        internal static void AddEntry(Il2CppSystem.Collections.Generic.List<MapIconByName> list)
        {
            if (list == null) return;
            MapIconByName baseIcon = null;
            foreach (var icon in list)
            {
                if ((byte)icon.Name == MapRegistry.Id) return;
                if ((byte)icon.Name == MapRegistry.BaseId) baseIcon = icon;
            }
            if (baseIcon == null) { Log.LogWarning("picker: 土台マップのアイコンが見つかりません"); return; }
            var e = new MapIconByName { Name = (MapNames)MapRegistry.Id, MapIcon = baseIcon.MapIcon, MapImage = baseIcon.MapImage, NameImage = null };
            list.Add(e);
            _entries.Add((e, baseIcon));
            UpdateSprites();
        }

        /// <summary>選んでいる zip のミニマップの絵で、ボタンと大きな絵を作る（表ごとの土台の絵の大きさに収める）</summary>
        static void UpdateSprites()
        {
            var pkg = MapSelection.Package;
            _entries.RemoveAll(x => x.Entry == null || x.Base == null);
            foreach (var (e, b) in _entries)
            {
                e.MapIcon = Fitted(pkg, b.MapIcon);
                e.MapImage = Fitted(pkg, b.MapImage);
            }
        }

        static Sprite Fitted(MapPackage pkg, Sprite like)
        {
            if (pkg == null || like == null) return like;
            if (!_tex.TryGetValue(pkg.Sha256, out var tex) || (tex == null && tex is not null)) _tex[pkg.Sha256] = tex = MinimapTexture(pkg);
            if (tex == null) return like;
            var key = (pkg.Sha256, like.GetInstanceID());
            if (!_fitted.TryGetValue(key, out var s) || s == null) _fitted[key] = s = Fit(tex, like);
            return s;
        }

        /// <summary>ミニマップの絵（赤の濃淡のマスク）を、ゲームのミニマップのような青に塗った絵</summary>
        static Texture2D MinimapTexture(MapPackage pkg)
        {
            var prev = MapFiles.Current;
            MapFiles.Current = pkg;
            try
            {
                var mm = MiniJson.Parse(MapFiles.ReadText("Minimap.json")) as Dictionary<string, object>;
                if (mm == null || !(mm.TryGetValue("image", out var img) && img is string file)) return null;
                var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                ImageConversion.LoadImage(src, MapFiles.ReadBytes(file));
                var px = src.GetPixels32();
                var fill = new Color32(13, 51, 255, 255);
                for (int i = 0; i < px.Length; i++)
                {
                    var c = px[i];
                    if (c.a == 0) continue;
                    bool line = c.g > 200 && c.b > 200;   // 白い線
                    px[i] = line ? new Color32(255, 255, 255, c.a) : new Color32(fill.r, fill.g, fill.b, c.a);
                }
                var tex = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false) { name = "AUMapIcon", wrapMode = TextureWrapMode.Clamp };
                tex.SetPixels32(px);
                tex.Apply();
                return tex;
            }
            catch (System.Exception e) { Log.LogWarning($"picker: {pkg.FileName} のミニマップの絵を読めません: {e.Message}"); return null; }
            finally { MapFiles.Current = prev; }
        }

        /// <summary>like と同じ大きさ（ワールド単位）に収まるスプライト（縦横比は保つ）</summary>
        static Sprite Fit(Texture2D tex, Sprite like)
        {
            float ppu = 100f;
            if (like != null)
            {
                var size = like.bounds.size;
                if (size.x > 0 && size.y > 0) ppu = Mathf.Max(tex.width / size.x, tex.height / size.y);
            }
            var s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), ppu);
            s.name = "AUMapIcon";
            return s;
        }

        /// <summary>ボタンを足したあと、元の 6 つの幅に収まるように並べ直す</summary>
        static void Layout(GameOptionsMapPicker picker)
        {
            var buttons = new List<MapSelectButton>();
            foreach (var b in picker.mapButtons) if (b.MapID != MapRegistry.Id) buttons.Add(b);
            foreach (var (b, _) in _buttons) buttons.Add(b);
            if (buttons.Count <= 6) return;
            int n = buttons.Count;
            float spacing = picker.SpacingX * 5f / (n - 1);
            float scale = spacing / picker.SpacingX;
            for (int i = 0; i < n; i++)
            {
                var t = buttons[i].transform;
                t.localPosition = new Vector3(picker.StartPosX + i * spacing, t.localPosition.y, t.localPosition.z);
                t.localScale = t.localScale * scale;
            }
        }

        /// <summary>絵と名前を、選んでいるマップに合わせる</summary>
        internal static void Refresh()
        {
            UpdateSprites();
            var picker = _picker;
            if (picker != null)
            {
                bool custom = picker.selectedMapId == MapRegistry.Id;
                if (custom && picker.MapImage != null)
                {
                    foreach (var m in picker.AllMapIcons)
                        if ((byte)m.Name == MapRegistry.Id) picker.MapImage.sprite = m.MapImage;
                }
                if (picker.MapName != null && _label == null)
                {
                    _label = Object.Instantiate(picker.Labeltext, picker.MapName.transform.parent);
                    _label.name = "AUMapName";
                    var tr = _label.GetComponent<TextTranslatorTMP>();   // 複製元の「マップ」の訳で上書きされないように
                    if (tr != null) Object.DestroyImmediate(tr);
                    _label.transform.position = picker.MapName.transform.position;
                    _label.alignment = TextAlignmentOptions.Center;
                    _label.enableWordWrapping = false;
                }
                if (_label != null)
                {
                    _label.gameObject.SetActive(custom);
                    _label.text = MapSelection.Name ?? Texts.DefaultMapName;
                }
                UpdateButtons(custom);
            }
            var gsm = DestroyableSingleton<GameStartManager>.InstanceExists ? DestroyableSingleton<GameStartManager>.Instance : null;
            var opts = GameOptionsManager.Instance?.CurrentGameOptions;
            if (gsm != null && opts != null && opts.MapId == MapRegistry.Id) gsm.UpdateMapImage((MapNames)MapRegistry.Id);
        }

        static bool IsLobbyPicker(GameOptionsMapPicker p) => p.GetIl2CppType().Name == nameof(GameOptionsMapPicker);

        [HarmonyPatch(typeof(GameOptionsMapPicker), nameof(GameOptionsMapPicker.Initialize))]
        static class InitializePatch
        {
            static void Prefix(GameOptionsMapPicker __instance)
            {
                if (!IsLobbyPicker(__instance)) return;
                MapLibrary.Refresh();
                if (MapLibrary.All.Count == 0) return;
                if (AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost) MapSelection.HostEnsure();
                AddEntry(__instance.AllMapIcons);
            }

            static void Postfix(GameOptionsMapPicker __instance)
            {
                if (!IsLobbyPicker(__instance) || MapLibrary.All.Count == 0) return;
                _picker = __instance;
                _label = null;
                AddButtons(__instance);
                Refresh();
            }
        }

        internal static MapSelectButton ButtonAt(int index) => index >= 0 && index < _buttons.Count ? _buttons[index].Button : null;

        /// <summary>zip ごとのボタンを作る（1 つ目はゲームが作った mapId 6 のボタンを使う）</summary>
        static void AddButtons(GameOptionsMapPicker picker)
        {
            foreach (var (b, _) in _buttons) if (b != null && b.name.StartsWith("AUMapButton_")) Object.Destroy(b.gameObject);
            _buttons.Clear();
            MapSelectButton first = null;
            foreach (var b in picker.mapButtons) if (b.MapID == MapRegistry.Id) first = b;
            if (first == null) { Log.LogWarning("picker: 追加マップのボタンがありません"); return; }
            for (int i = 0; i < MapLibrary.All.Count; i++)
            {
                var pkg = MapLibrary.All[i];
                var b = first;
                if (i > 0)
                {
                    b = Object.Instantiate(first, first.transform.parent);
                    b.name = "AUMapButton_" + pkg.Name;
                    b.Button.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
                }
                b.Button.OnClick.AddListener((System.Action)(() => OnCustomClick(pkg)));
                _buttons.Add((b, pkg));
            }
            Layout(picker);
            Log.LogInfo($"picker: buttons={string.Join(", ", MapLibrary.All.ConvertAll(p => p.Name))}");
        }

        /// <summary>
        /// 追加マップのボタンが押された。複製のボタンなら、ゲームが作ったボタンの処理を先に呼んで mapId を 6 にする。
        /// ゲームの設定（mapId 6）もここで全員に送る（ボタンから呼ばれる SelectMap へのパッチは呼ばれなかった。実測）
        /// </summary>
        static void OnCustomClick(MapPackage pkg)
        {
            if (_forwarding || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
            Log.LogInfo($"picker: {pkg.FileName} のボタンが押された");
            if (_picker != null && _picker.selectedMapId != MapRegistry.Id && _buttons.Count > 0)
            {
                (_forwarding, _choosing) = (true, pkg);
                try { _buttons[0].Button.Button.OnClick.Invoke(); }
                catch (System.Exception e) { Log.LogWarning($"picker: ゲームのボタンの処理で例外: {e.Message}"); }   // 続けて選ぶ
                finally { (_forwarding, _choosing) = (false, null); }
            }
            Choose(pkg);
        }

        /// <summary>ホスト: マップを選ぶ（mapId も 6 にする。設定の画面を開いていなくてもよい）</summary>
        static void Choose(MapPackage pkg)
        {
            var opts = GameOptionsManager.Instance?.CurrentGameOptions;
            if (opts != null && opts.MapId != MapRegistry.Id) opts.SetByte(AmongUs.GameOptions.ByteOptionNames.MapId, MapRegistry.Id);
            MapSelection.HostSelect(pkg);
            MapSelection.SyncOptions();
            Refresh();
        }

        /// <summary>ホスト（ロビー）: キーで次のマップにする。設定の画面が開いていれば、そのボタンを押したのと同じにする</summary>
        internal static void Next()
        {
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
            MapLibrary.Refresh();
            var all = MapLibrary.All;
            if (all.Count == 0) { Runner.Notify(Texts.NoMap); return; }
            bool custom = GameOptionsManager.Instance?.CurrentGameOptions?.MapId == MapRegistry.Id;
            var pkg = custom ? all[(all.IndexOf(MapSelection.Package) + 1) % all.Count] : MapSelection.Package ?? all[0];
            if (_picker != null) OnCustomClick(pkg); else Choose(pkg);
            Runner.Notify(Texts.Selected(MapSelection.Name));
        }

        /// <summary>ボタンの絵と、どれを選択中に見せるか</summary>
        static void UpdateButtons(bool custom)
        {
            _buttons.RemoveAll(x => x.Button == null);
            Sprite like = null;
            foreach (var (e, b) in _entries) if (_picker.AllMapIcons.Contains(e)) like = b.MapIcon;
            foreach (var (b, pkg) in _buttons)
            {
                if (like != null) foreach (var r in b.MapIcon) if (r != null) r.sprite = Fitted(pkg, like);
                b.Button.SelectButton(custom && pkg == MapSelection.Package);
            }
        }

        /// <summary>毎フレーム（ロビー）: いま追加マップを選んでいるかを覚えておく（押されたときに、押す前の状態として使う）</summary>
        internal static void Tick()
        {
            bool now = _picker != null && _picker.selectedMapId == MapRegistry.Id;
            if (now != _customBefore) Refresh();   // ほかのマップを選んだら、名前を隠す
            _customBefore = now;
        }

        [HarmonyPatch(typeof(GameOptionsMapPicker), nameof(GameOptionsMapPicker.SelectMap), new[] { typeof(int) })]
        static class SelectIdPatch
        {
            static void Postfix(GameOptionsMapPicker __instance)
            {
                if (IsLobbyPicker(__instance) && __instance == _picker) Refresh();
            }
        }

        /// <summary>
        /// マップを替えると、ゲームは「設定を変えた」知らせに入れる名前を、マップの数だけの表から引く。
        /// 追加マップは表に無く、例外でボタンの処理が途切れるので（実測）、マップの名前を返す
        /// </summary>
        [HarmonyPatch(typeof(MapSelectionGameSetting), nameof(MapSelectionGameSetting.GetValueString))]
        static class SettingNamePatch
        {
            static bool Prefix(MapSelectionGameSetting __instance, float value, ref string __result)
            {
                if (__instance.Values != null && (int)value < __instance.Values.Length) return true;
                var pkg = _choosing ?? (_buttons.Count > 0 ? _buttons[0].Package : null);
                __result = pkg?.DisplayName(Texts.Language) ?? MapSelection.Name ?? Texts.DefaultMapName;
                return false;
            }
        }

        /// <summary>
        /// ロビーの画面（GameStartManager）は mapId のアイコンを AllMapIcons から毎フレーム探していて、
        /// 見つからないと Update が NullReferenceException を出し続ける（実測）。追加マップの行を足す（ホストもクライアントも）
        /// </summary>
        [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
        static class GameStartManagerStartPatch
        {
            static void Postfix(GameStartManager __instance) => AddEntry(__instance.AllMapIcons);
        }
    }
}
