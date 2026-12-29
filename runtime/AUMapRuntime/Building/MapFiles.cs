using System.IO;
using System.Text;

namespace AUMapRuntime
{
    /// <summary>
    /// マップを組み立てる処理が読むファイル。今の組み立てでは、選んだマップの zip（Current）の中から読む。
    /// パスは zip の中の相対パス（"b-xxxx.json" など。区切りは / でも \ でもよい）
    /// </summary>
    internal static class MapFiles
    {
        internal static MapPackage Current;

        internal static bool Exists(string path) => Current != null && Current.Exists(path);

        internal static byte[] ReadBytes(string path)
            => Current?.Read(path) ?? throw new FileNotFoundException($"{Current?.FileName ?? "(マップ無し)"} に {path} がありません", path);

        internal static string ReadText(string path)
        {
            var b = ReadBytes(path);
            int skip = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
            return Encoding.UTF8.GetString(b, skip, b.Length - skip);
        }
    }
}
