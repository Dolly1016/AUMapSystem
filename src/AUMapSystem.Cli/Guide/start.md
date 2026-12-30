# aumap-cli guide: 初めに読む説明

Among Us の追加マップを、コマンドで作る。マップの入力は JSON で、直接書き換えずに「操作」で変える。

## ほかの説明

| 知りたいこと | コマンド |
|---|---|
| 座標・建物・ドア・部屋など、マップの組み立て方 | `aumap-cli guide map` |
| アセット（床・壁・オブジェクトなど）の作り方 | `aumap-cli guide assets` |
| 柱・柵・床などを描くスクリプトの書き方 | `aumap-cli guide scripts` |
| 操作の名前と、1 行の説明 | `aumap-cli ops --names` |
| 操作の引数。型・使える値・説明 | `aumap-cli ops <操作>`、まとめて見るなら `aumap-cli ops door` |
| アセットの種類と、書ける項目 | `aumap-cli kinds <節>` |
| ゲームの部屋・タスクの種類の名前 | `aumap-cli names` |
| 小物の画像を、3D モデルから描く手順 | `aumap-draw guide` |
| スクリプトで使える命令 | `aumap-render script` |
| エラーと警告の意味 | `aumap-cli codes` |
| コマンドの引数 | `aumap-cli --help`・`aumap-render --help`・`aumap-draw --help`・`aumap-game --help` |

`ops` と `kinds` を引数なしで呼ぶと、すべてを出すので長い。要る物だけを指定する。

## 進め方

1. **マップを作る**: `aumap-cli new D:/Maps --name Station`。できた `D:/Maps/Station` を、後のコマンドの <マップ> に書く。
2. **今の中身を見る**: `aumap-cli show <マップ>`。建物 1 つなら `--building 食堂`。
3. **使えるアセットを見る**: `aumap-cli assets <マップ> --section doors`。`ref` の値を操作に書く。
4. **操作を調べる**: `aumap-cli ops <操作>`。
5. **試す**: `aumap-cli apply <マップ> --ops ops.json --dry-run`。書き込まずに、エラーが出ないかだけを確かめる。
6. **適用する**: `--dry-run` を外す。新しいエラーが出る変更は、適用されない。
7. **検査する**: `aumap-cli check <マップ>` はデータの誤り、`aumap-render build <マップ> --no-image` は形を作って初めて分かる誤りを出す。両方を見る。
8. **画像で確かめる**: `aumap-render image <マップ> --out view.png --show rooms,doors,names,grid`。建物 1 つなら `aumap-render building <マップ> --building 食堂 --out room.png`。
9. **ゲーム用に出力する**: `aumap-render build <マップ> --zip`。

戻すときは `aumap-cli revert <マップ>`。変更の記録は `aumap-cli history <マップ>`。

## 操作のファイル

```json
{"label": "食堂と電気室", "ops": [
  {"op": "building.add", "as": "$cafe", "name": "食堂", "size": [9, 6], "position": [-4, -3]},
  {"op": "door.add", "as": "$west", "building": "$cafe", "edge": "west"},
  {"op": "building.add", "as": "$elec", "name": "電気室", "size": [5, 4]},
  {"op": "door.add", "as": "$east", "building": "$elec", "edge": "east"},
  {"op": "building.attach", "building": "$elec", "door": "$east", "to": {"building": "$cafe", "door": "$west"}}
]}
```

- 並べた順に適用し、1 つでも失敗すれば、どれも適用しない。
- `as` は別名。`$` で始め、後の操作で、追加した物を指すのに使う。このファイルの中だけで使える。
- 物は、UID（`b-…`・`d-…` など。ツールが付ける）・表示名・別名で指す。同じ表示名の物があるときは UID で指す。
- `set` には、変える項目だけを書く。`null` を書くと既定に戻る。
- ほかの人の変更を上書きしたくないときは、`show` の `revision` を `"expect"` に書く。変わっていれば適用せず、終了コード 3 になる。

## 結果の読み方

- 結果は標準出力の JSON（この説明だけは Markdown）。`ok` が false なら `error.message` に理由がある。
- 終了コード: 0 できた、1 できなかったかエラーの診断がある、2 使い方の誤り、3 ほかの変更とぶつかった。
- `diagnostics` の `pointer` は、ファイルの中の場所。

## ゲームの画像と音

ドア・ベント・足音などのゲームの素材は、手元の Among Us から `aumap-game import` で抽出する。抽出していないと、表示できないことを示す模様になる。抽出したデータは配布しない。
