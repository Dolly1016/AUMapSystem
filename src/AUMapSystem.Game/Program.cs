using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Game;

const string Usage = """
    aumap-game: 手元の Among Us から、開発用のデータを取り込む（ゲームは起動しない。ゲームのファイルは読むだけ）
      aumap-game find                             Among Us を、Steam、次に Epic Games のライブラリから探す
                                                  （found は見つけた順、path は最初の物）
      aumap-game import [<ゲームのディレクトリ>] [--out <ディレクトリ>] [--if-changed]
                                                  アセットパック amongUs の画像と音を抽出して、手元に置く（--out なら、そこに書く）。
                                                  --if-changed なら、前に抽出したときからゲームが変わっていなければ、何もしない
      aumap-game list [<ゲームのディレクトリ>] --out <pack.json>
                                                  アセットパック amongUs の一覧（ツールに入れる物。画像と音は入らない）を作る
    マップの作り方の説明は aumap-cli guide。
    <ゲームのディレクトリ> は Among Us.exe のあるディレクトリ。書かなければ find と同じように探す。
    結果は標準出力の JSON。経過は標準エラー出力。取り込んだデータは配布しない。
    終了コード: 0 できた、1 できなかった、2 使い方の誤り
    """;

return CommandOutput.Run(args, () =>
{
    var rest = args.Skip(1).ToArray();
    try
    {
        return args.FirstOrDefault() switch
        {
            "find" => Find(rest),
            "import" => Import(rest),
            "list" => List(rest),
            var other => throw new UsageException(other == null ? "コマンドを指定してください" : $"知らないコマンドです: {other}"),
        };
    }
    // ゲームのファイルの中身は、読むライブラリーがいろいろな例外を出す
    catch (Exception e) when (e is not UsageException)
    {
        CommandOutput.Print(CommandOutput.Error("failed", e.Message));
        return ExitCodes.Failed;
    }
}, Usage);

static int Find(string[] args)
{
    new CommandLine(args, [], []).AtMost(0);
    var found = GameLibraries.Find();
    if (found.Count == 0) throw new PackException(UiText.T("gameImport.gameNotFound"));
    CommandOutput.Print(new JsonObject
    {
        ["ok"] = true, ["path"] = found[0].Path,
        ["found"] = new JsonArray([.. found.Select(g => new JsonObject { ["store"] = g.Store, ["path"] = g.Path })]),
    });
    return ExitCodes.Ok;
}

static int Import(string[] args)
{
    var line = new CommandLine(args, ["--out"], ["--if-changed"]);
    line.AtMost(1);
    var files = GameFiles.Find(line.Positional.FirstOrDefault());
    var dir = line.Value("--out") is { } to ? Path.GetFullPath(to) : GameData.Dir;
    bool skip = line.Has("--if-changed") && files.UpToDate(dir);
    if (!skip) GameImporter.Extract(files, dir, Console.Error.WriteLine);
    CommandOutput.Print(new JsonObject { ["ok"] = true, ["game"] = files.Root, ["gameData"] = dir, ["extracted"] = !skip });
    return ExitCodes.Ok;
}

static int List(string[] args)
{
    var line = new CommandLine(args, ["--out"], []);
    line.AtMost(1);
    var to = line.Value("--out") ?? throw new UsageException("--out を指定してください");
    var content = GameImporter.Read(GameFiles.Find(line.Positional.FirstOrDefault()), Console.Error.WriteLine);
    File.WriteAllText(to, content.Manifest.ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\r\n", "\n") + "\n");
    CommandOutput.Print(new JsonObject { ["ok"] = true, ["out"] = Path.GetFullPath(to) });
    return ExitCodes.Ok;
}
