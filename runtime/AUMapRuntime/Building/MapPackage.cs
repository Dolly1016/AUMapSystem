using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AUMapRuntime
{
    /// <summary>
    /// マップの zip（aumap-render build --zip の出力。目録 MapManifest.json と、目録の files のファイル）。
    /// 目録が zip の直下に無ければ、目録のある一番浅いフォルダーを根にする（フォルダーごと zip にした物も読める）。
    /// 全員が同じマップで遊んでいるかは、zip のファイルそのものの sha256 で比べる
    /// </summary>
    internal sealed class MapPackage
    {
        internal const string ManifestFile = "MapManifest.json";
        internal const string DefinitionFile = "MapDefinition.json";

        internal string Path { get; private set; }
        internal string FileName => System.IO.Path.GetFileName(Path);
        /// <summary>zip のファイルの sha256（小文字の 16 進）</summary>
        internal string Sha256 { get; private set; }
        /// <summary>目録の name</summary>
        internal string Name { get; private set; }
        /// <summary>マップ定義の displayName（言語名 → 名前。English / Japanese など）</summary>
        internal Dictionary<string, string> DisplayNames { get; } = new();

        readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        static string Normalize(string p)
        {
            p = (p ?? "").Replace('\\', '/');
            while (p.StartsWith("./")) p = p.Substring(2);
            return p.TrimStart('/');
        }

        internal bool Exists(string path) => _files.ContainsKey(Normalize(path));
        internal byte[] Read(string path) => _files.TryGetValue(Normalize(path), out var b) ? b : null;

        /// <summary>言語（TranslationController の言語名。"Japanese" など）での表示名。無ければ英語、それも無ければ目録の name</summary>
        internal string DisplayName(string language)
        {
            if (language != null && DisplayNames.TryGetValue(language, out var s) && !string.IsNullOrEmpty(s)) return s;
            if (DisplayNames.TryGetValue("English", out s) && !string.IsNullOrEmpty(s)) return s;
            return string.IsNullOrEmpty(Name) ? System.IO.Path.GetFileNameWithoutExtension(Path) : Name;
        }

        /// <summary>zip を読む。マップの zip でなければ例外</summary>
        internal static MapPackage Open(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var pkg = new MapPackage { Path = path };
            using (var sha = SHA256.Create())
                pkg.Sha256 = string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2")));
            using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
            {
                var manifest = zip.Entries
                    .Select(e => Normalize(e.FullName))
                    .Where(n => n == ManifestFile || n.EndsWith("/" + ManifestFile, StringComparison.OrdinalIgnoreCase) || string.Equals(n, ManifestFile, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(n => n.Count(c => c == '/')).FirstOrDefault()
                    ?? throw new InvalidDataException($"{ManifestFile} がありません");
                var root = manifest.Substring(0, manifest.Length - ManifestFile.Length);
                foreach (var e in zip.Entries)
                {
                    var n = Normalize(e.FullName);
                    if (n.EndsWith("/") || !n.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    using var s = e.Open();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    pkg._files[n.Substring(root.Length)] = ms.ToArray();
                }
            }
            var prev = MapFiles.Current;
            MapFiles.Current = pkg;
            try
            {
                var m = (Dictionary<string, object>)MiniJson.Parse(MapFiles.ReadText(ManifestFile));
                pkg.Name = m.TryGetValue("name", out var n) ? n as string : null;
                if (MapFiles.Exists(DefinitionFile)
                    && MiniJson.Parse(MapFiles.ReadText(DefinitionFile)) is Dictionary<string, object> d
                    && d.TryGetValue("displayName", out var dn) && dn is Dictionary<string, object> names)
                    foreach (var kv in names)
                        if (kv.Value is string v) pkg.DisplayNames[kv.Key] = v;
            }
            finally { MapFiles.Current = prev; }
            return pkg;
        }
    }
}
