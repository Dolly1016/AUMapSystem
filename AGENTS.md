# AI エージェント向け

- **マップを作るとき**: `aumap-cli guide` を読む。手順・座標・操作の書き方は、すべてツールから読める。マップの JSON は直接書き換えず、`aumap-cli apply` を使う。
- **このリポジトリを変えるとき**: 設計は [Structure](Structure/README.md)、言葉は [用語集](Structure/Glossary.md)。
  - ビルドは `dotnet build AUMapSystem.slnx`。警告があると失敗する。
  - コードの名前は英語、コメントは日本語。
  - データの型の `<summary>` は、`aumap-cli ops` がそのまま説明として出す。使う人に向けて、既定値と単位を書く。
  - 使える値が決まっている文字の項目には `[Choices(…)]`、色には `[ColorValue]` を付ける。説明と検査の両方に使われる。
  - アセットの項目を足すときは、種類のクラス（`Core/Assets/Kinds`）の `OwnFields` と、`Ui.ja.json` の `assetField.<節>.<項目>` に書く。
  - 診断を足したら、`Docs/Diagnostics.md` を `aumap-cli codes --markdown` で作り直す。
