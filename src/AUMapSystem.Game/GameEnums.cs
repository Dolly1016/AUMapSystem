using AUMapSystem.Core;
using AssetRipper.Primitives;
using LibCpp2IL;

namespace AUMapSystem.Game;

/// <summary>
/// ゲームの列挙型 TaskTypes / SystemTypes / SupportedLangs（言語）の番号 → 名前。アセットバンドルには番号しか入っていないので、
/// ゲームの IL2CPP のメタデータ（GameAssembly.dll と global-metadata.dat）から読む（ゲームのバージョンが変わっても、そのバージョンの名前になる）
/// </summary>
public sealed record GameEnums(IReadOnlyDictionary<long, string> TaskTypes, IReadOnlyDictionary<long, string> SystemTypes, IReadOnlyDictionary<long, string>? Languages = null)
{
    public string Task(long v) => TaskTypes.TryGetValue(v, out var n) ? n : throw new PackException(UiText.T("gameImport.enumValueMissing", new { name = "TaskTypes", value = v }));
    public string System(long v) => SystemTypes.TryGetValue(v, out var n) ? n : throw new PackException(UiText.T("gameImport.enumValueMissing", new { name = "SystemTypes", value = v }));

    public static GameEnums Load(GameFiles files)
    {
        var unity = UnityVersionOf(files.MapsBundle);
        var stdout = Console.Out;
        Console.SetOut(TextWriter.Null);   // LibCpp2IL は読んでいる途中の経過を書くので黙らせる
        bool ok;
        try { ok = LibCpp2IlMain.LoadFromFile(files.GameAssembly, files.Metadata, unity); }
        catch (Exception e) { throw new PackException(UiText.T("gameImport.assemblyFailed", new { error = e.Message })); }
        finally { Console.SetOut(stdout); }
        if (!ok || LibCpp2IlMain.TheMetadata is not { } md) throw new PackException(UiText.T("gameImport.assemblyFailed", new { error = "" }));

        Dictionary<long, string> Enum(string name)
        {
            var t = md.typeDefs.FirstOrDefault(x => x.Name == name && x.Namespace == "" && x.IsEnumType)
                    ?? throw new PackException(UiText.T("gameImport.enumMissing", new { name = name }));
            var d = new Dictionary<long, string>();
            var fields = t.Fields!;
            var values = t.FieldDefaults!;
            for (int i = 0; i < fields.Length; i++)
                if (fields[i].Name != "value__" && values[i] != null)
                    d.TryAdd(Convert.ToInt64(values[i]), fields[i].Name!);
            return d;
        }
        return new GameEnums(Enum("TaskTypes"), Enum("SystemTypes"), Enum("SupportedLangs"));
    }

    /// <summary>アセットバンドルの頭に書かれた Unity のバージョン（例 2022.3.44f1）</summary>
    static UnityVersion UnityVersionOf(string bundle)
    {
        using var r = new BinaryReader(File.OpenRead(bundle));
        string Str() { var b = new List<byte>(); for (byte c; (c = r.ReadByte()) != 0;) b.Add(c); return global::System.Text.Encoding.ASCII.GetString(b.ToArray()); }
        Str(); r.ReadBytes(4); Str();          // 署名（UnityFS）、形式のバージョン、互換のバージョン
        var v = Str();
        try { return UnityVersion.Parse(v); }
        catch { throw new PackException(UiText.T("gameImport.unityVersion", new { version = v })); }
    }
}
