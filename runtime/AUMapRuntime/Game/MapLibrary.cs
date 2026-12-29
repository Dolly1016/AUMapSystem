using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AUMapRuntime
{
    /// <summary>手元にあるマップの zip（設定 MapsFolder の *.zip）。ロビーに入るたびに読み直す（変わっていない zip は読み直さない）</summary>
    internal static class MapLibrary
    {
        internal static readonly List<MapPackage> All = new();
        static readonly Dictionary<string, (DateTime Time, long Length, MapPackage Package)> _cache = new(StringComparer.OrdinalIgnoreCase);

        internal static string Folder
        {
            get
            {
                var v = Plugin.MapsFolder.Value;
                if (string.IsNullOrEmpty(v)) v = "AUMaps";
                return Path.IsPathRooted(v) ? v : Path.Combine(BepInEx.Paths.BepInExRootPath, v);
            }
        }

        internal static void Refresh()
        {
            All.Clear();
            try
            {
                Directory.CreateDirectory(Folder);
                foreach (var path in Directory.GetFiles(Folder, "*.zip").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    var info = new FileInfo(path);
                    if (!_cache.TryGetValue(path, out var c) || c.Time != info.LastWriteTimeUtc || c.Length != info.Length)
                    {
                        try
                        {
                            c = (info.LastWriteTimeUtc, info.Length, MapPackage.Open(path));
                            Log.LogInfo($"maps: {c.Package.FileName} name={c.Package.Name} sha256={c.Package.Sha256.Substring(0, 12)}");
                        }
                        catch (Exception e)
                        {
                            Log.LogWarning($"maps: {Path.GetFileName(path)} を読めません: {e.Message}");
                            c = (info.LastWriteTimeUtc, info.Length, null);
                        }
                        _cache[path] = c;
                    }
                    if (c.Package != null && All.All(p => p.Sha256 != c.Package.Sha256)) All.Add(c.Package);
                }
            }
            catch (Exception e) { Log.LogError($"maps: {Folder} を読めません: {e.Message}"); }
        }

        internal static MapPackage Find(string sha256) => string.IsNullOrEmpty(sha256) ? null : All.FirstOrDefault(p => p.Sha256 == sha256);
    }
}
