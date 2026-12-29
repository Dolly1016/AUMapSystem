using AUMapSystem.Drawing;
using AUMapSystem.Core;
using AUMapSystem.Operations;
using AUMapSystem.Render;

const string Usage = """
    aumap-render: マップの入力から、画像とゲーム用の出力を作る（入力は変えない）
      aumap-render build <マップ> [--out <ディレクトリ>] [--no-cache] [--no-image] [--zip] [--zip-out <パス>.zip]
      aumap-render image <マップ> --out <画像>.png [--building <建物> | --rect x0,y0,x1,y1 | --whole] [--ppu <1 単位の画素>] [--max <画素>]
                         [--show colliders,rooms,doors,names,vertices,spawn,grid] [--no-cache]
                         [--only ground,backgrounds,buildings,scenery] [--hide <景色・背景・建物・移動装置>]… [--ops <操作>.json] [--time <秒>]
                         [--camera x,y] [--layers <ディレクトリ>] [--washing]
                         [--eye x,y [--impostor] [--sight <半径>]]
                                                  --whole なら、地面・背景・建物がすべて入る範囲を描く（省略すると、建物とスポーン地点の範囲）。
                                                  --only なら、書いた物だけを描く（ground を書かなければ、何も無い所は透明）。--ops は building と同じ
                                                  --eye なら、そこにいる人から見えない所を暗くする（閉じるドアは閉じている。--impostor はインポスター）
                                                  --washing なら、除染中の姿（除染中だけ表示する物と、煙）を描く
                                                  --time なら、動く画像を、その時刻の姿で描く（省略すると、動かないときの姿。プレイヤーの手前の景色は描かない）
                                                  --camera なら、カメラがその位置にあるときの姿で描く（パララックスのある背景がずれる）
                                                  --layers なら、一緒に動く物ごとに分けた画像も書く
      aumap-render building <マップ> --building <建物> --out <画像>.png [--ops <操作>.json] [--no-artwork] [--no-cache]
                                                  部屋の建物 1 つ（未配置でもよい）。--ops の操作を適用した後の姿を描く（--ops - なら標準入力から読む）。
                                                  --no-artwork ならカスタムレイヤーを重ねない
      aumap-render regions <マップ> [--ops <操作>.json]   部屋を割り当てる領域の形と、割り当てた部屋。--ops は building と同じ
      aumap-render minimap <マップ> --out <画像>.png [--names] [--ops <操作>.json]
                                                  ミニマップの画像と、部屋ごとの部屋名・人数・ドアのボタンの位置（ワールド座標）。
                                                  --names なら、それらを画像に重ねる。--ops は building と同じ
      aumap-render background <マップ> --background <背景> [--ops <操作>.json]
                                                  背景 1 つを、色ごとの面に塗り分けた形（ワールド座標）。--ops は building と同じ
      aumap-render asset <プロジェクト> --asset <アセット> [--out <画像>.png] [--ops <操作>.json]
                                                  ドア・柱なら、それを置いた部屋の画像（--out）と、影の線・ドアの画像の配置。
                                                  散布ブラシ・メッシュスタンプなら、色ごとの面に塗り分けた形。--ops は building と同じ
      aumap-render script                         描くスクリプト（JavaScript）で使える命令の一覧。書き方は aumap-cli guide scripts
    マップの作り方の説明は aumap-cli guide。
    <マップ> は .aumap のファイルか、それを置いたディレクトリ。<プロジェクト> は、アセットプロジェクト（.auasset）でもよい。結果は標準出力の JSON。
    終了コード: 0 できた、1 できなかった・エラーの診断がある、2 使い方の誤り
    """;

return CommandOutput.Run(args, () =>
{
    try { return Run(args); }
    catch (Exception e) when (e is OperationException or ChangeException)
    {
        CommandOutput.Print(CommandOutput.Error("operation", e.Message));
        return ExitCodes.Failed;
    }
}, Usage);

static int Run(string[] args) => args.FirstOrDefault() switch
{
    "build" => BuildCommand.Run(args[1..]),
    "building" => BuildingCommand.Run(args[1..]),
    "regions" => RegionsCommand.Run(args[1..]),
    "minimap" => MinimapCommand.Run(args[1..]),
    "background" => BackgroundCommand.Run(args[1..]),
    "asset" => AssetCommand.Run(args[1..]),
    "image" => ImageCommand.Run(args[1..]),
    "script" => Script(args[1..]),
    var other => throw new UsageException(other == null ? "コマンドを指定してください" : $"知らないコマンドです: {other}"),
};

static int Script(string[] args)
{
    new CommandLine(args, [], []).AtMost(0);
    CommandOutput.Print(ScriptReference.Describe());
    return ExitCodes.Ok;
}
