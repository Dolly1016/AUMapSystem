using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Draw;
using AUMapSystem.Imaging;

const string Usage = """
    aumap-draw: コンソールや小物の画像を、簡単な指定から、Among Us に合わせた線と面で描く
      aumap-draw guide              小物を描く手順（最初に読む。3D モデルから描くのが基本）
      aumap-draw model <指定>.json --out <画像>.png [--turns 4] [--preview <画像>.png]    小物（家具・機械・植物・像など）を、3D モデルのファイル（glTF・GLB・OBJ）や、
                                    組んだ立体（箱・回転体など）から描く（- なら標準入力）。--turns なら、回した向きの画像も並べて描く
      aumap-draw solids [<種類>]    model の指定に書ける物と、その項目の説明（3D モデルは mesh）
      aumap-draw object <指定>.json --out <画像>.png [--preview <画像>.png]     岩・雪・布・正面から見た平らな物を、平らな形の指定から描く（- なら標準入力）
      aumap-draw forms [<種類>]     object の指定に書ける形・模様と、その項目の説明
      aumap-draw console --size <横>x<縦> [--color <色>] [--parts <部品>,…] [--view front|left|right] [--shape box|rounded|oval]
                         [--hand 0〜1] [--slip 0〜1] [--detail 0〜1] [--seed <数>]
                         [--contrast 1.12] [--saturation 1] [--brightness 0.98] [--warmth -1〜1] [--mottle 0〜1] --out <画像>.png [--save <指定>.json] [--preview <画像>.png]
                                    1 行で描く。例: --size 33x23 --color teal --parts screws,bolt
                                    部品: 部品か記号の名前。screen:wifi（画面に記号）、lamps:red+green、keypad:3x4、bolt:orange（記号の色）
                                    --hand は形の揺らぎ、--slip は線 1 本・ボタン 1 個ごとのずれ、--detail は傷や縁の影の量。
                                    --contrast から --mottle は色合い（明暗の差・鮮やかさ・明るさ・暖かさ・色むら）。
                                    --save なら、同じ画像の指定を JSON に書く（細かく直すための始まり）
      aumap-draw picture <指定>.json --out <画像>.png [--preview <画像>.png]    JSON の指定から描く（- なら標準入力）
      aumap-draw list               部品・記号・色の一覧
      aumap-draw samples --out <ディレクトリ>                                   見本の指定と画像を書く
    マップの作り方の説明は aumap-cli guide。
    --preview は、8 倍に拡大して灰色の上に置いた画像（見た目を確かめるため）。画像は 100 画素で 1 単位。結果は標準出力の JSON。
    終了コード: 0 できた、1 できなかった、2 使い方の誤り
    """;

return CommandOutput.Run(args, () =>
{
    try { return Run(args); }
    catch (Exception e) when (e is DrawException or JsonException)
    {
        CommandOutput.Print(CommandOutput.Error("picture", e.Message));
        return ExitCodes.Failed;
    }
}, Usage);

static int Run(string[] args) => args.FirstOrDefault() switch
{
    "console" => Console(args[1..]),
    "picture" => Picture(args[1..]),
    "object" => Object(args[1..]),
    "model" => Model(args[1..]),
    "solids" => Solids(args[1..]),
    "guide" => Guide(args[1..]),
    "forms" => Forms(args[1..]),
    "list" => List(args[1..]),
    "samples" => Samples(args[1..]),
    var other => throw new UsageException(other == null ? "コマンドを指定してください" : $"知らないコマンドです: {other}"),
};

static double Number(string text, string name) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : throw new UsageException($"{name} は数で書いてください: {text}");

static int Console(string[] args)
{
    var line = new CommandLine(args, ["--size", "--color", "--parts", "--view", "--shape", "--hand", "--slip", "--detail", "--contrast", "--saturation", "--brightness", "--warmth", "--mottle", "--seed", "--out", "--save", "--preview"], []);
    line.AtMost(0);
    var size = (line.Value("--size") ?? throw new UsageException("--size を指定してください")).Split('x');
    if (size.Length != 2) throw new UsageException("--size は 33x23 のように書いてください");
    double? Optional(string name) => line.Value(name) is { } v ? Number(v, name) : null;
    var spec = new PictureSpec
    {
        Size = [Number(size[0], "--size"), Number(size[1], "--size")], Color = line.Value("--color"), Shape = line.Value("--shape"), View = line.Value("--view"),
        Hand = Optional("--hand"), Slip = Optional("--slip"), Detail = Optional("--detail"),
        Contrast = Optional("--contrast"), Saturation = Optional("--saturation"), Brightness = Optional("--brightness"), Warmth = Optional("--warmth"), Mottle = Optional("--mottle"), Seed = line.Value("--seed") is { } seed ? (int)Number(seed, "--seed") : 1,
        Parts = line.Value("--parts")?.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(PictureSpec.Short).ToList(),
    };
    var result = Write(Painter.Draw(spec), line);
    if (line.Value("--save") is { } save) { WriteText(save, spec.Write() + "\n"); result["spec"] = Path.GetFullPath(save); }
    CommandOutput.Print(result);
    return ExitCodes.Ok;
}

static int Picture(string[] args)
{
    var line = new CommandLine(args, ["--out", "--preview"], []);
    line.AtMost(1);
    CommandOutput.Print(Write(Painter.Draw(PictureSpec.Read(CommandLine.ReadInput(line.Required(0, "画像の指定（JSON）")))), line));
    return ExitCodes.Ok;
}

static int Object(string[] args)
{
    var line = new CommandLine(args, ["--out", "--preview"], []);
    line.AtMost(1);
    var spec = ObjectSpec.Read(CommandLine.ReadInput(line.Required(0, "小物の指定（JSON）")));
    var image = ObjectPainter.Draw(spec);
    var result = Write(image, line);
    result["notes"] = new JsonArray([.. ObjectReview.Of(spec, image).Select(n => (JsonNode?)n)]);
    CommandOutput.Print(result);
    return ExitCodes.Ok;
}

static int Model(string[] args)
{
    var line = new CommandLine(args, ["--out", "--preview", "--turns"], []);
    line.AtMost(1);
    var input = line.Required(0, "立体の指定（JSON）");
    var spec = ModelSpec.Read(CommandLine.ReadInput(input), input == "-" ? "" : Path.GetDirectoryName(Path.GetFullPath(input))!);
    int turns = line.Value("--turns") is { } text ? (int)Number(text, "--turns") : 1;
    if (turns is < 1 or > 36) throw new UsageException("--turns は 1〜36 です");
    var pictures = Enumerable.Range(0, turns).Select(i => ModelPainter.Draw(spec with { View = spec.View with { Turn = spec.View.Turn + 360.0 * i / turns } })).ToList();
    var result = Write(turns == 1 ? pictures[0].Image : Preview.Row([.. pictures.Select(p => p.Image)]), line);
    // アセットの pivot に、そのまま書ける値
    var (image, origin) = pictures[0];
    if (turns == 1) result["pivot"] = new JsonArray(Math.Round(origin.X / image.Width, 3), Math.Round(1 - origin.Y / image.Height, 3));
    result["notes"] = new JsonArray([.. ObjectReview.Of(image).Select(n => (JsonNode?)n)]);
    CommandOutput.Print(result);
    return ExitCodes.Ok;
}

static int Solids(string[] args)
{
    var line = new CommandLine(args, [], []);
    line.AtMost(1);
    CommandOutput.Print(ObjectReference.DescribeSolids(line.Positional.FirstOrDefault()));
    return ExitCodes.Ok;
}

static int Guide(string[] args)
{
    new CommandLine(args, [], []).AtMost(0);
    using var reader = new StreamReader(typeof(ObjectReference).Assembly.GetManifestResourceStream("Guide")!);
    System.Console.Out.Write(reader.ReadToEnd());
    return ExitCodes.Ok;
}

static int Forms(string[] args)
{
    var line = new CommandLine(args, [], []);
    line.AtMost(1);
    CommandOutput.Print(ObjectReference.Describe(line.Positional.FirstOrDefault()));
    return ExitCodes.Ok;
}

static JsonObject Write(Rgba8Image image, CommandLine line)
{
    var path = Path.GetFullPath(line.Value("--out") ?? throw new UsageException("--out を指定してください"));
    WriteImage(path, image);
    var result = new JsonObject { ["ok"] = true, ["image"] = path, ["size"] = new JsonArray(image.Width, image.Height) };
    if (line.Value("--preview") is { } preview) { WriteImage(preview, Preview.Of(image)); result["preview"] = Path.GetFullPath(preview); }
    return result;
}

static void WriteImage(string path, Rgba8Image image)
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    Png.Save(image, path);
}

static void WriteText(string path, string text)
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    File.WriteAllText(path, text);
}

static int List(string[] args)
{
    new CommandLine(args, [], []).AtMost(0);
    CommandOutput.Print(new JsonObject
    {
        ["ok"] = true,
        ["parts"] = new JsonObject(Parts.All.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value.Description))),
        ["symbols"] = new JsonArray(Symbols.All.Keys.Select(k => (JsonNode?)k).ToArray()),
        ["colors"] = new JsonObject(Palette.Names.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value))),
        ["samples"] = new JsonArray(SampleSet.Pictures.Names.Select(k => (JsonNode?)k).ToArray()),
        ["objects"] = new JsonArray(SampleSet.Objects.Names.Select(k => (JsonNode?)k).ToArray()),
        ["models"] = new JsonArray(SampleSet.Models.Names.Select(k => (JsonNode?)k).ToArray()),
    });
    return ExitCodes.Ok;
}

static int Samples(string[] args)
{
    var line = new CommandLine(args, ["--out"], []);
    line.AtMost(0);
    var dir = Path.GetFullPath(line.Value("--out") ?? throw new UsageException("--out を指定してください"));
    var written = new JsonArray();
    foreach (var set in new[] { SampleSet.Pictures, SampleSet.Objects, SampleSet.Models })
        foreach (var name in set.Names)
        {
            WriteText(Path.Combine(dir, name + ".json"), set.Text(name));
            WriteImage(Path.Combine(dir, name + ".png"), set.Draw(set.Text(name)));
            written.Add((JsonNode?)name);
        }
    CommandOutput.Print(new JsonObject { ["ok"] = true, ["directory"] = dir, ["samples"] = written });
    return ExitCodes.Ok;
}
