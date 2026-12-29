using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>"LeftShift+M" のような設定値を解釈し、押されたかを判定する（最後のキーの押し下げ＋それ以外の同時押し）</summary>
    internal class Hotkey
    {
        readonly ConfigEntry<string> _entry;
        string _parsed;
        KeyCode[] _keys = new KeyCode[0];

        internal Hotkey(ConfigEntry<string> entry) { _entry = entry; }

        internal bool Down()
        {
            var text = _entry.Value;
            if (text != _parsed)
            {
                _parsed = text;
                var list = new List<KeyCode>();
                foreach (var part in text.Split('+'))
                {
                    if (part.Trim().Length == 0) continue;
                    if (Enum.TryParse(part.Trim(), true, out KeyCode k)) list.Add(k);
                    else Log.LogWarning($"{_entry.Definition} の '{part}' は KeyCode 名ではありません");
                }
                _keys = list.ToArray();
            }
            if (_keys.Length == 0) return false;
            for (int i = 0; i < _keys.Length - 1; i++)
                if (!Input.GetKey(_keys[i])) return false;
            return Input.GetKeyDown(_keys[_keys.Length - 1]);
        }
    }
}
