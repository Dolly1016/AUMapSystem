using BepInEx.Logging;

namespace AUMapRuntime
{
    /// <summary>ログの出口（Nebula へ移すときは Nebula のログに付け替える）</summary>
    internal static class Log
    {
        internal static ManualLogSource Source;
        internal static void LogInfo(object m) => Source?.LogInfo(m);
        internal static void LogWarning(object m) => Source?.LogWarning(m);
        internal static void LogError(object m) => Source?.LogError(m);
    }
}
