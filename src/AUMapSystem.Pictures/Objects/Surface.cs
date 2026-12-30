using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>材質。面を塗った後の描き込み（つや・擦れ・木目・しわ）と、影の境目の形を決める</summary>
abstract class Surface(string name, string description)
{
    /// <summary>描き込みなし</summary>
    public static readonly Surface Plain = new PlainSurface();
    /// <summary>岩に積もった雪。頂の近くに、白い粒が固まる</summary>
    public static readonly Surface Snow = new SnowSurface();
    static readonly Surface[] All = [Plain, new MetalSurface(), new WoodSurface(), new LeatherSurface(), new ClothSurface(), new RockSurface(), new GlassSurface(), Snow];

    public string Name => name;
    public string Description => description;
    public static IEnumerable<Surface> Kinds => All;
    public static Surface Get(string name) => All.FirstOrDefault(m => m.Name == name) ?? throw new DrawException($"material は {string.Join("・", All.Select(m => m.Name))} のどれかです: {name}");

    /// <summary>影の境目の食い込みの深さ（影の深さに対する割合）。0 なら、なめらかな境目</summary>
    public virtual float Ragged => 0;
    /// <summary>影の色</summary>
    public virtual SKColor Shade(SKColor color) => Tones.Shade(color);
    public abstract void Paint(Brush brush, Face face);

    /// <summary>つやの筆跡の太さ。面が大きいほど太いが、大きくなりすぎない</summary>
    protected static float Pen(Face face, float share, float most)
    {
        var box = face.Shape.TightBounds;
        return Math.Clamp(MathF.Sqrt(box.Width * box.Height) * share, 1.4f, most);
    }

    sealed class PlainSurface() : Surface("plain", "描き込みなし（床に落ちる影など）")
    {
        public override void Paint(Brush brush, Face face) { }
    }

    sealed class MetalSurface() : Surface("metal", "金属・樹脂。縁の線、手前の縁の細かい光、擦れ。筒には、明暗の帯と長い光の筋")
    {
        public override void Paint(Brush brush, Face face)
        {
            face.Relief?.Invoke(brush);
            var (gleam, seam) = (Tones.Gleam(face.Color), Tones.Seam(face.Color));
            using var shine = face.Shine(brush, 0.2f);
            if (face.Round) brush.Streak(shine, Pen(face, 0.07f, 5), Tones.Sheen(face.Color));
            else brush.Scribble(shine, Pen(face, 0.075f, 4.5f), gleam);
            if (face.Worn == null) return;
            using var worn = face.On(face.Worn);
            if (brush.Amount > 0) brush.Scuff(worn, 1.1f, seam);
        }
    }

    sealed class WoodSurface() : Surface("wood", "木。板の継ぎ目と、とぎれる木目")
    {
        public override void Paint(Brush brush, Face face)
        {
            int planks = Math.Clamp((int)MathF.Round(face.Tall / 15), 2, 6);
            var (seam, grain) = (Tones.Seam(face.Color), Tones.Turned(face.Color));
            for (int i = 0; i < planks; i++)
            {
                float top = i / (float)planks, tall = 1f / planks;
                // 板ごとに、下の縁が少し暗い
                using (var lower = face.On([[0, top + tall * 0.72], [brush.Any(0.25f, 0.45f), top + tall * brush.Any(0.6f, 0.74f)], [brush.Any(0.6f, 0.8f), top + tall * brush.Any(0.74f, 0.86f)], [1, top + tall * 0.7], [1, top + tall, 0], [0, top + tall, 0]], true)) brush.Fill(lower, grain);
                for (int k = brush.Count(2.5f); k > 0; k--)
                {
                    float x = brush.Any(-0.05f, 0.75f), y = top + tall * brush.Any(0.2f, 0.8f), length = brush.Any(0.12f, 0.45f);
                    using var line = face.On([[x, y], [x + length / 2, y + tall * brush.Any(-0.08f, 0.08f)], [x + length, y]]);
                    brush.Crease(line, brush.Any(1, 1.9f), seam);
                }
                if (i == 0) continue;
                using var joint = face.On([[0, top], [0.33, top + brush.Any(-0.012f, 0.012f)], [0.7, top + brush.Any(-0.012f, 0.012f)], [1, top]]);
                brush.Crease(joint, 2.4f, Tones.Ink(face.Color));
            }
        }
    }

    sealed class LeatherSurface() : Surface("leather", "革・ゴム・つやのある果物など。縁に沿った、太い走り書きの光")
    {
        public override void Paint(Brush brush, Face face)
        {
            using var shine = face.Shine(brush, 0.27f);
            brush.Scribble(shine, Pen(face, 0.13f, 8), Tones.Sheen(face.Color));
        }
    }

    sealed class ClothSurface() : Surface("cloth", "布・袋・葉。しわと、波打つ影の境目")
    {
        public override float Ragged => 0.9f;
        public override void Paint(Brush brush, Face face)
        {
            var seam = Tones.Seam(face.Color);
            int folds = brush.Count(4);
            for (int i = 0; i < folds; i++)
            {
                using var fold = face.Inward(brush, face.Lit((i + brush.Any(0.15f, 0.85f)) / folds, brush.Light), brush.Any(0.2f, 0.5f));
                brush.Crease(fold, brush.Any(1.4f, 2.6f), seam);
            }
            using var shine = face.Shine(brush, 0.2f);
            brush.Scribble(shine, Pen(face, 0.05f, 3), Tones.Sheen(face.Color));
        }
    }

    sealed class RockSurface() : Surface("rock", "岩・土。同じ向きの短い傷と、深く食い込む影の境目")
    {
        public override float Ragged => 1.5f;
        // 岩の影は、ほかの物より明るい
        public override SKColor Shade(SKColor color) => Tones.Turned(color);
        public override void Paint(Brush brush, Face face)
        {
            var box = face.Shape.TightBounds;
            brush.Nicks(box, brush.Count(box.Width * box.Height / 420), 1.3f, Tones.Nick(face.Color));
        }
    }

    sealed class SnowSurface() : Surface("snow", "雪")
    {
        public override void Paint(Brush brush, Face face)
        {
            using var shine = face.Shine(brush, 0.2f);
            if (brush.Amount > 0) brush.Sparkle(shine, Pen(face, 0.05f, 2.2f), SKColors.White);
        }
    }

    sealed class GlassSurface() : Surface("glass", "ガラス・画面。斜めに横切る光の帯")
    {
        public override void Paint(Brush brush, Face face)
        {
            float x = brush.Any(0.15f, 0.35f), w = brush.Any(0.12f, 0.2f), lean = 0.25f;
            foreach (var (from, wide) in new[] { (x, w), (x + w * 1.6f, w * 0.35f) })
            {
                using var band = face.On([[from + lean, -0.02, 0], [from + lean + wide, -0.02, 0], [from + wide, 1.02, 0], [from, 1.02, 0]], true);
                brush.Fill(band, Tones.Sheen(face.Color));
            }
        }
    }
}
