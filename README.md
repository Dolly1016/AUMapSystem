# AUMapSystem

Among Us の追加マップを作るツール。Windows（x64）用。

| ツール | 役目 |
|---|---|
| `AUMapEditor` | マップを見て、手で調整する画面。変更は `aumap-cli`、画像は `aumap-render` を動かす |
| `aumap-cli` | マップとアセットプロジェクトの入力を、見る・変える |
| `aumap-render` | 入力から、画像とゲーム用の出力（`build/`）を作る |
| `aumap-game` | 手元の Among Us から、画像と音を抽出する |
| `aumap-draw` | 小物の画像を 3D モデルから、Among Us に合わせた線と色で描く。コンソールや、平らな形からも描ける |
| `runtime/AUMapRuntime` | 作ったマップ（zip）で遊ぶための BepInEx のプラグイン |

ゲームの画像と音は入っていない。手元の Among Us から抽出して使う。抽出したデータは配布しない。

This mod is not affiliated with Among Us or Innersloth LLC, and the content contained therein is not endorsed or otherwise sponsored by Innersloth LLC. Portions of the materials contained herein are property of Innersloth LLC. © Innersloth LLC.

設計の図と用語集は [Structure](Structure/README.md)、エラーと警告の一覧は [Docs/Diagnostics.md](Docs/Diagnostics.md)。

## ビルド

.NET 10 SDK が要る。

```
dotnet build AUMapSystem.slnx
```

エディタとコマンドは、NuGet の .NET ツールとして配る。手順は [packaging](packaging/README.md)。

プラグインは、BepInEx を入れて 1 度起動した Among Us のディレクトリを指定してビルドする。

```
dotnet build runtime/AUMapRuntime -c Release "-p:AUDir=<Among Us のディレクトリ>"
```

環境変数 `AUMAP_ASSET_STORE` でアセット置き場を、`AUMAP_GAME_DATA` で抽出したデータの置き場を変えられる。

## 使い方

説明はツールに入っていて、このリポジトリが無くても読める。

```
aumap-cli guide              # 進め方。まずこれを読む（ほかに map・assets・scripts）
aumap-cli ops --names        # 操作の一覧。引数は aumap-cli ops door など
aumap-cli kinds doors        # アセットに書ける項目
aumap-cli names              # ゲームの部屋・タスクの種類の名前
aumap-render script          # 描くスクリプトで使える命令
```

例:

```
aumap-game import                                # 初めて使うとき。抽出したデータは配布しない
aumap-cli new D:/Maps --name Station
aumap-cli new D:/Assets --kind assets --name Parts   # アセットプロジェクト
aumap-cli ops building.add door.add              # 引数を調べる
aumap-cli apply D:/Maps/Station --ops ops.json
aumap-render image D:/Maps/Station --out view.png --show rooms,doors,names,grid
aumap-render building D:/Maps/Station --building 食堂 --out cafe.png
aumap-render regions D:/Maps/Station              # 部屋を割り当てる領域
aumap-render minimap D:/Maps/Station --out minimap.png --names   # ミニマップと、部屋名などの位置
aumap-render background D:/Maps/Station --background yard   # 背景を、色ごとの面に塗り分けた形
aumap-render asset D:/Maps/Station --asset 鉄のドア --out door.png   # ドア・柱を置いた部屋
aumap-render build D:/Maps/Station --zip
aumap-draw model chair.json --out chair.png          # 小物を、3D モデル（glTF・GLB・OBJ）や組んだ立体から描く。手順は aumap-draw guide
aumap-cli models Station                             # マップに置いた、仕上げる前の 3D モデルと、描くための指定
aumap-draw console --size 33x23 --color teal --parts screws,bolt --out wiring.png   # コンソールの画像。--hand は形の揺らぎ、--slip は線 1 本ごとのずれ、--detail は傷や影の量。色合いは --contrast など。部品・記号・色は aumap-draw list
aumap-draw picture wiring.json --out wiring.png     # 細かく決めるときは JSON（見本は aumap-draw samples --out <ディレクトリ>）
aumap-draw object rock.json --out rock.png           # 岩・箱・椅子などの小物。書ける形と項目は aumap-draw forms
aumap-cli packs                                  # 手元にあるアセットパック（--import <zip> で取り込む）
aumap-cli translations D:/Maps/Station          # 訳と、訳の無い言語
aumap-cli export D:/Maps/Station --project D:/Assets/Parts.auasset --id parts   # ローカルアセットを、アセットプロジェクトにする
aumap-cli export D:/Assets/Parts.auasset --zip parts.zip
aumap-cli revert D:/Maps/Station
```

`ops.json` の例:

```json
{"label": "食堂と電気室", "ops": [
  {"op": "building.add", "as": "$cafe", "name": "食堂", "size": [9, 6], "position": [-4, -3]},
  {"op": "door.add", "as": "$west", "building": "$cafe", "edge": "west"},
  {"op": "building.add", "as": "$elec", "name": "電気室", "size": [5, 4]},
  {"op": "door.add", "as": "$east", "building": "$elec", "edge": "east"},
  {"op": "building.attach", "building": "$elec", "door": "$east", "to": {"building": "$cafe", "door": "$west"}}
]}
```

## ライセンス

[MIT](LICENSE)。使っているライブラリのライセンスは [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
