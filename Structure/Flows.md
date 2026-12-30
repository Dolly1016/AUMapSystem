# 処理の流れ

## 操作をまとめて適用する（`aumap-cli apply`）

```mermaid
sequenceDiagram
    participant U as 使う側（AI・エディタ）
    participant C as Changes
    participant S as ProjectStore
    participant D as MapDraft
    U->>C: 操作の並び（expect・author・label）
    C->>S: Open（ほかの処理が書けないようにする）
    C->>C: MapProject を読む
    alt expect が今の版と違う
        C-->>U: 終了コード 3
    end
    loop 操作ごと
        C->>D: Operation.Apply
        Note over C,D: 1 つでもできなければ、何も書かずに終わる（終了コード 1）
    end
    C->>C: 変えた後のファイルを、書かずに読み直して検査
    alt 編集を断るエラーが新しく出る（--allow-errors が無い）
        C-->>U: newErrors（終了コード 1。書かない）
    else
        C->>S: Commit（書く前の中身を残し、まとめて書く）
        S-->>C: ChangeRecord
        C-->>U: 追加した物の UID・変えたファイル・新しい版・診断
    end
```

## 書き込みと回復（`ProjectStore.Commit`）

```mermaid
stateDiagram-v2
    [*] --> 残す: 書く前の中身と記録（Done = false）を残す
    残す --> 書く: ファイルを 1 つずつ入れ替える
    書く --> 済み: 記録を Done = true に
    書く --> 戻す: 書けないファイルがあった
    書く --> 止まった: 処理が止まった
    止まった --> 戻す: 次に Open したとき
    戻す --> [*]: どのファイルも書く前のまま・記録は消す
    済み --> [*]
```

元に戻す（`revert`）は、書く前の中身を、新しい変更として書く。その変更の後に同じファイルが変わっていれば、戻さない（終了コード 3）。

## エディタと AI エージェントが同時に作業する

```mermaid
sequenceDiagram
    participant P as 人
    participant E as AUMapEditor
    participant CLI as aumap-cli
    participant R as aumap-render
    participant F as マップの入力
    participant A as AI エージェント
    A->>CLI: apply（操作の並び）
    CLI->>F: 書く
    F-->>E: ファイルが変わった
    E->>F: 読み直す
    E->>R: image --whole（マップの全体）
    R-->>E: 画像と診断
    P->>E: 建物をドラッグ
    E->>CLI: apply（building.move）
    CLI->>F: 書く
    E->>R: image
    R-->>E: 画像と診断
    P->>E: 元に戻す
    E->>CLI: revert（この画面で行った、いちばん新しい変更）
```

- 描くのは、中身が変わったときだけ。ビューを動かす・拡大するだけなら、持っている全体の画像を使う。全体の画像では粗いとき（大きいマップの拡大）と、部屋・ドア・当たり判定を重ねるときは、見えている所を広めに描いて上に重ねる。
- 描いている間に次の変更が来たら、描き終わってから、最後の状態を 1 回だけ描く。
- 元に戻す・やり直すの対象は、その画面で行った変更だけ。AI エージェントの変更は `aumap-cli revert <番号>` で戻す。

## 建物エディタで編集して保存する

```mermaid
sequenceDiagram
    participant P as 人
    participant W as BuildingWindow
    participant B as BuildingEdit
    participant R as aumap-render
    participant CLI as aumap-cli
    P->>W: 頂点をドラッグ
    W->>B: Preview（途中の姿。溜めない）
    P->>W: 放す
    W->>B: Apply（操作を 1 つ溜める）
    W->>R: building --ops -（溜めた操作のすべて）
    R-->>W: 適用した後の画像・形・診断（入力は書かない）
    P->>W: 保存
    W->>CLI: apply（溜めた操作のすべてを、1 つの変更として）
    CLI-->>W: 結果
    W->>B: Reset（溜めた操作を空にする）
```

## 部屋を割り当てる

```mermaid
sequenceDiagram
    participant P as 人
    participant W as RoomAssignWindow
    participant B as RoomsEdit
    participant R as aumap-render
    participant CLI as aumap-cli
    W->>R: regions --ops -（溜めた操作のすべて）
    R-->>W: 領域の形と診断（画像は描かない）
    P->>W: 一覧で部屋を選び、領域を押す
    W->>B: Apply（region.set・region.add。通路は corridor.set）
    B-->>W: 領域の色と部屋名が変わる
    W->>R: regions --ops -
    R-->>W: 診断（領域の無い部屋など）
    P->>W: 保存
    W->>CLI: apply（溜めた操作のすべてを、1 つの変更として）
```

## ミニマップの部屋名を動かす

```mermaid
sequenceDiagram
    participant P as 人
    participant W as MinimapWindow
    participant B as RoomsEdit
    participant R as aumap-render
    participant CLI as aumap-cli
    W->>R: minimap --ops -（溜めた操作のすべて）
    R-->>W: 画像・縮尺・領域の形・ドアのボタンが出る部屋・診断
    P->>W: 部屋名・人数・ドアのボタンをドラッグする
    W->>B: Preview（room.set の minimap）
    B-->>W: ビューと、右の欄の数が変わる
    P->>W: ボタンを離す
    W->>B: Apply（1 回で元に戻せる）
    P->>W: 保存
    W->>CLI: apply（溜めた操作のすべてを、1 つの変更として）
```

## メッシュの輪郭を動かす

```mermaid
sequenceDiagram
    participant P as 人
    participant W as MeshWindow
    participant B as MeshEdit
    participant R as aumap-render
    participant CLI as aumap-cli
    W->>R: image --only ground,backgrounds --hide・image --only buildings --hide
    R-->>W: 後ろの画像と、上に重ねる建物の画像
    P->>W: 頂点・辺の中点・形の中をドラッグする
    W->>B: Preview（background.set の shape）
    P->>W: ボタンを離す
    W->>B: Apply（1 回で元に戻せる）
    B->>R: background --ops -（溜めた操作のすべて）
    R-->>W: 色ごとの面・診断
    P->>W: 保存
    W->>CLI: apply（溜めた操作のすべてを、1 つの変更として）
```

## 調整レイヤーを塗る

```mermaid
sequenceDiagram
    participant P as 人
    participant C as BuildingCanvas
    participant B as BuildingEdit
    participant R as aumap-render
    participant CLI as aumap-cli
    P->>C: 左ドラッグ
    C->>C: MaskStroke で塗り、色を付けて重ねる
    P->>C: 放す
    C->>B: Apply（maskLayer.paint。通った座標とブラシ）
    B->>R: building --ops -
    R-->>C: パターンを切り替えた建物の画像
    P->>B: 保存
    B->>CLI: apply（溜めた操作のすべて）
    CLI->>CLI: 同じ線を引き直して、PSD を書く
```

- 編集できるマスク画像が無ければ、レイヤーを追加するときに作る。範囲と参考用のマップ画像は、`aumap-render building --no-artwork` の画像から。
- カスタムレイヤーの書き出し（`artwork.export`）も、同じ画像を使う。PSD を書くのは保存したとき。
- これらの画像は `build/editor/` に置き、保存するか編集を破棄したら削除する。保留した編集の操作が使う物は残す。

## アセットを編集する

```mermaid
sequenceDiagram
    participant P as 人
    participant W as AssetWindow
    participant B as AssetEdit
    participant R as aumap-render
    participant CLI as aumap-cli
    P->>W: 画像を選ぶ（ディスクから取り込む）
    W->>B: 画像を build/editor/ に写す
    W->>B: Apply（media.import と asset.set。1 回で元に戻せる）
    B-->>W: 検査の結果（木の印とエラー一覧）
    opt ドア・窓・柱・柵・床の縁・スクリプトのあるパターン
        B->>R: asset --ops -（溜めた操作のすべて）
        R-->>W: 部屋の画像と、影の当たり判定
        P->>W: ドアを開け閉めする・光源を動かす（画面だけで描く）
    end
    P->>W: 保存
    W->>CLI: apply --allow-errors（1 つの変更として）
    P->>W: 書き出す
    W->>CLI: export --ops -（保存していない編集も入る）
```

- 作りかけのアセット（まだ画像が無いなど）も保存できるように、検査のエラーがあっても書く。
- アセットの UID はウィンドウが決めて `asset.add` に書く。保存しても選択が変わらない。

## 3D モデルを置いて仕上げる

```mermaid
sequenceDiagram
    actor User as ユーザー
    participant Editor as エディタ
    participant Cli as aumap-cli
    actor Agent as AI エージェント
    participant Draw as aumap-draw
    User->>Editor: 3D モデルを配置
    Editor->>Cli: model.place（ファイルを map/models/ に写す）
    loop 向きと大きさを決める
        User->>Editor: つまみをドラッグ
        Editor->>Cli: model.pose（3D モデルを、その向きでレンダリングする）
    end
    Agent->>Cli: models（仕上げる前の物と、描くための指定）
    Agent->>Draw: model（色や材質を足して描く）
    Agent->>Cli: model.finish（画像を、オブジェクトのアセットにする）
```

- 置くのも、向きと大きさを決めるのも、AI エージェントが操作で行える。
- 仕上げた後に向きや大きさを変えると、仕上げる前に戻る。

## インスペクタの欄を変える

```mermaid
sequenceDiagram
    participant P as 人
    participant I as InspectorPanel
    participant M as MainWindow
    participant S as MapSession
    participant CLI as aumap-cli
    opt 色を選んでいる間
        P->>I: 色を動かす
        I->>S: Try（image --ops で描くだけ。書かない）
    end
    P->>I: Enter か、ほかへ移る
    I->>M: Edited（FieldEdit と、操作の作り方）
    alt 編集を始めたときと、今の値が同じ
        M->>S: ApplyTo
        S->>CLI: apply（expect 付き）
    else 同じ値が外部で変わった
        M->>P: 保留・上書き・破棄を聞く
    end
```

- 前の欄を書き終えてから、次の欄を書く。書けなければ、欄を今の値に戻す。

## 編集中の物が外部で変更された

```mermaid
flowchart TD
    seen["読み直した、または、保存したら版が違った"] --> gone{"編集中の物が<br/>残っているか"}
    gone -->|"無い"| close["ウィンドウを閉じて知らせる"]
    gone -->|"ある"| same{"編集中の物の<br/>中身が変わったか<br/>（塗ったマスク画像を含む）"}
    same -->|"変わっていない"| rebase["溜めた編集を、そのまま続ける"]
    same -->|"変わった"| ask{"あなたの操作を<br/>保留しますか？"}
    ask -->|"保留"| hold[".aumap-held/ に書き出し、パスを出す<br/>外部の変更から始め直す"]
    ask -->|"外部の変更を破棄して上書き"| overwrite["編集を始めたときの中身に戻す操作を先に入れ、<br/>溜めた操作を重ねて apply"]
    ask -->|"現在の編集を破棄"| discard["外部の変更から始め直す"]
```

- 編集中の物と、戻す操作は、ウィンドウごとに決まる。

| ウィンドウ | 編集中の物 | 戻す操作 |
|---|---|---|
| 建物エディタ | その建物と、塗ったマスク画像 | `building.replace`・`mask.import` |
| 部屋割り | 部屋・部屋の種類・建物ごとの部屋の指定のうち、溜めた編集で変えた物 | `rooms.replace`（部屋割りの全体が、編集を始めたときに戻る。建物の形や名前は、外部の変更のまま） |
| ミニマップ | 部屋割りと同じ（部屋名・人数・ドアのボタンの位置は別々） | `rooms.replace` |
| メッシュエディタ | 背景の輪郭・くり抜き・描き込みのうち、溜めた編集で変えた物と、塗った範囲の画像 | `background.set`・`scatter.import` |
| アセット | アセット 1 つずつ・画像のファイル 1 つずつ・アセットパックの情報のうち、溜めた編集で変えた物 | `media.import`・`media.replace`・`asset.add`・`asset.set`・`assetPack.set`（ほかのアセットは、外部の変更のまま） |
| 翻訳 | キー（表示名・部屋の種類・タスクの種類）と言語ごとの訳のうち、溜めた編集で変えた物 | `translation.set`（すべての訳が、編集を始めたときに戻る。種類の追加や削除は、外部の変更のまま） |

- 問い合わせを、選ばずに閉じたら「保留」にする。書き出せないうちは、編集を捨てない。
- マスク画像が外部のソフトで描き換えられても、まだ塗っていなければ、聞かずに読み直して続ける。カスタムレイヤーの PSD は、いつも読み直すだけ。
- 「パスをコピー」でコピーする文章には、変更を取り込んだら、そのファイルを削除してよいことも添える。
- 保存は、編集を始めたときの版を `expect` に付けて `apply` するので、まだ読み直していない外部の変更に、黙って混ざらない。
- 保留した編集の JSON には、人の操作・編集を始めたときの中身・人の編集の後の中身・外部の変更の後の中身・外部の変更の記録がある。AI エージェントに渡すと、両方を合わせた案を考えられる。

## マップの生成（`MapBuilder.Run`）

```mermaid
flowchart LR
    corridors["通路の道を決めて<br/>部屋と同じ形にする"] --> rooms["建物<br/>形 → 画像"] --> doors["接続したドアを<br/>1 つにする"] --> backgrounds["背景"] --> minimap["ミニマップと<br/>ゲームの部屋"] --> manifest["タスク・マップ定義<br/>・目録"] --> result(["MapBuildResult"])
    result -->|"build"| colliders["ColliderBuilder<br/>当たり判定と影の線を<br/>マップ全体でまとめる"] --> files["OutputFiles → build/output<br/>GameZip → zip"]
    result -->|"image"| image["MapImage → PNG 1 枚"]
```
