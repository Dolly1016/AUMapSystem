# 全体の構成

## ツールの説明の出どころ

使い方は、ツールだけで調べられる。説明の文章は、次の 1 か所ずつに書く。

| 説明 | 出すコマンド | 書く所 |
|---|---|---|
| 手引き | `aumap-cli guide` | `src/AUMapSystem.Cli/Guide/*.md` |
| 操作と引数 | `aumap-cli ops` | `Ui.ja.json` の `op.…` |
| 設定の項目と、使える値 | `aumap-cli ops`・`kinds` | データの型のコメントと、`[Choices]`・`[ColorValue]`（検査にも使う） |
| アセットの項目 | `aumap-cli kinds` | 種類のクラスの `OwnFields` と、`Ui.ja.json` の `assetField.…` |
| スクリプトの命令 | `aumap-render script` | `Script…` のクラスのコメント |

## ツールの分担

```mermaid
flowchart LR
    person(["人"])
    agent(["AI エージェント"])
    editor["AUMapEditor<br/>見る・選ぶ・操作を頼む"]
    cli["aumap-cli<br/>入力を、見る・変える"]
    render["aumap-render<br/>入力から、画像とゲーム用の出力を作る"]
    game["aumap-game<br/>手元の Among Us から、画像と音を抽出する"]
    input[("マップかアセットプロジェクトの入力<br/>.aumap・map/・.auasset・assets/")]
    history[("変更の記録<br/>.aumap-history/")]
    build[("build/")]
    held[("保留した編集<br/>.aumap-held/")]
    amongUs[("Among Us のファイル")]
    draw["aumap-draw<br/>コンソールや小物の画像を描く"]
    picture[("画像（PNG）")]
    local[("アセット置き場と、抽出したゲームのデータ<br/>%LOCALAPPDATA%/AUMapEditor/")]

    person --> editor
    agent --> cli
    agent --> render
    agent --> game
    person --> draw
    agent --> draw
    draw -->|"書く"| picture
    picture -->|"media.import で取り込む"| cli
    editor -->|"apply・revert・export・new"| cli
    editor -->|"image・building・regions・minimap・background・asset"| render
    cli -->|"読む・書く"| input
    cli --> history
    editor -->|"find・import"| game
    game -->|"読む"| amongUs
    game -->|"書く"| local
    cli -->|"読む"| local
    render -->|"読む"| local
    render -->|"読む"| input
    render -->|"書く"| build
    editor -->|"読む・変わったかを見張る"| input
    editor -->|"画像を読む"| build
    editor -->|"書く"| held
    held -->|"パスを渡す"| agent
```

- **入力を変えるのは `aumap-cli` だけ。** エディタでできる変更は、すべて `aumap-cli` の操作なので、AI エージェントにもできる。
- `aumap-cli export` は、アセットパックの zip と、新しいアセットプロジェクトを、指した所に書く。
- `aumap-cli packs --import` は、アセットパックの zip を、このパソコンのアセット置き場に書く。マップには、操作 `pack.add` で追加する。
- **入力から作れる物は `aumap-render` だけが作り、`build/` の中にだけ書く。** 消しても作り直せる。
- **ゲームのファイルを読むのは `aumap-game` だけ。** ゲームは起動しない。抽出したデータは、このパソコンにだけ置き、配布しない。
- **ゲームの画像と音は、書き出したマップにも入れない。** マップには「ゲームのどのデータか」だけを書き、プラグインが、動いているゲームから使う（床と壁のパターンだけは、部屋の画像に焼き込む）。手元に Among Us のデータが無いときは、どの画面でも同じ「表示できない」模様（`Unavailable`）を出す。似せた画像は作らない。
- **エディタが書くのは、自分の設定（最近開いた物・Among Us.exe の場所）と、保留した編集（`.aumap-held/`）だけ。** 保留した編集は記録で、マップの入力ではない。
- 編集を溜めるウィンドウで編集中の物が外部で変更されたら、「保留」「外部の変更を破棄して上書き」「現在の編集を破棄」を聞く（[Flows.md](Flows.md)）。どのウィンドウも `ExternalChange` を使い、同じ聞き方にする。
- ツールの結果は、標準出力の JSON 1 つと終了コード。

| 終了コード | 意味 |
|---|---|
| 0 | できた |
| 1 | できなかった、エラーの診断がある |
| 2 | 使い方の誤り |
| 3 | ほかの変更とぶつかった（`aumap-cli`） |

## プロジェクトの依存

矢印は「使う側 → 使われる側」。

```mermaid
flowchart TD
    Editor["AUMapSystem.Editor<br/>（AUMapEditor.exe）"]
    Cli["AUMapSystem.Cli<br/>（aumap-cli.exe）"]
    Render["AUMapSystem.Render<br/>（aumap-render.exe）"]
    Game["AUMapSystem.Game<br/>（aumap-game.exe）"]
    Draw["AUMapSystem.Draw<br/>（aumap-draw.exe）"]
    Pictures["AUMapSystem.Pictures<br/>（コンソールと小物の画像・3D モデル）"]
    Operations["AUMapSystem.Operations"]
    Drawing["AUMapSystem.Drawing"]
    Imaging["AUMapSystem.Imaging"]
    Geometry["AUMapSystem.Geometry"]
    Audio["AUMapSystem.Audio"]
    Core["AUMapSystem.Core"]
    Psd["third_party/PsdFile"]

    Editor -.->|"別のプロセスとして動かす"| Cli
    Editor -.->|"別のプロセスとして動かす"| Render
    Editor -.->|"別のプロセスとして動かす"| Game
    Editor --> Operations
    Editor --> Geometry
    Editor --> Imaging
    Editor --> Core
    Cli --> Operations
    Cli --> Core
    Render --> Drawing
    Render --> Operations
    Render --> Geometry
    Render --> Imaging
    Render --> Core
    Game --> Drawing
    Game --> Imaging
    Game --> Core
    Draw --> Pictures
    Draw --> Imaging
    Draw --> Core
    Drawing --> Pictures
    Operations --> Pictures
    Pictures --> Imaging
    Operations --> Geometry
    Operations --> Imaging
    Operations --> Core
    Operations --> Audio
    Drawing --> Audio
    Editor --> Audio
    Drawing --> Geometry
    Drawing --> Imaging
    Drawing --> Core
    Imaging --> Core
    Imaging --> Psd
    Geometry --> Core
```

| プロジェクト | 役目 |
|---|---|
| Core | マップのデータ（`Map/`）、読み書き（`Json/`・`Projects/`・`Storage/`）、アセット（`Assets/`）、診断と文章（`Diagnostics/`・`Resources/`）、UID と名前（`Identity/`） |
| Geometry | 曲線、形の計算、見通し、通路の道筋とまとめ方 |
| Imaging | 画像と PSD の読み書き、マスク画像を塗ること、カスタムレイヤーの書き出し |
| Audio | 音のファイル（WAV・Ogg Vorbis・MP3）の読み書きと、波形 |
| Operations | マップへの操作（`aumap-cli` の `ops`）と、まとめて適用する仕組み |
| Drawing | 建物・背景・ミニマップの生成と、ゲーム用の出力 |
| Cli・Render | コマンドの引数と結果の JSON だけ |
| Game | ゲームのアセットバンドルと IL2CPP のメタデータを読み、アセットパック（画像・音）とゲームのデータにする |
| Draw | 部品と記号の指定から画像を描く、補助のツール。マップは扱わない |
| Editor | 画面 |

Operations と Drawing は、互いに知らない。
Editor と Render は、Operations を、書かずに適用した後の姿を作るためだけに使う。
