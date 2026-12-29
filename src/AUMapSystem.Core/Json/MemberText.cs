using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AUMapSystem.Core;

/// <summary>
/// データの型とプロパティの説明。コードの文書コメントを、ビルドで出来る XML（DLL の横の &lt;アセンブリ名&gt;.xml）から読む。
/// ツールの説明（aumap-cli ops など）は、ここから作る
/// </summary>
public static class MemberText
{
    static readonly Dictionary<Assembly, Dictionary<string, XElement>> Files = new();

    public static string? Of(Type type) => Text(type.Assembly, "T:" + IdOf(type));

    public static string? Of(PropertyInfo p) =>
        Text(p.DeclaringType!.Assembly, $"P:{IdOf(p.DeclaringType)}.{p.Name}") ?? Parameter(p.DeclaringType, p.Name);

    /// <summary>メソッドの説明。同じ名前のメソッドは、1 つだけの前提</summary>
    public static string? Of(MethodInfo m)
    {
        var id = $"M:{IdOf(m.DeclaringType!)}.{m.Name}";
        var found = Members(m.DeclaringType!.Assembly).FirstOrDefault(x => x.Key == id || x.Key.StartsWith(id + "(", StringComparison.Ordinal));
        return found.Value == null ? null : Plain(found.Value.Element("summary"));
    }

    /// <summary>主コンストラクターの引数から出来るプロパティは、型の param に説明がある</summary>
    static string? Parameter(Type type, string name) =>
        Members(type.Assembly).GetValueOrDefault("T:" + IdOf(type))?.Elements("param").FirstOrDefault(e => (string?)e.Attribute("name") == name) is { } e ? Plain(e) : null;

    static string? Text(Assembly assembly, string id)
    {
        if (Members(assembly).GetValueOrDefault(id) is not { } member) return null;
        // inheritdoc は、同じ説明を持つほかのメンバーを指す
        if ((string?)member.Element("inheritdoc")?.Attribute("cref") is not { } from) return Plain(member.Element("summary"));
        return AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name!.StartsWith("AUMapSystem.", StringComparison.Ordinal))
            .Select(a => Members(a).GetValueOrDefault(from)).OfType<XElement>().Select(m => Plain(m.Element("summary"))).FirstOrDefault();
    }

    static string? Plain(XElement? e) => e == null ? null : Regex.Replace(e.Value, @"\s*\n\s*", " ").Trim() is { Length: > 0 } s ? s : null;

    static string IdOf(Type t) => (t.IsGenericType ? t.GetGenericTypeDefinition() : t).FullName!.Replace('+', '.');

    static Dictionary<string, XElement> Members(Assembly assembly)
    {
        if (Files.TryGetValue(assembly, out var members)) return members;
        var path = Path.Combine(AppContext.BaseDirectory, assembly.GetName().Name + ".xml");
        members = File.Exists(path) ? XDocument.Load(path).Descendants("member").ToDictionary(m => (string)m.Attribute("name")!) : new();
        return Files[assembly] = members;
    }
}
