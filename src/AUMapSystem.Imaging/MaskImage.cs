using AUMapSystem.Core;
using PhotoshopFile;

namespace AUMapSystem.Imaging;

/// <summary>
/// 編集できるマスク画像（PSD）。中身は変えず、編集した物を新しく作る。
/// 読んだ PSD のうち、編集していない物（ほかのレイヤー・グループ・レイヤーのマスクなど）は、書くときもそのまま残す
/// </summary>
public sealed class MaskImage : IFileDraft
{
    /// <summary>参考用のマップ画像のレイヤー（マスクとしては使わない）</summary>
    public const string ReferenceLayer = "MapImage";

    /// <summary>PSD のレイヤーの並び（下から）の 1 つ。Pixels が null なら、グループの見出しか区切り</summary>
    sealed record Entry(int Key, string Name, double Opacity, bool Visible, bool Opens, PixelTiles? Pixels, int Source, bool Painted = false);

    /// <summary>画素を持つレイヤー。Key は、順序や名前を変えても同じ。Opacity はグループの不透明度を掛けた物</summary>
    public sealed record Layer(int Key, string Name, double Opacity, bool Visible, PixelTiles Pixels)
    {
        /// <summary>調整レイヤー（名前が「バリエーション=値」。参考用のマップ画像と、# で始まる下書きを除く）</summary>
        public bool Adjusts => Names.Normalize(Name) is var n && n != Names.Normalize(ReferenceLayer) && !n.StartsWith('#') && n.Count(c => c == '=') == 1;
    }

    readonly IReadOnlyList<Entry> entries;
    /// <summary>読んだファイルの中身（新しく作った物なら null）</summary>
    readonly byte[]? source;
    readonly bool edited;

    public int Width { get; }
    public int Height { get; }
    /// <summary>画素を持つレイヤー（下から）</summary>
    public IReadOnlyList<Layer> Layers { get; }

    MaskImage(int width, int height, IReadOnlyList<Entry> entries, byte[]? source, bool edited)
    {
        (Width, Height, this.entries, this.source, this.edited) = (width, height, entries, source, edited);
        var layers = new List<Layer>();
        var groups = new Stack<double>();
        double opacity = 1;
        foreach (var e in entries.Reverse())
        {
            if (e.Pixels != null) layers.Add(new Layer(e.Key, e.Name, opacity * e.Opacity, e.Visible, e.Pixels));
            else if (e.Opens) { groups.Push(opacity); opacity *= e.Opacity; }
            else opacity = groups.Count > 0 ? groups.Pop() : 1;
        }
        layers.Reverse();
        Layers = layers;
    }

    public static bool CanEdit(string path) => path.EndsWith(".psd", StringComparison.OrdinalIgnoreCase);

    /// <summary>PSD を読む（name は、読めないときの文章に出す名前）</summary>
    public static MaskImage Open(byte[] bytes, string name)
    {
        var psd = PsdLayers.Open(bytes, name);
        int w = psd.ColumnCount, h = psd.RowCount;
        var entries = psd.Layers.Select((l, i) =>
        {
            var section = l.AdditionalInfo.OfType<LayerSectionInfo>().FirstOrDefault()?.SectionType;
            bool opens = section is LayerSectionType.OpenFolder or LayerSectionType.ClosedFolder, closes = section == LayerSectionType.SectionDivider;
            return new Entry(i, l.Name, l.Opacity / 255.0, l.Visible, opens, opens || closes ? null : PixelTiles.FromRgba(w, h, PsdLayers.ToFullRgba(l, w, h)), i);
        }).ToList();
        return new MaskImage(w, h, entries, bytes, false);
    }

    /// <summary>参考用のマップ画像だけの、新しいマスク画像（reference は width × height の RGBA。null なら透明）</summary>
    public static MaskImage Create(int width, int height, byte[]? reference) =>
        new(width, height, [new Entry(0, ReferenceLayer, 1, true, false, reference == null ? PixelTiles.Empty(width, height) : PixelTiles.FromRgba(width, height, reference), -1)], null, true);

    public Layer? Find(int key) => Layers.FirstOrDefault(l => l.Key == key);

    MaskImage With(IReadOnlyList<Entry> changed) => new(Width, Height, changed, source, true);
    MaskImage Change(int key, Func<Entry, Entry> change) => With(entries.Select(e => e.Key == key ? change(e) : e).ToList());

    /// <summary>いちばん上に、透明なレイヤーを追加する</summary>
    public MaskImage Add(string name) => With([.. entries, new Entry(entries.Max(e => e.Key) + 1, name, 1, true, false, PixelTiles.Empty(Width, Height), -1)]);
    public MaskImage Remove(int key) => With(entries.Where(e => e.Key != key).ToList());
    public MaskImage Rename(int key, string name) => Change(key, e => e with { Name = name });
    public MaskImage Paint(int key, PixelTiles pixels) => Change(key, e => e with { Pixels = pixels, Painted = true });

    /// <summary>レイヤー key を、レイヤー target のすぐ上（above でなければ、すぐ下）に移す</summary>
    public MaskImage Move(int key, int target, bool above)
    {
        if (key == target) return this;
        var rest = entries.Where(e => e.Key != key).ToList();
        rest.Insert(rest.FindIndex(e => e.Key == target) + (above ? 1 : 0), entries.First(e => e.Key == key));
        return With(rest);
    }

    /// <summary>PSD にする（編集していなければ、読んだ中身のまま）</summary>
    public byte[] ToBytes()
    {
        if (!edited) return source!;
        var psd = source != null ? PsdLayers.Open(source, "") : PsdLayers.Create(Width, Height, []);
        var before = psd.Layers.ToList();
        psd.Layers.Clear();
        foreach (var e in entries)
        {
            var layer = e.Source >= 0 ? before[e.Source] : PsdLayers.NewLayer(psd, e.Name, e.Pixels!.ToRgba(), Width, Height);
            if (e.Source >= 0)
            {
                layer.Name = e.Name;
                if (e.Painted) PsdLayers.SetFullRgba(layer, e.Pixels!.ToRgba(), Width, Height);
            }
            psd.Layers.Add(layer);
        }
        PsdLayers.RebuildComposite(psd);
        return PsdLayers.ToBytes(psd);
    }
}
