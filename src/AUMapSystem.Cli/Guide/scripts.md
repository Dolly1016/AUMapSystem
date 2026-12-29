# aumap-cli guide scripts: 描くスクリプトの書き方

パターン・柵・柱・床の縁・窓・通路の枠は、JavaScript で描ける。画像やほかのパターンも組み合わせられる。使える命令の一覧は `aumap-render script`。

## 始め方

1. スクリプトのファイルを作る。`draw(g, input)` を書くと、描く所ごとに呼ばれる。

```js
const properties = {
  color: { label: "色", default: "#5A7A8C" },
};

function draw(g, input) {
  const line = input.path;
  for (const p of line.spots(input.spacing))
    g.draw(g.rect(p.x - 0.04, p.y, 0.08, input.height), input.values.color, input.line.color, input.line.width);
  g.draw(line.path(input.height).stroke(0.08), input.values.color, input.line.color, input.line.width);
}
```

2. 操作 `media.import` で取り込む: `{"op": "media.import", "file": "D:/work/rail.js", "path": "scripts/rail.js"}`。直した後は `media.replace`。
3. `asset.add` の `set` に `{"script": "scripts/rail.js"}` を書く。
4. `aumap-render asset <マップ> --asset <アセット> --out rail.png` で見る。

- 座標の単位はマップと同じで、上が +y。描いた順に重なる。
- 乱数は `g.random(x, y, seed)` を使う。いつも同じ値になる。
- 1 回の `draw` には、時間とメモリの上限がある。

## プロパティの宣言
スクリプトの中に `const properties = { … }` と書く。

```js
const properties = {
  taper: { label: "底のすぼまり", default: 0.075, min: 0, max: 0.4 },
  side:  { label: "側面の色", type: "color" },
  end:   { label: "端", default: "round", options: { round: "丸", flat: "平ら" } },
  lit:   { label: "明かり", default: true },
  photo: { label: "正面の画像", type: "image" },
  skin:  { label: "素材", type: "pattern" },
  tone:  { label: "塗り分けの線", type: "curve" },
  lamps: { label: "明かりの位置", type: "points" },
};
```

| 種類 | `type` | `type` を省けるとき | 使える値 |
|---|---|---|---|
| 数 | `number` | `default` が数 | `min` 以上 `max` 以下（どちらも省ける） |
| 色 | `color` | `default` が文字で、`options` が無い | `#RRGGBB` など |
| 選択肢 | `choice` | `options` がある | `options` のキー |
| オン・オフ | `flag` | `default` が true か false | true・false |
| 画像 | `image` | 省けない | アセットのパックの中のパスか、`パック/パス`（マップに取り込んだ画像は `local/…`） |
| パターン | `pattern` | 省けない | パターンの参照 |
| 線 | `curve` | 省けない | 使う所に描く線（下の「描いた線と点」） |
| 点 | `points` | 省けない | 使う所に打つ点 |

- `label` を省くとキーが名前になる。`default` の無いプロパティは、値を決めるまでスクリプトに渡らない（スクリプトの側で決める）。
- 値は、宣言の `default` → アセットの `values` → 使う所の `values` の順に重なり、`input.values` に入る。
- `edge.set`・`partition.set` の `values` は、書いたキーだけを変える。null で消す。残りが無くなれば `values` も書かない。
- 宣言の無いスクリプトも使える。値は検査せず。

## 描いた線と点

```json
{ "points": [ { "at": [0, 0.2], "curve": { "arc": [0.5, 0.7] } }, { "at": [1, 0.2] } ], "closed": true }
```

- 座標は、描く所の左下を (0, 0)、右上を (1, 1) とする割合。外にはみ出してもよい（−100〜100）。半透明な壁では、同じ見た目で続いた壁の全体が範囲になる。
- `curve` は次の点までの形で、`bezier`（制御点 1 つか 2 つ）か `arc`（通る点）。書かなければまっすぐ。
- `closed` が `true` なら、最後の点から最初の点へもつなぐ。開いた線は 2 点から、閉じた線は 2 点（どちらかが曲線）か 3 点から。
- 点だけの値（`points`）には、`curve` と `closed` を書けない。
- `{ "points": [] }` は、アセットの既定の線を、使う所で無しにする。

| `input.values` の中 | 中身 |
|---|---|
| 線の `path` | 線。`stroke` で太さを付けて塗る |
| 線の `region` | 塗り分ける所。閉じた線では内側、開いた線では進む向きの右側（左から右へ描けば下）。開いた線の両端の先は、まっすぐ延ばす |
| 線の `points`・`closed` | 点（`x`・`y`）の配列と、閉じた線か |
| 点 | `x`・`y` の配列。書いていなければ空 |

- 線が無ければ null。座標は、描く板（`g`）と同じ。
- 建物を反転・回転すると、半透明な壁の線も一緒に向きが変わる。大きさを決めた窓と曲線の天井の線は、左右だけが入れ替わる。

## 輪郭線・画像・素材を使う

どのアセットのスクリプトでも使える。長さの単位はマップと同じ。

| 関数 | 描く物 |
|---|---|
| `g.outline(形, { color, width, hide })` | 輪郭線。書かなければ、壁の輪郭線と同じ色と太さ。線の中心が形の縁を通るので、壁の線とずれずにつながる。`hide` の形の中には引かない |
| `g.texture(画像, 幅, 高さ, x, y)` | 画像を繰り返す塗り。高さを省けば、縦横の比のまま |
| `g.pattern(パターン, 長さ, 高さ, x, y)` | 壁のパターンの塗り。null なら、付いている壁のパターン |
| `g.replace(形, 塗り)` | 形の中を、塗ってある色と置き替える。透き通る色どうしが重ならない |
| `g.panel(線, 下, 上, 塗り)` | 線に沿って立つ板。画像やパターンが、線に沿って曲がる |
| `g.slice(画像, x, y, 幅, 高さ, [左, 下, 右, 上], ppu)` | 縁を伸ばさずに、画像を広げる。縁の幅は画素で書く |
| `g.size(画像)` | 画像の大きさ（画素）。`width`・`height` |
| `g.sketch(形, 指定)` | `aumap-draw`の描き方で、形を塗る。指定は画像の JSON と同じで、`size` は書かない。文字列なら、部品 1 つだけを描く |

- アセットの `lineColor` は、輪郭線の既定の色（`line.color`）を変える。書かなければ、壁の輪郭線の色。

## 柵のスクリプト（`railings`）
柵の続く所 1 本ごとに `draw(g, input)` を 1 回呼ぶ。座標は建物の座標。いつも左から右へ描く。

| `input` | 中身 |
|---|---|
| `path` | 足元の線（`line`。`spots(間隔)` で支柱を立てる所、`path(高さ)` で手すりの線） |
| `height`・`spacing` | 高さと、支柱の間隔 |
| `start`・`end` | 線の端がつながる相手。`open` なら、通行口などで切れている |

支柱どうしや手すりとの前後を自動で決めるときは、`g.stand(…)`・`g.along(…)` の中に描く。

## 壁のスクリプト（`patterns`）
角から角まで続く壁面 1 枚ごとに `draw(g, input)` を 1 回呼ぶ。壁面の左下が (0, 0)。

| `input` | 中身 |
|---|---|
| `length`・`height` | 壁面の長さと高さ |
| `openings` | ドアや通行口の範囲（`from`・`to`） |
| `start`・`end` | 壁面の端がつながる相手 |
| `side` | 内壁か外壁か |

## 床の縁のスクリプト（`floorRims`）
同じ設定の辺が続く所を 1 本として、`draw(g, input)` を 1 回呼ぶ。床と、ほかの縁の上には描かれない。床との境の線は後で引く。

| `input` | 中身 |
|---|---|
| `edge`・`outer` | 床の側の線と、外側の線 |
| `top` | 縁の上の面 |
| `width`・`height`・`color` | 縁の幅、側面の高さ、色 |
| `start`・`end` | 線の端がつながる相手 |
| `body(inset, cut)` | 床と縁を合わせた形。外側を `inset` だけ内側へ寄せ、手前のまっすぐな所を `cut` だけ切り落とす |
| `sweep(at, from, to)` | 側面の形。`at(t)` は、上から `t`（0〜1）の所の断面を `{ inset, cut, down }` で返す |


## 窓のスクリプト（`windows`）
窓 1 つごとに `draw(g, input)` を 1 回呼ぶ。窓の左下が (0, 0)。壁に合わせた傾きと曲がりは、描いた後に付く。

| `input` | 中身 |
|---|---|
| `length`・`height`・`bottom`・`wallHeight` | 窓の幅・高さ・下端の高さと、壁の高さ |
| `side` | `inner`（内壁）・`outer`（外壁）・`top`（半透明な壁の上面。標準の描き方はガラスだけを塗る） |
| `shadow` | 影が残るか |
| `shape` | 窓の形。四角でない窓と、曲線の天井では、この形で切り取られる |
| `top`・`foot` | 曲線の天井に載せる面の、上の線（天井の線）と下の線。ふつうの窓では無い |
| `window` | 標準の描き方。`draw()` で全部を描く。部分ごとなら、`panes(枚数, 枠の太さ, ガラスの間の太さ)` でガラスの形を作り、`glass(形, 色, 不透明度)`・`shine(形, 数, 色)`・`frame(形, 色, 外側の形)`・`lines(形, 色, 太さ, 外側の形)` |

- 半透明な壁（`full`）では、壁面 1 続きごとに `length`・`height` が壁の長さと高さ、`bottom` が 0 で 1 回、上面の分が `side: "top"` で 1 回呼ばれる。
- `window` の引数を省くと、標準の描き方の値になる。スクリプトが同じ名前のプロパティ（`panes`・`frame` など）を宣言すれば、その値になる。

## 通路の枠のスクリプト（`frames`）
枠 1 つごとに `draw(g, input)` を 1 回呼ぶ。座標はマップと同じ。床と奥の壁の壁面だけに描かれる。

| `input` | 中身 |
|---|---|
| `path`・`length` | 道を横切る線（左 → 右か、下 → 上）と、その長さ |
| `height` | 壁の高さ |
| `upright` | 左右へ進む道か（線が縦で、上の端に奥の壁がある） |
| `end` | 部屋の口か |
| `frame` | 標準の描き方。`draw()` で全部を描く。部分ごとなら、`strip(幅, 色, 溝の色)`・`post(太さ, 色, 縁の色)`・`postShape(太さ)`・`braces(長さ, 色)` |

## 床のスクリプト（`patterns`）
床の続く範囲 1 つごとに `draw(g, input)` を 1 回呼ぶ。座標はマップと同じ。

| `input` | 中身 |
|---|---|
| `region` | 床の形 |
| `x`・`y`・`width`・`height` | 床を囲む四角 |
| `columns`・`rows` | 床の角と枠の所で区切った、割り付けの線の x と y |
| `frames` | 床の上の枠（`path`・`upright`・`end`） |
| `edges(幅)`・`sides(幅)` | 壁に沿う帯の形。`sides` は左右の壁だけ |
| `band(幅, 下げる長さ)` | 壁に沿ってつながる帯。`shape`（形）・`sides`（角で分けた、真ん中の線）・`corners`（角の真ん中の `x`・`y`） |

- `band` は、下側の壁には付かない。下側の壁の端から下へ続く壁では、帯の上端が下側の壁の線にそろい、「下げる長さ」だけ下がる（負の値で上がる）。帯の幅より短い所には付かない。
- `sides` の線は、曲がり角の四角の手前で終わる。角には、角の印だけを描ける。
- 値は、部屋・領域・通路の `floor.values` で変えられる。

## 柱のスクリプト（`pillars`）
柱 1 本ごとに `draw(g, input)` を 1 回呼ぶ。描ける範囲は、柱の形から `margin`（既定 0.5）だけ外まで。

| `input` | 中身 |
|---|---|
| `at`・`foot` | 足元の中心と、足元の形。`at.dx`・`at.dy` は壁の向き |
| `top` | 柱の頭の形（足元を `height` だけ上げた所） |
| `width`・`depth`・`height` | 横幅、奥行き、高さ |
| `side`・`outside` | 付いている壁（`north`・`south`・`east`・`west`。独立した柱は null）と、外側か |
| `wall`・`cap` | つながる壁の上面の形（高さが違うか、独立した柱なら null）と、その色 |
| `room` | 柱の近くの、部屋の中に見える範囲 |
| `line` | 縁の線の太さと色 |
| `pillar` | 標準の描き方（下の表） |

`input.pillar` は、スクリプトの無い柱と同じ描き方を、部分ごとに呼べる物。間に、自分の塗りや画像を足せる。

| 関数・値 | 中身 |
|---|---|
| `draw()` | 面・輪郭線・頭をすべて描く |
| `face(塗り, 下, 上)` | 面を塗る。塗りは柱のまわりに巻き付く。省けば、柱の素材 |
| `lines({ color, width, low, high })` | 輪郭線と、面の境目の線 |
| `head(色, 形, 線の色)` | 頭。壁の上面とつながる |
| `slice(下, 上, 太らせる幅)` | その高さの部分の形。台や帯に使う。丸い柱なら、縁も丸い |
| `front`・`sides` | 足元の見えている側の線と、それを角で分けた物 |

`g.join(形, 壁, 色, 線の色, 線の太さ)` は、柱の頭と壁の上面を、境目の線を残さずつなぐ。線の色と太さは省ける。`壁` が null なら、頭だけを描く。

## 警告・エラー
- スクリプトのファイルが無い → AUM1207 AssetImageMissing
- 宣言が正しくない → AUM1221 ScriptPropertyInvalid
- アセットの `values`・`width`・`height`・`color`・`lineColor` が使えない → AUM1217 AssetValueInvalid
- 使う所の `values` が使えない → AUM2220 ScriptValueInvalid
- 実行できない（無い画像、知らない指定も） → AUM3030 ScriptFailed
