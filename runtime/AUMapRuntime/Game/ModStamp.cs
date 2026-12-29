using HarmonyLib;

namespace AUMapRuntime
{
    /// <summary>MOD を使っている印を、画面の右上にいつも出す（Innersloth の MOD の規約で決められている）</summary>
    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    internal static class ModStamp
    {
        static void Prefix(ModManager __instance) => __instance.ShowModStamp();
    }
}
