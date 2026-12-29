namespace AUMapSystem.Core;

/// <summary>文字で書く値の、使える値。操作の引数の検査と、説明（aumap-cli ops）の両方で使う</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ChoicesAttribute(params string[] values) : Attribute
{
    public IReadOnlyList<string> Values => values;
}

/// <summary>色を書く値（"#RRGGBB" など。MapColor で読める物）</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ColorValueAttribute : Attribute;
