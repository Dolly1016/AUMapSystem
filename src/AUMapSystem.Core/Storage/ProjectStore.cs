using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>変更で書いた 1 つのファイル。Before・After は中身の sha256（無かった・削除したなら null）</summary>
public sealed record ChangedFile(string Path, string? Before, string? After);

/// <summary>変更の記録 1 件（.aumap-history/&lt;番号&gt;/change.json）</summary>
public sealed record ChangeRecord
{
    public int Number { get; init; }
    public DateTimeOffset Time { get; init; }
    public string? Author { get; init; }
    public string Label { get; init; } = "";
    /// <summary>この変更が元に戻した変更の番号（元に戻す変更でなければ null）</summary>
    public int? Reverts { get; init; }
    public List<ChangedFile> Files { get; init; } = new();
    /// <summary>適用した操作（そのまま）</summary>
    public JsonArray? Ops { get; init; }
    /// <summary>すべてのファイルを書き終えたか。false で残っていれば途中で止まった物なので、次に開いたときに書く前へ戻す</summary>
    public bool Done { get; init; }
}

/// <summary>ほかの変更とぶつかった（読んだ後に変わっていた・ほかの処理が書いている・戻す所がその後に変わっている）</summary>
public sealed class ConflictException(string message) : Exception(message);

/// <summary>
/// マップの入力を書く、ただ 1 つの窓口。Open している間は、ほかの処理は書けない。
///   Commit  いくつかのファイルをまとめて書き、記録に残す。途中で失敗したら、どれも書く前に戻す
///   Revert  記録の変更を元に戻す（それも新しい変更として記録する）
/// 記録は &lt;マップ&gt;/.aumap-history/&lt;番号&gt;/ に置く（change.json と、書く前の中身 before/&lt;番号&gt;）
/// </summary>
public sealed class ProjectStore : IDisposable
{
    public const string HistoryDir = ".aumap-history";
    static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10), BusyTimeout = TimeSpan.FromSeconds(2);
    static readonly JsonSerializerOptions Json = new(ModelJson.Options) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly string root;
    readonly FileStream lockFile;

    ProjectStore(string root, FileStream lockFile) { this.root = root; this.lockFile = lockFile; }

    /// <summary>書く権利を取る。ほかの処理が書いていれば終わるのを待ち、待ちきれなければ ConflictException</summary>
    public static ProjectStore Open(string root, TimeSpan? timeout = null)
    {
        root = Path.GetFullPath(root);
        var dir = Path.Combine(root, HistoryDir);
        Directory.CreateDirectory(dir);
        var ignore = Path.Combine(dir, ".gitignore");
        if (!File.Exists(ignore)) File.WriteAllText(ignore, "*\n");
        var until = DateTime.UtcNow + (timeout ?? LockTimeout);
        while (true)
        {
            try
            {
                var store = new ProjectStore(root, new FileStream(Path.Combine(dir, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
                store.Recover();
                return store;
            }
            catch (IOException) when (DateTime.UtcNow < until) { Thread.Sleep(50); }
            catch (IOException) { throw new ConflictException(UiText.T("store.locked")); }
        }
    }

    public void Dispose() => lockFile.Dispose();

    /// <summary>記録の一覧（古い順）。書き終えていない物は入れない</summary>
    public static List<ChangeRecord> History(string root)
    {
        var dir = Path.Combine(root, HistoryDir);
        if (!Directory.Exists(dir)) return new();
        return Numbers(dir).Select(n => ReadRecord(Path.Combine(dir, n.ToString("D6")))).OfType<ChangeRecord>().Where(r => r.Done).ToList();
    }

    /// <summary>最後の変更の番号（まだ無ければ 0）</summary>
    public static int LastNumber(string root) => Path.Combine(root, HistoryDir) is var dir && Directory.Exists(dir) ? Numbers(dir).LastOrDefault() : 0;

    static IEnumerable<int> Numbers(string dir) =>
        Directory.GetDirectories(dir).Select(d => int.TryParse(Path.GetFileName(d), out var n) ? n : 0).Where(n => n > 0).Order();

    static ChangeRecord? ReadRecord(string dir)
    {
        var path = Path.Combine(dir, "change.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<ChangeRecord>(File.ReadAllText(path), Json) : null;
    }

    string DirOf(int number) => Path.Combine(root, HistoryDir, number.ToString("D6"));
    static string BeforePath(string dir, int index) => Path.Combine(dir, "before", index.ToString());
    static string? Sha(byte[]? b) => b == null ? null : Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    string FullPath(string relative)
    {
        var p = Path.GetFullPath(Path.Combine(root, relative));
        return p.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? p : throw new IOException(UiText.T("store.outside", new { path = relative }));
    }

    byte[]? Current(string relative) { var p = FullPath(relative); return File.Exists(p) ? File.ReadAllBytes(p) : null; }

    /// <summary>変更（相対パス → 中身。null は削除）をまとめて書いて、記録する。中身の変わらないファイルは除く。何も変わらなければ null</summary>
    public ChangeRecord? Commit(IReadOnlyDictionary<string, byte[]?> changes, string label, string? author = null, JsonArray? ops = null, int? reverts = null)
    {
        var writes = changes.Select(kv => (Path: ProjectFiles.Normalize(kv.Key), Before: Current(kv.Key), After: kv.Value))
            .Where(w => !(w.Before == null ? w.After == null : w.After != null && w.Before.AsSpan().SequenceEqual(w.After))).ToList();
        if (writes.Count == 0) return null;
        var number = Numbers(Path.Combine(root, HistoryDir)).LastOrDefault() + 1;
        var record = new ChangeRecord
        {
            Number = number, Time = DateTimeOffset.Now, Author = author, Label = label, Reverts = reverts, Ops = ops,
            Files = writes.Select(w => new ChangedFile(w.Path, Sha(w.Before), Sha(w.After))).ToList(),
        };
        // 書く前の中身と「書き終えていない」記録を先に残す。ここで止まっても、次に開いたときに戻せる
        var dir = DirOf(number);
        Directory.CreateDirectory(Path.Combine(dir, "before"));
        for (int i = 0; i < writes.Count; i++)
            if (writes[i].Before is { } before) File.WriteAllBytes(BeforePath(dir, i), before);
        WriteRecord(dir, record);
        try
        {
            foreach (var w in writes) Put(w.Path, w.After);
            record = record with { Done = true };
            WriteRecord(dir, record);
            return record;
        }
        catch
        {
            RollBack(dir, record);
            throw;
        }
    }

    /// <summary>変更 number を元に戻す。その変更で書いたファイルが、その後に変わっていれば ConflictException</summary>
    public ChangeRecord Revert(int number, string label, string? author = null)
    {
        var dir = DirOf(number);
        var record = ReadRecord(dir) is { Done: true } r ? r : throw new ConflictException(UiText.T("store.noChange", new { number }));
        var moved = record.Files.Where(f => Sha(Current(f.Path)) != f.After).Select(f => f.Path).ToList();
        if (moved.Count > 0) throw new ConflictException(UiText.T("store.changedSince", new { number, files = string.Join(", ", moved) }));
        var back = record.Files.Select((f, i) => (f, i)).ToDictionary(x => x.f.Path, x => x.f.Before == null ? null : File.ReadAllBytes(BeforePath(dir, x.i)));
        return Commit(back, label, author, reverts: number) ?? throw new ConflictException(UiText.T("store.noChange", new { number }));
    }

    /// <summary>まだ元に戻していない、いちばん新しい変更（無ければ null）</summary>
    public static ChangeRecord? LastUndoable(IReadOnlyList<ChangeRecord> history)
    {
        var reverted = history.Where(h => h.Reverts != null).Select(h => h.Reverts!.Value).ToHashSet();
        return history.LastOrDefault(h => h.Reverts == null && !reverted.Contains(h.Number));
    }

    static void WriteRecord(string dir, ChangeRecord record) => Replace(Path.Combine(dir, "change.json"), JsonSerializer.SerializeToUtf8Bytes(record, Json));

    void Put(string relative, byte[]? content)
    {
        var path = FullPath(relative);
        if (content == null) { Retry(() => File.Delete(path)); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Replace(path, content);
    }

    /// <summary>横に書いてから入れ替える（読む側が、書きかけの中身を読まないように）</summary>
    static void Replace(string path, byte[] content)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, content);
        Retry(() => File.Move(tmp, path, overwrite: true));
    }

    /// <summary>ほかの処理が読んでいる間は入れ替えられないので、少しの間だけやり直す</summary>
    static void Retry(Action write)
    {
        var until = DateTime.UtcNow + BusyTimeout;
        while (true)
        {
            try { write(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && DateTime.UtcNow < until) { Thread.Sleep(20); }
        }
    }

    /// <summary>途中で止まった変更（書き終えていない記録）を、書く前に戻す</summary>
    void Recover()
    {
        foreach (var n in Numbers(Path.Combine(root, HistoryDir)))
            if (ReadRecord(DirOf(n)) is { Done: false } record) RollBack(DirOf(n), record);
    }

    /// <summary>この変更が書いたファイルだけを戻す（ほかの物が書き換えていれば触らない）。戻したら、記録は消す</summary>
    void RollBack(string dir, ChangeRecord record)
    {
        for (int i = 0; i < record.Files.Count; i++)
        {
            var f = record.Files[i];
            if (Sha(Current(f.Path)) == f.After && f.After != f.Before) Put(f.Path, f.Before == null ? null : File.ReadAllBytes(BeforePath(dir, i)));
        }
        Directory.Delete(dir, recursive: true);
    }
}
