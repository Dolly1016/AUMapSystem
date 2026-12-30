# aumap-cli guide assets: アセットの作り方

アセットは、床・壁のパターン、ドア、窓、柱、オブジェクト、柵、音など、マップに置く物の定義。

## 使う

- 一覧: `aumap-cli assets <マップ> --section objects`。操作には `ref`（`パックの id/UID`）を書く。
- 手元のアセットパック: `aumap-cli packs`。マップで使うには、操作 `pack.add`。

## 作る

1. `aumap-cli kinds <節>` で、書ける項目と型を見る。
2. 画像や音は `media.import` で取り込む。
3. `asset.add` で定義を足す。`set` に項目を書く。

```json
{"label": "木箱", "ops": [
  {"op": "media.import", "file": "D:/Pictures/crate.png", "path": "images/crate.png"},
  {"op": "asset.add", "as": "$crate", "section": "objects", "name": "木箱",
   "set": {"image": "images/crate.png", "ppu": 100, "pivot": [0.5, 0.1],
           "collider": [[-0.4, -0.1], [0.4, -0.1], [0.4, 0.2], [-0.4, 0.2]]}},
  {"op": "object.add", "building": "食堂", "object": "$crate", "at": [2, 3]}
]}
```

- マップに足したアセットは、そのマップだけで使う（ローカルアセット。パックの id は `local`）。
- ほかのマップでも使うなら、アセットプロジェクトを作る: `aumap-cli new <場所> --kind assets --name Parts`。同じ操作を適用でき、`aumap-cli export` で zip のアセットパックになる。
- 既定の画像の大きさは、100 画素で 1 単位。変えるときは `ppu`。
- 知らない項目を書くと、`aumap-cli check` が警告を出す。
- ドアや柱などの見た目は `aumap-render asset <マップ> --asset <アセット> --out asset.png` で確かめる。

## 画像を描く

- コンソールなどの小さな画像は `aumap-draw console`・`aumap-draw picture` で描ける。部品・記号・色は `aumap-draw list`。
- 小物（岩・箱・家具・機械・植物など）は `aumap-draw model`（立体から）か `aumap-draw object`（平らな形から）で描ける。先に `aumap-draw guide` を読む。形（`box`・`can`・`rock` など）と色と材質（`material`: `wood`・`metal`・`leather`・`cloth`・`leaf`・`rock`・`glass`）を書けば、影・外形線・つや・木目・擦れは Among Us の画像の決まりで付く。描き込みの量は `detail`、筆跡の違いは `seed`。床に落ちる影のように何も描き込まない形は `"material": "plain"`。書ける項目は `aumap-draw forms`、種類ごとの項目は `aumap-draw forms box` など。見本は `aumap-draw samples --out <ディレクトリ>`。

```json
{ "size": [110, 80], "forms": [ { "form": "rock", "color": "#745f7c", "box": [4, 4, 102, 72], "lumps": 2, "snow": 0.4, "seed": 6 } ] }
```

  - `forms` は後ろにある物から順に書く。模様（`marks`）に `on` を書くと、その面の中の割合（0〜1）で置ける。`on` が無ければ、画像の画素で置く。
  - プレイヤーが使う物（コンソール・タスク・装置）は `"use": true`。いちばん外側の線が黒く太くなる。
  - 結果の `notes` に、作り物らしく見える所（広い 1 色の面・対称すぎる輪郭）が出る。
- 柵・柱・壁・床・窓などは、スクリプトで描ける。`aumap-cli guide scripts`。
