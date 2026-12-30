using AUMapSystem.Cli;
using AUMapSystem.Core;
using AUMapSystem.Operations;

const string Usage = """
    aumap-cli: マップの入力を、見る・変える
      aumap-cli new <場所> --name <名前> [--id <id>] [--display-name <表示名>]
                                                  新しいマップを作る（<場所>/<名前>/<名前>.aumap）
      aumap-cli new <場所> --kind assets --name <名前> [--id <id>] [--display-name <表示名>] [--author <作者>]
                                                  新しいアセットプロジェクトを作る
      aumap-cli show <マップ> [--building <建物>]
      aumap-cli check <マップ>
      aumap-cli guide [<項目>]                    使い方の説明（Markdown）。初めて使うときは、まずこれを読む
      aumap-cli ops --names                       操作の名前と、1 行の説明の一覧
      aumap-cli ops [<操作かまとまり> …]          操作の引数と、引数の型・使える値・説明（例: ops door building.add）
      aumap-cli names                             ゲームの部屋の種類とタスクの種類の名前
      aumap-cli kinds [<節> …]                    アセットの種類と、定義に書く項目の説明（例: kinds doors）
      aumap-cli apply <マップ> --ops <操作>.json [--dry-run] [--allow-errors] [--author <名前>] [--label <ラベル>]
                                                  --ops - なら標準入力から読む
      aumap-cli history <マップ> [--limit <件数>] [--ops]
      aumap-cli revert <マップ> [<番号>] [--author <名前>]
      aumap-cli assets <マップ> [--section <節>] [--name <名前の一部>]
      aumap-cli models <マップ> [--all]           置いた 3D モデルのうち、まだ仕上げていない物と、aumap-draw model に渡す指定の一覧
                                                  （--all なら、仕上げた物も）
      aumap-cli packs                             手元にあるアセットパックの一覧（操作 pack.add で、マップに追加する）
      aumap-cli packs --import <パス>.zip         アセットパックを取り込む
      aumap-cli translations <マップ>             翻訳のキーごとの訳と、訳の無い言語
      aumap-cli format <マップ>                   入力を正規の書式に書き直す
      aumap-cli export <プロジェクト> --zip <パス>.zip [--ops <操作>.json]
                                                  アセットプロジェクトを、zip のアセットパックに書き出す
      aumap-cli export <マップ> --project <パス>.auasset --id <id> [--name <表示名>] [--author <作者>] [--ops <操作>.json]
                                                  マップのローカルアセットを写して、新しいアセットプロジェクトを作る
                                                  （--ops なら、操作を適用した後の中身を書き出す。入力は変えない）
      aumap-cli codes [--markdown]                診断のコードの一覧
    <マップ> は .aumap のファイルか、それを置いたディレクトリ。check・apply・history・revert・assets・export には、
    アセットプロジェクト（.auasset）も指定できる。結果は標準出力の JSON（guide は Markdown）。
    終了コード: 0 できた、1 できなかった・エラーの診断がある、2 使い方の誤り、3 ほかの変更とぶつかった
    """;

return CommandOutput.Run(args, () =>
{
    var rest = args.Skip(1).ToArray();
    try
    {
        return args.FirstOrDefault() switch
        {
            "new" => ProjectCommands.New(rest),
            "show" => ShowCommand.Run(rest),
            "check" => ProjectCommands.Check(rest),
            "format" => ProjectCommands.Format(rest),
            "guide" => GuideCommand.Run(rest),
            "names" => CatalogCommands.GameNames(rest),
            "kinds" => CatalogCommands.Kinds(rest),
            "ops" => ChangeCommands.Ops(rest),
            "apply" => ChangeCommands.Apply(rest),
            "history" => ChangeCommands.History(rest),
            "revert" => ChangeCommands.Revert(rest),
            "assets" => CatalogCommands.Assets(rest),
            "models" => ModelsCommand.Run(rest),
            "packs" => CatalogCommands.Packs(rest),
            "translations" => TranslationsCommand.Run(rest),
            "export" => ExportCommand.Run(rest),
            "codes" => CatalogCommands.Codes(rest),
            var other => throw new UsageException(other == null ? "コマンドを指定してください" : $"知らないコマンドです: {other}"),
        };
    }
    catch (ConflictException e)
    {
        CommandOutput.Print(CommandOutput.Error("conflict", e.Message));
        return ExitCodes.Conflict;
    }
    catch (ChangeException e)
    {
        var error = CommandOutput.Error(e.Kind, e.Message);
        error["error"]!["index"] = e.Index;
        error["error"]!["op"] = e.Op;
        CommandOutput.Print(error);
        return ExitCodes.Failed;
    }
    catch (OperationException e)
    {
        CommandOutput.Print(CommandOutput.Error(e.Kind, e.Message));
        return ExitCodes.Failed;
    }
}, Usage);
