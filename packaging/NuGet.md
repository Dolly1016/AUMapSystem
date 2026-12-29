# aumap

An editor and command-line tools for making custom maps for Among Us. Windows (x64) only. Messages and guides are in Japanese.

Among Us の追加マップを作る、エディタとコマンド。Windows（x64）用。.NET 10 SDK が要る。

| パッケージ | 役目 |
|---|---|
| `aumap-editor` | マップを画面で見て編集する。ほかのコマンドを入れなくても動く |
| `aumap-cli` | マップとアセットの入力を、見る・変える |
| `aumap-render` | 入力から、画像とゲーム用の出力を作る |
| `aumap-game` | 手元の Among Us から、画像と音を抽出する |
| `aumap-draw` | コンソールや小物の画像を、簡単な指定から描く（補助のツール） |

エディタ:

```
dotnet tool install -g aumap-editor
aumap-editor
```

コマンド（AI エージェントやスクリプトから使うとき）:

```
dotnet tool install -g aumap-cli
dotnet tool install -g aumap-render
dotnet tool install -g aumap-game
```

コマンドの使い方は、ツールから読める。

```
aumap-cli guide
```

ゲームの画像と音は入っていない。手元の Among Us から抽出して使う。抽出したデータは配布しないこと。

This mod is not affiliated with Among Us or Innersloth LLC, and the content contained therein is not endorsed or otherwise sponsored by Innersloth LLC. Portions of the materials contained herein are property of Innersloth LLC. © Innersloth LLC.
