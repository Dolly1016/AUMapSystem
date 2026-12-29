namespace AUMapSystem.Core;

/// <summary>
/// アセットの定義に書く項目 1 つ。説明の文章は Ui.ja.json の assetField.節.項目（節によらない物は assetField.項目）。
/// Model は、中身の型（aumap-cli が、その項目も説明する）
/// </summary>
public sealed record AssetField(string Key, string Type, params string[] Values)
{
    public const string Number = "number", Text = "string", Flag = "bool", Color = "\"#RRGGBB\"", File = "file", Asset = "asset", Json = "object";

    public Type? Model { get; init; }

    public string Description(string section) => UiText.Find($"assetField.{section}.{Key}") ?? UiText.T($"assetField.{Key}");

    /// <summary>どの種類にも書ける項目</summary>
    public static readonly IReadOnlyList<AssetField> Common = [new("name", Text), new("source", Json)];
    /// <summary>スクリプトで描く種類の項目</summary>
    public static readonly IReadOnlyList<AssetField> Scripted = [new("script", File), new("values", Json), new("lineColor", Color)];
}
