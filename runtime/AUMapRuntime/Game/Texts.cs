namespace AUMapRuntime
{
    /// <summary>ゲームの画面に出す文（仮。日本語と英語）</summary>
    internal static class Texts
    {
        /// <summary>今の言語名（TranslationController の言語。"Japanese" など）</summary>
        internal static string Language
        {
            get
            {
                try
                {
                    var tc = DestroyableSingleton<TranslationController>.Instance;
                    return tc != null && tc.currentLanguage != null ? tc.currentLanguage.languageID.ToString() : "English";
                }
                catch { return "English"; }
            }
        }

        static bool Ja => Language == "Japanese";

        /// <summary>マップを選んでいないときのマップ名</summary>
        internal static string DefaultMapName => Ja ? "カスタムマップ" : "Custom Map";
        internal static string NoMap => Ja ? "マップの zip がありません" : "No map zip is selected";
        internal static string Missing(string players) => Ja ? $"このマップを持っていない人がいます: {players}" : $"Some players don't have this map: {players}";
        internal static string Role(string role) => Ja ? $"役職: {role}" : $"Role: {role}";
        internal static string RoleDead => Ja ? "死んでいる間は役職を替えられません" : "You can't change roles while dead";
        internal static string Selected(string map) => Ja ? $"マップ: {map}" : $"Map: {map}";
    }
}
