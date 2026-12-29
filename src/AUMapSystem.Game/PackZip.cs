using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace AUMapSystem.Game;

/// <summary>
/// 取り出したパックの zip: pack.json と画像のファイル。中身が同じなら同じ zip になる（並びと時刻をそろえる）。
/// マップは使うパックのバージョンと sha256 を持つので、同じゲームから作れば、どの人の手元でも同じ sha256 になるようにする
/// </summary>
public static class PackZip
{
    static readonly DateTimeOffset Stamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>zip を書く（同じ所の .tmp に書いてから置き換える）</summary>
    public static void Write(string zipPath, JsonObject manifest, IReadOnlyDictionary<string, byte[]> files)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath))!);
        var tmp = zipPath + ".tmp";
        using (var fs = File.Create(tmp))
        using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            void Add(string name, byte[] bytes)
            {
                var e = z.CreateEntry(name, CompressionLevel.Optimal);
                e.LastWriteTime = Stamp;
                using var s = e.Open();
                s.Write(bytes);
            }
            var opts = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            Add("pack.json", System.Text.Encoding.UTF8.GetBytes(manifest.ToJsonString(opts).Replace("\r\n", "\n") + "\n"));
            foreach (var (inner, bytes) in files.OrderBy(kv => kv.Key, StringComparer.Ordinal)) Add(inner, bytes);
        }
        File.Move(tmp, zipPath, true);
    }
}
