using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>
/// メッシュの形: 輪郭（メッシュアセットには無い）・くり抜き・描き込み。
/// 番号: 0 は輪郭、1 からくり抜き、その後（PaintBase から）が描き込み（奥から）
/// </summary>
public sealed record MeshGeometry(ShapeSpec? Shape, IReadOnlyList<ShapeSpec> Holes, IReadOnlyList<PaintSpec> Paint)
{
    public int PaintBase => 1 + Holes.Count;
    public int Count => PaintBase + Paint.Count;
    public bool IsHole(int index) => index >= 1 && index < PaintBase;
    public bool IsPaint(int index) => index >= PaintBase && index < Count;
    public PaintSpec? PaintAt(int index) => IsPaint(index) ? Paint[index - PaintBase] : null;

    /// <summary>開いた形（帯状の線）か</summary>
    public bool IsOpen(int index) => PaintAt(index)?.Kind == "path";

    /// <summary>番号の、つまみで編集する形（帯状の線は、通る点を開いた曲線にした物。散布とスタンプには無い）</summary>
    public ShapeSpec? ShapeAt(int index) => index == 0 ? Shape : IsHole(index) ? Holes[index - 1] : PaintAt(index) switch
    {
        { Kind: "path", Points: { } points } => new ShapeSpec { Curve = points },
        { Kind: "scatter" or "stamp" or "path" } => null,
        var q => q?.Shape,
    };
}

/// <summary>
/// メッシュエディタで編集する物。背景（BackgroundMesh）か、メッシュアセット。
/// 編集は、溜めている編集（Edit）に操作を渡してする。ここでは、番号と形から、その操作を作る
/// </summary>
public abstract class MeshModel : IDisposable
{
    public PendingEdit Edit { get; }
    /// <summary>編集が変わった（ドラッグの途中を含む）</summary>
    public event Action? Changed;

    protected MeshModel(PendingEdit edit)
    {
        Edit = edit;
        edit.Changed += Notify;
    }

    void Notify() => Changed?.Invoke();
    /// <summary>ウィンドウを閉じた後は、編集を見ない（編集は、ほかのウィンドウで続くことがある）</summary>
    public void Dispose() => Edit.Changed -= Notify;

    public abstract MeshGeometry Geometry { get; }
    /// <summary>輪郭とくり抜きを持つか（メッシュアセットは、塗りつぶしだけ）</summary>
    public abstract bool HasOutline { get; }
    /// <summary>塗りつぶしの色を省略できるか（散布ブラシ。散布の色で塗る）</summary>
    public virtual bool ColorOptional => false;
    /// <summary>点を合わせる間隔</summary>
    public abstract double Grid { get; }
    /// <summary>描き込みを追加するときの、地の色</summary>
    public abstract float[] BaseColor { get; }

    /// <summary>輪郭を置き換える操作</summary>
    protected abstract JsonObject SetOutline(ShapeSpec shape);
    public abstract JsonObject SetHoles(IEnumerable<ShapeSpec> holes);
    /// <summary>描き込み k の設定を変える操作（null は、書かない状態に戻す）</summary>
    public abstract JsonObject SetPaint(int k, params (string Key, JsonNode? Value)[] set);
    /// <summary>描き込みを一番手前に追加する操作</summary>
    public abstract JsonObject AddPaint(PaintSpec paint);
    public abstract JsonObject RemovePaint(int k);
    /// <summary>描き込み k を、target の手前（front でなければ奥）に動かす操作</summary>
    public abstract JsonObject OrderPaint(int k, int target, bool front);

    /// <summary>番号 index の形を置き換える操作</summary>
    public JsonObject SetShape(int index, ShapeSpec shape)
    {
        var g = Geometry;
        if (index == 0) return SetOutline(shape);
        if (g.IsHole(index)) return SetHoles(g.Holes.Select((h, i) => i == index - 1 ? shape : h));
        return g.IsOpen(index) ? SetPaint(index - g.PaintBase, ("points", Ops.Value(shape.Curve))) : SetPaint(index - g.PaintBase, ("shape", Ops.Value(shape)));
    }
}
