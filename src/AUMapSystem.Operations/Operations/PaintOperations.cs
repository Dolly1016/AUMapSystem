using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Operations;

/// <summary>背景の描き込みを変える操作。描き込みは、名前か "#番号"（描く順。0 が一番奥）で指す</summary>
public abstract record PaintOperation : Operation
{
    public required string Background { get; init; }
    string label = "";
    protected override string LabelName(MapDraft draft) => label;

    protected static int Find(BackgroundSpec bg, string selector)
    {
        var all = bg.Paint ?? new();
        int k = selector.StartsWith('#') ? int.TryParse(selector[1..], out var i) && i < all.Count ? i : -1 : all.FindIndex(p => p.Id != null && Names.Same(p.Id, selector));
        return k >= 0 ? k : throw new OperationException("op.error.unknownPaint", new { name = selector, background = bg.Id });
    }

    /// <summary>描き込みの並びを置き換える（changed は、ラベルに出す描き込みの番号）</summary>
    protected void Put(MapDraft draft, BackgroundSpec bg, IEnumerable<PaintSpec> paint, int changed)
    {
        var next = bg with { Paint = ListEdits.OrNull(paint) };
        label = Named.PaintLabel((next.Paint ?? bg.Paint)!, changed);
        Backgrounds.Put(draft, bg, next);
    }

    protected static void CheckName(BackgroundSpec bg, string? name, int except)
    {
        if (name != null && (bg.Paint ?? new()).Where((_, i) => i != except).Any(p => p.Id != null && Names.Same(p.Id, name))) throw new OperationException("op.error.paintName", new { name });
    }

    protected (BackgroundSpec Background, int Index, PaintSpec Scatter) Scatter(MapDraft draft, string selector)
    {
        var bg = draft.Background(Background);
        int k = Find(bg, selector);
        return bg.Paint![k] is { Kind: "scatter" } q ? (bg, k, q) : throw new OperationException("op.error.notScatter", new { name = Named.PaintLabel(bg.Paint, k) });
    }

    /// <summary>散布 k の範囲の画像を置き換える</summary>
    protected void PutMask(MapDraft draft, BackgroundSpec bg, int k, PaintMaskSpec spec, PaintMask mask)
    {
        draft.SetImage(spec.Image, new ScatterMask(mask));
        Put(draft, bg, bg.Paint!.Select((p, i) => i == k ? p with { Mask = spec } : p), k);
    }

    /// <summary>新しい範囲の画像のファイル</summary>
    protected static string NewFile(MapDraft draft, BackgroundSpec bg)
    {
        var stem = $"{ProjectFiles.PaintDir}/{string.Concat(bg.Id.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'))}";
        for (int i = 1; ; i++)
            if ($"{stem}-{i}.png" is var file && !draft.Files.Exists(file) && !(bg.Paint ?? new()).Any(p => p.Mask != null && Names.Same(p.Mask.Image, file))) return file;
    }
}

[Operation("paint.add", "meshEditor.addPaint")]
public sealed record AddPaint : PaintOperation
{
    public required Patch<PaintSpec> Set { get; init; }
    /// <summary>この描き込みの手前（before）か奥（after）に入れる。どちらも書かなければ、一番手前</summary>
    public string? Before { get; init; }
    public string? After { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var bg = draft.Background(Background);
        var added = Backgrounds.Resolve(draft, Set.Apply(new PaintSpec()));
        CheckName(bg, added.Id, -1);
        var all = (bg.Paint ?? new()).ToList();
        int at = Before == null && After == null ? all.Count : Find(bg, ListEdits.Target(Before, After)) + (Before != null ? 1 : 0);
        all.Insert(at, added);
        Put(draft, bg, all, at);
        return null;
    }
}

[Operation("paint.set", "meshEditor.paintLabel")]
public sealed record SetPaint : PaintOperation
{
    public required string Paint { get; init; }
    public required Patch<PaintSpec> Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var bg = draft.Background(Background);
        int k = Find(bg, Paint);
        var (was, now) = (bg.Paint![k], Backgrounds.Resolve(draft, Set.Apply(bg.Paint[k])));
        CheckName(bg, now.Id, k);
        // 名前を変えたら、それを配置先にしている散布も合わせる
        Put(draft, bg, bg.Paint.Select((p, i) => i == k ? now : was.Id != null && now.Id != null && p.Within != null && Names.Same(p.Within, was.Id) ? p with { Within = now.Id } : p), k);
        return null;
    }
}

[Operation("paint.remove", "meshEditor.removePaint")]
public sealed record RemovePaint : PaintOperation
{
    public required string Paint { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var bg = draft.Background(Background);
        int k = Find(bg, Paint);
        Put(draft, bg, bg.Paint!.Where((_, i) => i != k), 0);
        return null;
    }
}

[Operation("paint.order", "meshEditor.orderPaint")]
public sealed record OrderPaint : PaintOperation
{
    public required string Paint { get; init; }
    public string? Before { get; init; }
    public string? After { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var bg = draft.Background(Background);
        var (k, target) = (Find(bg, Paint), Find(bg, ListEdits.Target(Before, After)));
        if (k == target) return null;
        var all = bg.Paint!.ToList();
        all.RemoveAt(k);
        int at = target - (k < target ? 1 : 0) + (Before != null ? 1 : 0);   // 並びは奥から。before（手前）は、並びでは次
        all.Insert(at, bg.Paint![k]);
        Put(draft, bg, all, at);
        return null;
    }
}

[Operation("scatter.paint", "meshEditor.maskPaint")]
public sealed record PaintScatter : PaintOperation
{
    public required string Paint { get; init; }
    public required List<WorldPoint> Points { get; init; }
    /// <summary>ブラシの直径（ワールドの長さ）</summary>
    public required double Size { get; init; }
    public bool? Erase { get; init; }

    public override string? Apply(MapDraft draft)
    {
        const double Limit = 500;   // 範囲の画像が大きくなりすぎない所まで
        if (Points.Count == 0 || Points.Any(p => !(Math.Abs(p.X) <= Limit && Math.Abs(p.Y) <= Limit))) throw new OperationException("op.error.badValue", new { path = "points" });
        if (Size is not (> 0 and <= 1000)) throw new OperationException("op.error.badValue", new { path = "size" });
        var (bg, k, q) = Scatter(draft, Paint);
        var (spec, mask) = q.Mask is { } m && ScatterMask.Read(draft.Files, m.Image) is { } read ? (m, read) : Create(draft, bg);
        var stroke = new ScatterStroke(spec, mask, Size, Erase == true);
        foreach (var p in Points) stroke.LineTo(p);
        PutMask(draft, bg, k, stroke.Spec, stroke.Mask);
        return null;
    }

    /// <summary>背景の輪郭が入る、新しい範囲。範囲を塗っていない散布は配置先の全体に置くので、消し始めるときは全体を範囲にする</summary>
    (PaintMaskSpec, PaintMask) Create(MapDraft draft, BackgroundSpec bg)
    {
        if (bg.Shape.Problem() is { } problem) throw new OperationException(DiagnosticCode.ShapeInvalid, new { error = problem });
        var o = ShapeEdits.Outline(bg.Shape);
        return ScatterStroke.New(NewFile(draft, bg), o.Min(p => p.X), o.Min(p => p.Y), o.Max(p => p.X), o.Max(p => p.Y), Erase == true);
    }
}

[Operation("scatter.import", "op.label.importScatter")]
public sealed record ImportScatter : PaintOperation
{
    public required string Paint { get; init; }
    /// <summary>PNG（マップのディレクトリからの相対パスか絶対パス）</summary>
    public required string File { get; init; }
    /// <summary>画像の左下の角（ワールド座標）。書かなければ今の値</summary>
    public WorldPoint? Origin { get; init; }
    public double? Ppu { get; init; }

    public override string? Apply(MapDraft draft)
    {
        if (Ppu is <= 0) throw new OperationException("op.error.badValue", new { path = "ppu" });
        var (bg, k, q) = Scatter(draft, Paint);
        PaintMask mask;
        try { mask = ScatterMask.Open(System.IO.File.ReadAllBytes(draft.Files.FullPath(File))).Pixels; }
        catch (Exception e) when (MapDraft.Unreadable(e)) { throw new OperationException("op.error.imageFile", new { file = File, message = e.Message }); }
        var origin = Origin ?? q.Mask?.Origin ?? throw new OperationException("op.error.missing", new { path = "scatter.import.origin" });
        PutMask(draft, bg, k, new PaintMaskSpec { Image = q.Mask?.Image ?? NewFile(draft, bg), Origin = origin, Ppu = Ppu ?? q.Mask?.Ppu }, mask);
        return null;
    }
}
