using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>操作の名前（aumap-cli の "op"）と、記録に出すラベルの文章のキー</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class OperationAttribute(string name, string label) : Attribute
{
    public string Name { get; } = name;
    public string LabelKey { get; } = label;
}

/// <summary>操作を適用できない理由。文章は Ui.ja.json の key</summary>
public sealed class OperationException : Exception
{
    public string Kind { get; }
    /// <summary>診断のコードで断ったときの、そのコードと値</summary>
    public DiagnosticException? Diagnostic { get; }
    public OperationException(string key, object? args = null) : base(UiText.T(key, args)) => Kind = key[(key.LastIndexOf('.') + 1)..];
    public OperationException(DiagnosticCode code, object? args = null) : base(DiagnosticText.Format(code, DiagnosticArgs.From(args))) => (Kind, Diagnostic) = (code.ToString(), new DiagnosticException(code, args));
}

/// <summary>
/// マップへの操作 1 つ。引数はプロパティ（JSON のキーは camelCase。required の物は必ず書く）。
/// 建物・ドアなどを指す引数は、UID・表示名・この回に付けた別名（"$名前"）のどれでもよい（MapDraft が探す）
/// </summary>
public abstract record Operation
{
    /// <summary>draft を変える。何かを追加する操作は、その UID を返す</summary>
    public abstract string? Apply(MapDraft draft);

    /// <summary>アセットプロジェクトでも使える操作か（ほかは、マップでだけ使える）</summary>
    public virtual bool ForAssetProject => false;
    /// <summary>移動装置の端の位置を、自分で決める操作か（ほかの操作の後では、傾いたはしごをまっすぐに直す）</summary>
    public virtual bool ShapesTransports => false;

    /// <summary>記録のラベルに入れる名前（適用した後に呼ぶ）</summary>
    protected virtual string LabelName(MapDraft draft) => "";
    /// <summary>接続先の名前（接続の操作だけ）</summary>
    protected virtual string LabelParent(MapDraft draft) => "";

    public string Label(MapDraft draft)
    {
        var name = LabelName(draft);
        return UiText.T(OperationCatalog.Of(this).LabelKey, new { name, id = name, parent = LabelParent(draft) });
    }
}
