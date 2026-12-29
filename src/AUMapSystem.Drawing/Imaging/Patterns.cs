using System.IO.Compression;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>
/// 差分（バリエーション）を持つパターン。次元と値は名前で呼び、名前は大文字小文字・空白を区別しない。
/// 次元と値・画像の並びは PatternDims。画像は優先順に並び、それぞれ次元ごとの条件（値か Don't Care）を持つ。
/// 引くときは、上から順に見て、条件を満たす最初の画像を使う（満たさなければ下へ。全部 Don't Care のデフォルトは一番下）。
/// ブレンドは次元ごとの重み（値 → 割合）の積で、引いた画像を混ぜる
/// </summary>
public sealed class PatternSet
{
    sealed record Entry(string?[] At, FloatImage Tex, string Src);

    public string Name { get; }
    /// <summary>画像の代わりに描くスクリプト（SurfaceScripts。無ければ null）</summary>
    public DrawingScript? Script { get; private init; }
    public List<string> DimNames { get; } = new();
    public List<string> Dims { get; } = new();
    /// <summary>次元ごとの {そろえた名前: 書いた名前}（定義の順）</summary>
    readonly List<Dictionary<string, string>> values = new();
    /// <summary>画像（優先順）。次元の無いパターンは 1 つ</summary>
    readonly List<Entry> entries = new();
    public List<string> Default { get; private set; } = new();
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>高い壁で引き延ばす範囲（無ければ、全体を拡大する）</summary>
    public PatternStretch? Stretch { get; init; }

    double Usual => Stretch?.Height ?? PatternStretch.UsualHeight(Height);
    /// <summary>高さ height の壁での、横の縮尺（1 単位の画素）</summary>
    public double Across(double height) => Height / (Stretch == null ? height : Math.Min(height, Usual));
    /// <summary>高さ height の壁の、足元から t（0〜1）の所に来る、画像の縦の位置（上からの画素）</summary>
    public double Row(double t, double height) => (1 - (Stretch?.At(t, height, Usual) ?? t)) * Height;

    PatternSet(string name, IEnumerable<PatternDims.Dim> dims)
    {
        Name = name;
        foreach (var d in dims)
        {
            var n = Names.Normalize(d.Name);
            if (n.Length == 0) throw new DiagnosticException(DiagnosticCode.PatternNameEmpty, new { pattern = name });
            if (Dims.Contains(n)) throw new DiagnosticException(DiagnosticCode.PatternDimensionDuplicate, new { pattern = name, dimension = d.Name });
            DimNames.Add(d.Name); Dims.Add(n);
            var vs = new Dictionary<string, string>();
            foreach (var v in d.Values) vs.TryAdd(Names.Normalize(v), v);
            values.Add(vs);
        }
    }

    public static PatternSet Single(FloatImage img, string name = "image", PatternStretch? stretch = null)
    {
        var ps = new PatternSet(name, Array.Empty<PatternDims.Dim>()) { Stretch = stretch };
        ps.entries.Add(new Entry(Array.Empty<string?>(), img, name));
        ps.Width = img.Width; ps.Height = img.Height;
        return ps;
    }

    /// <summary>スクリプトのパターン。画像を使う所（通行口の敷居など）では 1 色になる</summary>
    public static PatternSet Scripted(DrawingScript script)
    {
        var ps = new PatternSet(script.Name, Array.Empty<PatternDims.Dim>()) { Script = script };
        ps.entries.Add(new Entry(Array.Empty<string?>(), new FloatImage(1, 1, [0.5f, 0.5f, 0.5f, 1f]), script.Name));
        ps.Width = ps.Height = 1;
        return ps;
    }

    /// <summary>定義（PatternDims。textures の並びが優先順）、または {"image"} を読む。image は load で画像にする</summary>
    public static PatternSet FromDef(JsonObject d, Func<string, FloatImage> load, string name)
    {
        if (PatternDims.Read(d) is not { } def)
        {
            if (d["image"]?.GetValue<string>() is { } img) return Single(load(img), name, PatternStretch.Of(d));
            throw new DiagnosticException(DiagnosticCode.PatternNoTextures, new { pattern = name });
        }
        var ps = new PatternSet(name, def.Dims) { Stretch = PatternStretch.Of(d) };
        for (int k = 0; k < def.Textures.Count; k++)
        {
            var t = def.Textures[k];
            var image = t.Image ?? throw new DiagnosticException(DiagnosticCode.PatternNoTextures, new { pattern = name });   // 画像を外した状態
            ps.Register(t.At, load(image), UiText.T("Patterns.FromDef.1", new { name = name, k = k, image = image }));
        }
        ps.SetDefault(def.Default ?? ps.values.Select(v => v.Values.FirstOrDefault() ?? "").ToList());
        return ps;
    }

    void Register(List<string?> at, FloatImage img, string src)
    {
        if (at.Count > Dims.Count)
            throw new DiagnosticException(DiagnosticCode.PatternCoordinateTooLong, new { source = src, coordinate = string.Join(", ", at), count = Dims.Count });
        if (Width == 0) { Width = img.Width; Height = img.Height; }
        else if (img.Width != Width || img.Height != Height)
            throw new DiagnosticException(DiagnosticCode.PatternSizeMismatch, new { source = src, size = $"{img.Width}x{img.Height}", expected = $"{Width}x{Height}" });
        var key = at.Select((v, i) => v == null ? null : Value(i, v)).ToArray();
        if (entries.FirstOrDefault(e => e.At.SequenceEqual(key)) is { } same)   // 同じ条件の画像は、下の物が選ばれない
            throw new DiagnosticException(DiagnosticCode.PatternCoordinateDuplicate, new { source = src, coordinate = string.Join(", ", at.Select(a => a ?? "*")), existing = same.Src });
        entries.Add(new Entry(key, img, src));
    }

    void SetDefault(List<string> at)
    {
        if (at.Count != Dims.Count)
            throw new DiagnosticException(DiagnosticCode.PatternDefault, new { pattern = Name, coordinate = string.Join(", ", at), count = Dims.Count });
        Default = at.Select((v, i) => Value(i, v)).ToList();
        Lookup(Default);
    }

    /// <summary>次元の名前 → 番号。無ければ -1</summary>
    public int Dim(string name) => Dims.IndexOf(Names.Normalize(PatternDims.Dimension(name)));   // Light は Shadow と読み替える

    /// <summary>i 次元目の値の名前 → そろえた名前（無い値は DiagnosticException）</summary>
    public string Value(int i, string name)
    {
        var n = Names.Normalize(name);
        if (!values[i].ContainsKey(n) && Dims[i] == Names.Normalize(PatternDims.Shadow)) n = Names.Normalize(PatternDims.Value("Light", name));   // 古い名前（Lit・Shadow）
        if (!values[i].ContainsKey(n))
            throw new DiagnosticException(DiagnosticCode.PatternValueUnknown, new { pattern = Name, dimension = DimNames[i], value = name, values = string.Join(", ", values[i].Values) });
        return n;
    }

    public bool HasValue(int i, string name) => values[i].ContainsKey(Names.Normalize(name))
        || Dims[i] == Names.Normalize(PatternDims.Shadow) && values[i].ContainsKey(Names.Normalize(PatternDims.Value("Light", name)));

    /// <summary>default の座標の一部の次元を {次元: 値} で上書きした座標</summary>
    public List<string> Coord(IReadOnlyDictionary<string, string>? over)
    {
        var c = new List<string>(Default);
        foreach (var (dn, v) in over ?? new Dictionary<string, string>())
        {
            int i = Dim(dn);
            if (i < 0) throw new DiagnosticException(DiagnosticCode.PatternDimensionUnknown, new { pattern = Name, dimension = dn, dimensions = string.Join(", ", DimNames) });
            c[i] = Value(i, v);
        }
        return c;
    }

    /// <summary>状態（次元ごとの値。そろえた名前）の画像: 上から順に見て、条件を満たす最初の物</summary>
    public FloatImage Lookup(IReadOnlyList<string> coord)
    {
        foreach (var e in entries)
        {
            bool ok = true;
            for (int i = 0; i < e.At.Length && ok; i++)
                if (e.At[i] != null && (i >= coord.Count || e.At[i] != coord[i])) ok = false;
            if (ok) return e.Tex;
        }
        throw new DiagnosticException(DiagnosticCode.PatternNoTexture, new { pattern = Name, coordinate = string.Join(", ", coord) });
    }

    public FloatImage Image() => Lookup(Default);

    /// <summary>画素 n 個ぶんの、次元ごとの重み [{値: 割合の配列}]（座標の値が 1）</summary>
    public static List<Dictionary<string, float[]>> Weights(int n, IReadOnlyList<string> coord) =>
        coord.Select(v => new Dictionary<string, float[]> { [v] = Enumerable.Repeat(1f, n).ToArray() }).ToList();

    /// <summary>
    /// 重み W の i 次元目を、画素 m で「座標の値 × (1 − blend) + 値 v × blend」に上書きする。
    /// blend は画素ごと（blendArr）か 1 つの値。alpha があれば、上書きした重みと元の重みを alpha で混ぜる
    /// </summary>
    public static void Apply(List<Dictionary<string, float[]>> W, IReadOnlyList<string> coord, int i, string v, float[]? blendArr, float blend, bool[] m, float[]? alpha)
    {
        if (!m.Any(x => x)) return;
        int n = m.Length;
        foreach (var val in new[] { coord[i], v })
            if (!W[i].ContainsKey(val)) W[i][val] = new float[n];
        foreach (var (key, arr) in W[i])
            for (int p = 0; p < n; p++)
            {
                if (!m[p]) continue;
                float b = blendArr != null ? blendArr[p] : blend;
                float a = alpha != null ? alpha[p] : 1f;
                float target = (key == coord[i] ? 1f - b : 0f) + (key == v ? b : 0f);
                arr[p] = arr[p] * (1 - a) + target * a;
            }
    }

    /// <summary>パターンの座標 (u, v) の画素を、重み W で混ぜた色（out に RGBA を書く）</summary>
    public void Compose(double[] u, double[] v, List<Dictionary<string, float[]>> W, float[] outp)
    {
        int n = u.Length;
        if (Dims.Count == 0) { Sample(entries[0].Tex, u, v, null, outp); return; }
        Array.Clear(outp);
        var perDim = W.Select(Wd => Wd.Where(kv => kv.Value.Any(x => x > 0)).ToList()).ToList();
        foreach (var combo in Product(perDim))
        {
            var w = Enumerable.Repeat(1f, n).ToArray();
            foreach (var (_, wd) in combo)
                for (int p = 0; p < n; p++) w[p] *= wd[p];
            if (!w.Any(x => x > 0)) continue;
            Sample(Lookup(combo.Select(c => c.Key).ToList()), u, v, w, outp);
        }
    }

    static IEnumerable<List<KeyValuePair<string, float[]>>> Product(List<List<KeyValuePair<string, float[]>>> lists)
    {
        IEnumerable<List<KeyValuePair<string, float[]>>> acc = new[] { new List<KeyValuePair<string, float[]>>() };
        foreach (var l in lists) acc = acc.SelectMany(a => l.Select(x => new List<KeyValuePair<string, float[]>>(a) { x })).ToList();
        return acc;
    }

    /// <summary>pattern[floor(v) % 高さ, floor(u) % 幅]。w があれば重みを掛けて足す、無ければ書く</summary>
    static void Sample(FloatImage pat, double[] u, double[] v, float[]? w, float[] outp)
    {
        int pw = pat.Width, ph = pat.Height;
        for (int p = 0; p < u.Length; p++)
        {
            int col = (int)(((long)Math.Floor(u[p]) % pw + pw) % pw), row = (int)(((long)Math.Floor(v[p]) % ph + ph) % ph);
            int s = (row * pw + col) * 4;
            if (w == null) for (int c = 0; c < 4; c++) outp[p * 4 + c] = pat.Data[s + c];
            else for (int c = 0; c < 4; c++) outp[p * 4 + c] += pat.Data[s + c] * w[p];
        }
    }
}

/// <summary>
/// パターン・画像の参照を解く（アセットパックの中の物）。
///   "パック/名前"  パックの patterns の種類
///   "名前"         文脈のパック（ドア・柱の種類を定義したパック）の patterns の種類
///   "images/…"     文脈のパックの中の画像（差分なしの 1 枚）
/// 画像は読んだ物を覚えておく
/// </summary>
public sealed class PatternLibrary(MapProject project)
{
    readonly Dictionary<string, FloatImage> images = new();
    readonly Dictionary<string, PatternSet> sets = new();

    public FloatImage PackImage(AssetPack pack, string inner)
    {
        var key = pack.FileKey(inner);
        if (images.TryGetValue(key, out var im)) return im;
        var bytes = pack.Read(inner) ?? throw new DiagnosticException(DiagnosticCode.AssetImageMissing, new { pack = pack.Id, image = inner });
        return images[key] = FloatImage.FromBytes(Png.Decode(bytes));
    }

    public PatternSet Resolve(string reference, AssetPack? context = null)
    {
        // 非公開の素材は、マップ・建物から（context 無しで）指せない。パックの定義の中（context あり）からは指せる（持ち主かは検査で見る）
        if (context == null && AssetPack.IsPrivate(Names.SplitAssetRef(reference)?.Name ?? reference))
            throw new DiagnosticException(DiagnosticCode.AssetPrivateRef, new { reference });
        // マップ・建物からは「パック/UID」。パックの定義の中（context あり）からは、同じパックの UID・名前・画像のパスでも指せる
        AssetPack? pack = null; string name = reference;
        if (Names.SplitAssetRef(reference) is { } parts && project.Packs.FirstOrDefault(p => Names.Same(p.Id, parts.Pack)) is { } pk)
        {
            pack = pk; name = parts.Name;
        }
        else if (context != null) pack = context;
        if (pack == null) throw new DiagnosticException(DiagnosticCode.PatternRefNoPack, new { reference });
        var key = pack.Key + "|" + Names.Normalize(name);
        if (sets.TryGetValue(key, out var ps)) return ps;
        if ((context != null || Uids.IsUid(name, Uids.Asset)) && pack.Find("patterns", name) is { } item)
            return sets[key] = DrawingScript.Of(pack, item.Def, $"{pack.Id}/{item.Name}") is { } script ? PatternSet.Scripted(script) : PatternSet.FromDef(item.Def, inner => PackImage(pack, inner), $"{pack.Id}/{item.Name}");
        if (context != null && (pack.Images.Contains(name) || pack.PrivateFiles.Contains(name)))
            return sets[key] = PatternSet.Single(PackImage(pack, name), name);
        throw new DiagnosticException(DiagnosticCode.PatternUnknown, new { reference, pack = pack.Id });
    }
}
