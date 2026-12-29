namespace AUMapSystem.Core;

/// <summary>屋外のオブジェクトのパララックス</summary>
public static class ObjectParallax
{
    /// <summary>使えるのは、「背景の後ろ」に描く、見せるだけの物</summary>
    public static bool Allowed(PlacedObject o) => o.Layer == ObjectLayers.Under && o.Console == null && o.Device == null;
}
