using System.ComponentModel;
using System.Text.Json;

namespace AUMapSystem.Core;

/// <summary>
/// プログラムの誤りではなく、外の事情で起きる例外の見分け方。catch の when に書く
/// （どれにも当たらない例外は受け止めない。プログラムの誤りが隠れるため）
/// </summary>
public static class Faults
{
    /// <summary>ファイルを読み書きできない（使用中・権限が無い・ディレクトリが無いなど）</summary>
    public static bool IsFile(Exception e) => e is IOException or UnauthorizedAccessException;

    /// <summary>JSON の形や値の型が違う</summary>
    public static bool IsJson(Exception e) => e is JsonException or InvalidOperationException or FormatException;

    /// <summary>中身を読めない（ファイルを開けない・形式が違う・壊れている）</summary>
    public static bool IsUnreadable(Exception e) => IsFile(e) || IsJson(e) || e is InvalidDataException or ArgumentException or KeyNotFoundException;

    /// <summary>ほかのプログラム（aumap-cli など）を動かせない</summary>
    public static bool IsProcess(Exception e) => e is IOException or InvalidOperationException or Win32Exception;

    /// <summary>外のライブラリ（画像・スクリプトなど）の失敗。何の例外になるか決まっていないので、続けられない物だけを除く</summary>
    public static bool IsLibrary(Exception e) => e is not OutOfMemoryException;
}
