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

- 小物（家具・機械・道具・植物・像など）は、**3D モデルから描く**。手順は `aumap-draw guide`。
  1. `model.place` で、3D モデルのファイル（glTF・GLB・OBJ）をマップに置き、`model.pose` で向きと大きさを決める。人がエディタで置いて決めてもよい。
  2. `aumap-cli models <マップ>` で、置いた物の一覧と、描くための指定を読む。
  3. `aumap-draw model` で描き、`model.finish` で仕上げる。画像はローカルアセットになる。
- 合うモデルが無ければ、`aumap-draw model` で箱や回転体を組む。岩・雪・布・正面から見た平らな物は `aumap-draw object`。
- 壁のコンソールなどの小さな画像は `aumap-draw console`・`aumap-draw picture`。部品・記号・色は `aumap-draw list`。
- 柵・柱・壁・床・窓などは、スクリプトで描ける。`aumap-cli guide scripts`。
