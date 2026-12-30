using AUMapSystem.Imaging;

namespace AUMapSystem.Draw;

/// <summary>描いた小物の点検。ゲームの画像と比べて、作り物らしく見える所を文章で返す</summary>
static class ObjectReview
{
    /// <summary>いちばん広い 1 色の面の割合。ゲームの画像の 9 割は Usual 以下で、Plain を超える物は岩などのわずか</summary>
    const double Usual = 0.42, Plain = 0.5;
    /// <summary>左右を裏返して重ねたときに、はみ出す割合。これより小さければ、対称に見える</summary>
    const double Symmetric = 0.02;
    const double Dark = 30;
    /// <summary>同じ色と見なす、となりの画素との差</summary>
    const int Same = 4;

    public static List<string> Of(ObjectSpec spec, Rgba8Image image)
    {
        var notes = Of(image);
        if (spec.Asymmetry == null && spec.Forms.Any(f => SoftBody(spec, f)) && Mismatch(image) < Symmetric)
            notes.Add("軟らかい物か自然の物が、左右対称に見えます。輪郭を片側ずつ違う形にするか、asymmetry を大きくしてください");
        return notes;
    }

    /// <summary>描き方によらない点検</summary>
    public static List<string> Of(Rgba8Image image)
    {
        var notes = new List<string>();
        if (Cut(image) is { Length: > 0 } sides) notes.Add($"{sides}の端で、形が切れています。形をずらすか、size を大きくしてください");
        double plain = LargestPlain(image);
        if (plain > Plain) notes.Add($"何も描かれていない 1 色の面が、全体の {plain:P0} あります（ゲームの画像の 9 割は {Usual:P0} 以下）。部品や線を足すか、形を分けてください");
        return notes;
    }

    /// <summary>画像の半分より広い、軟らかい形か自然の形。崩す量をわざわざ書いた形は、対称にすると決めた物</summary>
    static bool SoftBody(ObjectSpec spec, Form form)
    {
        if (form.Asymmetry != null || form.UsualAsymmetry(ObjectPainter.MaterialOf(form), null) == 0) return false;
        var box = form.Faces(new(spec.Light, 0, new Random(0))).Select(f => f.Shape.TightBounds).Aggregate(SkiaSharp.SKRect.Union);
        return box.Width * box.Height > spec.Size[0] * spec.Size[1] / 2;
    }

    /// <summary>不透明な画素が端に並んでいる辺</summary>
    static string Cut(Rgba8Image image)
    {
        const int Enough = 3;
        int w = image.Width, h = image.Height;
        bool Along(int count, Func<int, (int X, int Y)> at) => Enumerable.Range(0, count).Count(i => image.Data[(at(i).Y * w + at(i).X) * 4 + 3] > 200) >= Enough;
        var sides = new[] { ("上", Along(w, i => (i, 0))), ("下", Along(w, i => (i, h - 1))), ("左", Along(h, i => (0, i))), ("右", Along(h, i => (w - 1, i))) };
        return string.Join("・", sides.Where(s => s.Item2).Select(s => s.Item1));
    }

    static double LargestPlain(Rgba8Image image)
    {
        int w = image.Width, h = image.Height, solid = 0, most = 0;
        var seen = new bool[w * h];
        bool Solid(int i) => image.Data[i * 4 + 3] > 200;
        bool Alike(int i, int j) => Solid(j) && Enumerable.Range(0, 3).All(c => Math.Abs(image.Data[i * 4 + c] - image.Data[j * 4 + c]) <= Same);
        var next = new Stack<int>();
        for (int start = 0; start < w * h; start++)
        {
            if (!Solid(start)) continue;
            solid++;
            if (seen[start]) continue;
            int count = 0;
            // 暗い所は、線か隙間か陰
            bool dark = 0.3 * image.Data[start * 4] + 0.59 * image.Data[start * 4 + 1] + 0.11 * image.Data[start * 4 + 2] < Dark;
            seen[start] = true;
            next.Push(start);
            while (next.TryPop(out int i))
            {
                count++;
                int x = i % w, y = i / w;
                foreach (var (j, inside) in new[] { (i - 1, x > 0), (i + 1, x < w - 1), (i - w, y > 0), (i + w, y < h - 1) })
                    if (inside && !seen[j] && Alike(i, j)) { seen[j] = true; next.Push(j); }
            }
            if (!dark) most = Math.Max(most, count);
        }
        return solid == 0 ? 0 : (double)most / solid;
    }

    /// <summary>左右を裏返し、いちばんよく重なる所での、重ならない割合</summary>
    static double Mismatch(Rgba8Image image)
    {
        int w = image.Width, h = image.Height;
        bool On(int x, int y) => x >= 0 && x < w && image.Data[(y * w + x) * 4 + 3] > 127;
        double best = 1;
        for (int sum = w * 3 / 4; sum <= w * 5 / 4; sum++)
        {
            int both = 0, either = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool a = On(x, y), b = On(sum - x, y);
                    // 裏返した側だけにある画素は、対になる画素の側で数える
                    if (a) { either += b ? 1 : 2; both += b ? 1 : 0; }
                }
            if (either > 0) best = Math.Min(best, 1 - (double)both / either);
        }
        return best;
    }
}
