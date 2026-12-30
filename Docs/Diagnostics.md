| コード | 名前 | 重さ | 見出し | 本文 |
|---|---|---|---|---|
| AUM1001 | `ProjectMultipleAumap` | 警告 | 複数の.aumapファイル | 同じディレクトリに複数の.aumapファイルがあります（{others}）。 |
| AUM1002 | `ProjectOpenFailed` | エラー | プロジェクトを開けない | プロジェクトを開けません: {error} |
| AUM1003 | `FormatOld` | エラー | 古い形式のファイル | {path} は古い形式（{format}）です。今の形式は {expected} です |
| AUM1004 | `UidFormat` | 警告 | UID の形ではない | {what}の id「{id}」は UID の形（{kind}-xxxxxx）ではありません |
| AUM1101 | `BuildingFileMissing` | エラー | 建物データ不足 | 建物データ({path})がありません。 |
| AUM1102 | `BuildingReadFailed` | エラー | 建物データ読み込み失敗 | 建物データを読めません: {error} |
| AUM1103 | `BuildingIdMismatch` | 警告 | 建物idの不整合 | 建物データのid「{fileId}」が配置データのid「{placementId}」と異なります。 |
| AUM1201 | `AssetPackMissing` | エラー | アセットパックが無い | アセットパック {pack} {version} がアセット置き場（{store}）にも同梱の写しにもありません |
| AUM1202 | `AssetPackHashMismatch` | 警告 | アセットパックの中身が違う | アセットパック {pack} {version} の中身が、マップに書いたハッシュと違います（同じバージョンで中身が変わった） |
| AUM1203 | `AssetPackEmbedded` | 情報 | 同梱の写しから読んだ | アセットパック {pack} {version} を同梱の写しから読みました（置き場に取り込めます） |
| AUM1204 | `AssetRefFormat` | エラー | 種類の参照の書き方 | 種類の参照「{reference}」は「アセットパック id/名前」で書いてください |
| AUM1205 | `AssetPackNotListed` | エラー | 使うアセットパックに無い | 種類の参照「{reference}」のアセットパック {pack} を、マップの assets.packs に書いていません |
| AUM1206 | `AssetTypeUnknown` | エラー | アセットパックに無い種類 | 種類の参照「{reference}」がアセットパック {pack} {version} にありません |
| AUM1207 | `AssetImageMissing` | エラー | アセットパックにファイルが無い | アセットパック {pack} にファイル {image} がありません |
| AUM1208 | `PatternUseMismatch` | 警告 | パターンの種類が合わない | パターン「{pattern}」は{use}用ですが、{place}に使っています |
| AUM1209 | `PatternUseUnknown` | 警告 | パターンの種類が読めない | パターン「{pattern}」の種類「{use}」が分かりません（floor / wall / innerWall / outerWall） |
| AUM1210 | `AssetPrivateRef` | エラー | 非公開のメディアを指している | 「{reference}」は、アセットの非公開のメディアです（マップ・建物からは指せません） |
| AUM1211 | `AssetPrivateMissing` | エラー | 非公開のメディアが無い | アセットパック {pack} の {section}/{asset} が指す非公開のメディアがありません（{path}） |
| AUM1212 | `AssetProjectIdInvalid` | エラー | アセットパックの id が使えない | アセットパックの id「{id}」は使えません |
| AUM1213 | `AssetProjectVersionInvalid` | エラー | アセットパックのバージョンの書き方が違う | アセットパックのバージョン「{version}」は「メジャー.マイナー.パッチ」（例 1.0.0）の形ではありません |
| AUM1214 | `AssetProjectOpenFailed` | エラー | アセットプロジェクトを開けない | アセットプロジェクト {path} を開けません: {error} |
| AUM1215 | `AssetRefByName` | エラー | アセットを表示名で指している | アセットを表示名で指しています（{reference}）。UID で指します（{name}） |
| AUM1216 | `AssetValueMissing` | エラー | アセットに要る値が無い | アセット {asset} に {key} がありません |
| AUM1217 | `AssetValueInvalid` | エラー | アセットの値が正しくない | アセット {asset} の {key} の値 {value} が正しくありません |
| AUM1218 | `AssetImageNone` | 警告 | ドアにレールの画像が無い | アセット {asset} に {key}（レールの画像）がありません。ドアのレールを描きません |
| AUM1219 | `AssetProjectIdMissing` | エラー | アセットパックの id が無い | アセットパックの id がありません（書き出すときに要ります） |
| AUM1220 | `AssetProjectNameMissing` | エラー | アセットパックの表示名が無い | アセットパックの表示名がありません（書き出すときに要ります） |
| AUM1221 | `ScriptPropertyInvalid` | エラー | スクリプトのプロパティの宣言が正しくない | アセット {asset} のスクリプト {script} の properties にある {key} の宣言が正しくありません |
| AUM1222 | `AssetSoundMissing` | エラー | 音のアセットが無い | アセット「{asset}」が使う音「{reference}」がありません |
| AUM1223 | `AssetFrameSize` | エラー | コマの大きさがそろっていない | アセット {asset} のコマ {image} の大きさ {size} が、画像 {still} の大きさ {expected} と違います |
| AUM1224 | `GameDataMissing` | エラー | Among Us のデータが無い | Among Us のデータが無いので、床・壁のパターン（{patterns}）を書き出せません |
| AUM1225 | `AssetKeyUnknown` | 警告 | アセットに不明な項目 | アセット {asset} に、不明な項目 {key} があります（{section} の項目: {keys}） |
| AUM2001 | `OutlineTooFewVertices` | エラー | 頂点が少ない | 輪郭の頂点が 3 つより少ないです |
| AUM2002 | `VertexIdMissing` | 警告 | 表示名付きの頂点に UID が無い | 表示名付きの頂点「{name}」に UID（id）がありません |
| AUM2003 | `VertexIdDuplicate` | エラー | 頂点の ID の重なり | 頂点の ID「{id}」が重なっています |
| AUM2004 | `CurveKind` | エラー | 曲線の種類 | 曲線は bezier / arc / circle のどれか 1 つにしてください |
| AUM2005 | `CurveCircleFraction` | エラー | 円の割合の範囲 | 円の割合 fraction は 0 より大きく 1 より小さくしてください（{fraction}） |
| AUM2011 | `RefVertexNoOutline` | エラー | 頂点の無い建物で頂点を参照 | 頂点を指していますが、この建物の輪郭は頂点の輪郭ではありません |
| AUM2012 | `RefVertexUnknown` | エラー | 無い頂点の参照 | 頂点「{id}」が輪郭にありません |
| AUM2013 | `RefRoomUnknown` | エラー | 無い部屋の参照 | 部屋「{room}」が rooms にありません |
| AUM2014 | `RefRegionUnknown` | エラー | 無い領域の参照 | マスクの領域「{region}」が領域にも部屋にもありません |
| AUM2015 | `RefBuildingUnknown` | エラー | 無い建物の参照 | 建物「{building}」がマップにありません |
| AUM2016 | `RefDoorUnknown` | エラー | 無いドアの参照 | 建物「{building}」にドア「{door}」がありません |
| AUM2203 | `WallHeightNoBreakInner` | 警告 | 壁の高さの境目で内壁がつながる | 頂点「{vertex}」で壁の高さが変わりますが、内壁が途切れません（前後の辺がどちらも北を向いています）。高さの違う内壁がつながります |
| AUM2204 | `WallHeightNoBreakExterior` | 警告 | 壁の高さの境目で外壁がつながる | 頂点「{vertex}」で壁の高さが変わりますが、外壁が途切れません（前後の辺がどちらも南を向いています）。高さの違う外壁がつながります |
| AUM2205 | `WallKindUnknown` | エラー | 知らない壁の見た目 | 壁の見た目「{kind}」はありません |
| AUM2206 | `WallOverrideEdge` | エラー | 外壁の上書きの辺 | 外壁設定の辺「{edge}」がありません |
| AUM2207 | `WallOverrideRange` | エラー | 外壁の上書きの範囲 | 外壁設定の範囲 {range} を読めません（0 ≤ 始め < 終わり ≤ 1） |
| AUM2208 | `WallOverrideDoor` | エラー | 外壁の上書きのドア | 外壁設定の範囲 {range} のドアが、辺「{edge}」の上にありません |
| AUM2210 | `WallThicknessRange` | エラー | 壁の厚さが負の数 | 辺の壁の厚さ {value} は使えません（0 以上） |
| AUM2211 | `ShadingBlendRange` | エラー | 壁の影の blend の範囲 | blend は 0〜1 にしてください（{blend}） |
| AUM2212 | `ShadingPointsRange` | エラー | 壁の影の点の範囲 | profile.points は [位置 0〜1, 深さ 0〜1] にしてください |
| AUM2213 | `ShadingNoDimensions` | エラー | バリエーションの無い壁のパターンに壁の影 | 壁のパターン {pattern} にバリエーションがありません（バリエーションのあるパターンにしてください） |
| AUM2214 | `ShadingDimensionUnknown` | エラー | 壁の影のバリエーションが無い | 壁のパターン {pattern} にバリエーション {dimension} がありません（{dimensions}） |
| AUM2215 | `ShadingValueUnknown` | エラー | 壁の影の値が無い | 壁のパターン {pattern} のバリエーション {dimension} に値 {value} がありません |
| AUM2216 | `ShadingSetEmpty` | エラー | 壁の影の set が空 | set（上書きする「バリエーション: 値」）がありません |
| AUM2217 | `ShadingInterpolation` | エラー | 壁の影の補間 | interpolation は linear / smooth です（{interpolation}） |
| AUM2218 | `EdgeNotOpen` | 警告 | 壁のある辺の柵・床の縁 | 辺（頂点「{vertex}」から）には壁があるので、柵と床の縁は使われません |
| AUM2219 | `FloorRimRange` | エラー | 床の縁の大きさが負の数 | 床の縁の幅・側面の高さは 0 以上の数です（幅 {width}、高さ {height}） |
| AUM2220 | `ScriptValueInvalid` | エラー | スクリプトのプロパティの値が正しくない | アセット「{asset}」のプロパティ {key} に、値 {value} は使えません |
| AUM2221 | `WallFaceUnknown` | エラー | 知らない内壁・外壁の設定 | 内壁・外壁の設定「{face}」はありません |
| AUM2301 | `DoorIdDuplicate` | エラー | ドアの ID の重なり | ドアの ID「{id}」が重なっています |
| AUM2302 | `DoorOnCurve` | エラー | 曲線の辺にドア | ドアの辺（頂点「{edge}」から）は曲線です（ドアは直線の辺にだけ置けます） |
| AUM2303 | `DoorEdgeNotAxis` | エラー | 斜めの辺にドア | ドアの辺 {from}→{to} は水平でも垂直でもありません（ドアは水平・垂直な辺にだけ置けます） |
| AUM2304 | `DoorOverflow` | エラー | ドアが辺をはみ出す | 辺の長さ {length:0.00} に対して at={at} width={width} がはみ出します |
| AUM2305 | `DoorRailLength` | 警告 | レールの長さがドアの幅と違う | レール画像の長さ {railLength:0.00} がドアの幅 {width:0.00} と違うので伸縮します |
| AUM2307 | `DoorWallHeight` | エラー | ドアと壁の高さが違う | ドア「{door}」は高さ {need} の壁にだけ置けますが、この壁の高さは {height} です |
| AUM2308 | `DoorKindMismatch` | 警告 | ドアの種類と壁の向きが合わない | ドアの種類 {type} は{kind}のドアですが、{wall}の壁に置いています |
| AUM2309 | `DoorOnOpenEdge` | エラー | 壁なしの辺にドア | ドアの辺（頂点「{edge}」から）には壁がありません |
| AUM2310 | `OpeningWidthRange` | エラー | 通行口の幅が 0 以下 | 通行口の幅は正の数です: {value} |
| AUM2311 | `DoorMechanismUnknown` | エラー | 知らないドアの仕組み | ドアの仕組み {value} は使えません（sensor・maze・mazeExit） |
| AUM2312 | `DoorMechanismPart` | エラー | この仕組みに使えないドア | ドア {door} の種類は、「{mechanism}」に使えません |
| AUM2313 | `DoorDistanceRange` | エラー | 反応する距離が正しくない | 反応する距離 {value} は使えません（0 より大きく {max} まで） |
| AUM2314 | `DoorMechanismConflict` | エラー | 除染室のドアに使えない | ドア {door} は、除染室 {region} のドアに使えません |
| AUM2315 | `MazeDoorSides` | エラー | 迷路のドアの両側が小部屋でない | ドア {door} の両側が、この建物の中の別々の小部屋になっていません |
| AUM2316 | `MazeUnreachable` | エラー | 迷路に行けない小部屋がある | 迷路のドアを全部開けても、行けない小部屋があります |
| AUM2317 | `MazeExitCount` | エラー | 迷路の出口が 1 枚だけ | 迷路の出口が 1 枚しかありません |
| AUM2318 | `MazeDoorLimit` | エラー | 迷路のドアが多すぎる | 迷路のドアと出口は {max} 枚までです（{count} 枚あります） |
| AUM2319 | `DoorSystemLimit` | エラー | 除染室と迷路が多すぎる | 除染室と迷路は、合わせて {max} 個までです（{count} 個あります） |
| AUM2321 | `WindowTypeMissing` | エラー | 窓の種類が無い | 窓の種類（type）を書いてください |
| AUM2322 | `WindowOverflow` | エラー | 窓が辺からはみ出す | 長さ {length:0.00} の辺の {at:0.00} に、幅 {width:0.00} の窓は収まりません |
| AUM2323 | `WindowHeightRange` | エラー | 窓が壁の高さに収まらない | 窓の下端 {bottom:0.00} と高さ {height:0.00} が、壁の高さ {wall:0.00} に収まりません |
| AUM2324 | `WindowOnOpenEdge` | エラー | 壁なしの辺の窓 | 頂点 {edge} からの辺には壁が無いので、窓を付けられません |
| AUM2325 | `WindowOverlap` | 警告 | 窓が重なる | 窓が、同じ壁の{what}と重なっています |
| AUM2326 | `WindowNoEffect` | 警告 | 見えない窓 | この辺の壁は正面が見えないので、窓を描きません |
| AUM2327 | `WindowRowRange` | エラー | 窓の並べ方が正しくない | 窓を並べるときは、数を 1 以上、間隔を 0 より大きくしてください |
| AUM2328 | `WindowOnNoWall` | エラー | 壁の無い境界の窓 | この領域の境界には壁が無いので、窓を付けられません |
| AUM2329 | `WindowFloorRange` | エラー | 窓の後ろの床の長さが正しくない | 半透明な壁の後ろに続く床の長さは、0 以上にしてください |
| AUM2331 | `CeilingRange` | エラー | 曲線の天井の範囲が正しくない | 曲線の天井の範囲（along）は、左右に離れた 2 つの頂点の間にしてください |
| AUM2332 | `CeilingLineBack` | エラー | 天井の線が左へ戻る | 天井の線は、左から右へ続くように、2 つ以上の点で書いてください |
| AUM2333 | `CeilingBelowWall` | エラー | 天井の線が低すぎる | 天井の線が、左端から {at:0.00} の所で、壁の下の端より {gap:0.00} 低くなっています |
| AUM2334 | `CeilingOnOpenEdge` | エラー | 壁なしの辺の、曲線の天井 | 頂点 {edge} からの辺には壁が無いので、曲線の天井を付けられません |
| AUM2335 | `CeilingDoor` | エラー | 曲線の天井の下のドア | ドア {door} のある辺には、曲線の天井を付けられません |
| AUM2336 | `CeilingOverlap` | エラー | 曲線の天井が重なる | ほかの曲線の天井と、同じ辺が範囲に入っています |
| AUM2337 | `CeilingNoEffect` | 警告 | 見えない壁の、曲線の天井 | この範囲の壁は、部屋の中から正面が見えないので、曲線の天井を描きません |
| AUM2338 | `CeilingOverRoom` | 警告 | 曲線の天井がほかの建物に重なる | 曲線の天井が、{building} の部屋に重なっています |
| AUM2401 | `PartitionPassageNotStraight` | エラー | 通行口が真っすぐでない | 通行口は水平・垂直な 1 本の区間にだけ置けます |
| AUM2402 | `PartitionPassageOverflow` | エラー | 通行口が壁をはみ出す | 壁の長さ {length:0.00} に対して at={at} width={width} がはみ出します（垂直な通行口は、足元をさらに H だけ抜く分も壁の中に収まる必要があります） |
| AUM2403 | `PartitionDoorNotThick` | エラー | ドアを置ける壁でない | ドアは厚い壁にだけ置けます |
| AUM2404 | `PartitionDoorNotAxis` | エラー | ドアが真っすぐな区間にない | ドアは水平・垂直な 1 本の区間にだけ置けます |
| AUM2405 | `PartitionDoorOverflow` | エラー | ドアが壁をはみ出す | 壁の長さ {length:0.00} に対して at={at} width={width} のドアがはみ出します |
| AUM2411 | `RegionIdDuplicate` | エラー | 領域の ID の重なり | 領域の ID「{id}」が重なっています |
| AUM2412 | `RegionSeedOutside` | エラー | 領域の点がどこにも入らない | 領域「{id}」の seed {seed} を含む領域がありません（境界で閉じた領域になっているか確認） |
| AUM2413 | `RegionDuplicate` | 警告 | 同じ領域を 2 回指定 | 領域「{id}」は領域「{other}」と同じ領域です（後のものを使います） |
| AUM2414 | `FloorDepthRange` | エラー | 床の低さ・側面の高さが負の数 | 床の低さと側面の高さは 0 以上の数です: {value} |
| AUM2415 | `DecontaminationSeconds` | エラー | 除染室の秒数が正しくない | 除染室の秒数 {value} は使えません（0 より大きく {max} まで） |
| AUM2416 | `DecontaminationDoors` | エラー | 除染室のドアの数が正しくない | 除染室 {region} のドアは {min}〜{max} 枚にします（{count} 枚あります） |
| AUM2417 | `DecontaminationOpen` | エラー | 除染室がドアのほかでつながっている | 除染室 {region} は、ドアを通らずに出入りできます |
| AUM2418 | `RegionViewRange` | エラー | 見える範囲の倍率が正しくない | 見える範囲の倍率 {value} は使えません（0 より大きく {max} まで） |
| AUM2419 | `PartitionSightFrom` | エラー | 見通しの向きが正しくない | 見通しの向き {value} は使えません（使えるのは {values}） |
| AUM2421 | `RoomIdDuplicate` | エラー | 部屋の ID の重なり | 部屋の ID「{id}」が重なっています |
| AUM2422 | `RoomNoRegions` | 警告 | 領域の無い部屋 | 部屋「{id}」に、割り当てた領域がありません |
| AUM2431 | `PillarTypeOrShape` | エラー | 柱の書き方（type / shape） | 柱は type か shape のどちらか一方を書いてください |
| AUM2432 | `PillarPlacement` | エラー | 柱の置き方（at / along / edge） | 種類の柱は、at（独立）、along（壁沿いに自動で並べる）、edge と positions（壁沿いの決めた位置）のどれか 1 つを書いてください |
| AUM2433 | `PillarOutsideFloor` | 警告 | 柱が床の外 | 柱が床の外にあります |
| AUM2434 | `PillarOverDoor` | 警告 | 柱がドアに掛かる | ({x:0.00}, {y:0.00}) の柱がドア・通行口に掛かっています |
| AUM2435 | `PillarOutsideEdge` | 警告 | 柱の位置が辺の外 | 頂点 {edge} からの辺で柱を置けるのは {min}〜{max} なので、{at} の柱を作れません |
| AUM2436 | `PillarSideUnknown` | エラー | 柱を立てる側が正しくない | side「{side}」は使えません（inside / outside） |
| AUM2512 | `CorridorTooFewEnds` | エラー | 通路のつなぐ建物が足りない | 通路のつなぐ建物が {count} つしかありません |
| AUM2513 | `CorridorEndNotRoom` | エラー | 通路の端が部屋の建物ではない | 通路の端の建物「{building}」は、部屋の建物ではありません |
| AUM2514 | `CorridorNoRoute` | エラー | 通路を通せない | 通路「{corridor}」を通せる道が見つかりません |
| AUM2515 | `CorridorOverlap` | エラー | 通路どうしが重なっている | 通路「{corridor}」と「{other}」が重なっています。1 つにまとめてください |
| AUM2516 | `CorridorValueRange` | エラー | 通路の値が範囲の外 | 通路の {key} は 0 より大きい数にしてください: {value} |
| AUM2517 | `CorridorFrameTypeMissing` | エラー | 通路の枠の種類が無い | 通路の枠の種類（frames.type）を書いてください |
| AUM2518 | `CorridorEndValueUnused` | 警告 | ドアにつなぐ端の幅 | ドアにつなぐ端では、{key} は使われません |
| AUM2601 | `ObjectIdDuplicate` | エラー | オブジェクトの ID の重なり | オブジェクトの ID「{id}」が重なっています |
| AUM2602 | `ConsoleTaskTypeUnknown` | エラー | コンソールのタスクの種類が無い | タスクの種類 {taskType} は、ゲームにもマップデータにもありません |
| AUM2603 | `ConsoleNoTasks` | 警告 | タスクを受け付けないコンソール | コンソール「{id}」は、どのタスクも受け付けません（taskTypes も validTasks もありません） |
| AUM2604 | `ConsoleRoomUnknown` | エラー | コンソールの部屋が無い | コンソールの部屋「{room}」が、建物の rooms にありません |
| AUM2605 | `ConsoleNoRoom` | 警告 | コンソールの部屋が決まらない | コンソール「{id}」の部屋が決まりません（部屋の種類 Hallway にします） |
| AUM2606 | `ObjectImageInvalid` | エラー | オブジェクトの画像を使えない | オブジェクト {asset} の画像 {image} を使えません: {error} |
| AUM2607 | `ObjectLayerUnknown` | エラー | 知らない描く位置 | 描く位置 {value} は使えません（back・just・front・under） |
| AUM2608 | `ObjectLayerUnderInBuilding` | エラー | 建物の中のオブジェクトが、背景の後ろ | 背景の後ろ（under）に描けるのは、屋外のオブジェクトだけです |
| AUM2609 | `ObjectShapeInvalid` | エラー | オブジェクトの形を使えない | オブジェクト {asset} の{what}の形を使えません |
| AUM2610 | `ObjectShapeUseUnknown` | エラー | 知らない形の決め方 | 当たり判定・影の決め方 {value} は使えません（asset・custom・none） |
| AUM2611 | `ObjectShapeSelfIntersecting` | 警告 | 自分と交わるオブジェクトの形 | オブジェクト {id} の{what}の形が自分と交わっています |
| AUM2612 | `DeviceUnknown` | エラー | 知らない装置 | 装置 {value} は使えません（vent・emergencyButton・adminMap・monitor・camera・vitals） |
| AUM2613 | `DeviceWithConsole` | エラー | 装置とコンソールの両方になっている | {device}「{id}」は、コンソールにもなっています |
| AUM2614 | `DeviceSettingInvalid` | エラー | 装置の設定が正しくない | {device}「{id}」の {key} に {value} は使えません |
| AUM2615 | `FrontMaskUseUnknown` | エラー | 知らない前面マスクの決め方 | 前面マスクの決め方 {value} は使えません（asset・custom・none） |
| AUM2616 | `FrontMaskImageInvalid` | エラー | 前面マスクの画像が使えない | 前面マスクの画像 {image} が使えません: {error} |
| AUM2617 | `FrontMaskDepthInvalid` | エラー | 前面マスクの位置が正しくない | 前面マスクの位置 {value} は使えません（front・just・y を書いた at） |
| AUM2618 | `ObjectAnimationInvalid` | エラー | 動きの値が正しくない | オブジェクトの動きの {key} の値 {value} は使えません |
| AUM2619 | `DecontaminatingObjectUsed` | エラー | 除染中だけ表示する物は使えない | オブジェクト {name} は、コンソールか装置なので、除染中だけ表示することはできません |
| AUM2620 | `DecontaminatingObjectAlone` | エラー | 除染中だけ表示する物の除染室が無い | オブジェクト {name} を置いた所に、使える除染室がありません |
| AUM2621 | `EmergencyButtonMissing` | 情報 | 緊急ボタンがない | 緊急ボタンが置かれていません。ゲームでは、マップの原点（0, 0）に置きます |
| AUM2622 | `EmergencyButtonDuplicate` | エラー | 緊急ボタンの重複 | 緊急ボタン「{id}」は 2 つ目です |
| AUM2623 | `MonitorNoCamera` | エラー | 写すカメラがない | モニター「{id}」に写すカメラがありません |
| AUM2624 | `MonitorTooManyCameras` | エラー | 4 画面のモニターに写せるカメラの数を超えている | 4 画面のモニター「{id}」に写せるカメラは {max} つまでです（{n}） |
| AUM2625 | `CameraNoMonitor` | 警告 | カメラを見るモニターがない | カメラ「{id}」を見るモニターがありません |
| AUM2626 | `ObjectModelMissing` | 警告 | 3D モデルのファイルが無い | オブジェクト「{name}」の 3D モデル {file} がありません |
| AUM2627 | `ObjectModelUnfinished` | 情報 | 仕上げていない 3D モデル | 3D モデル「{name}」は、まだ仕上げていません |
| AUM2628 | `ConsoleTaskUnused` | 警告 | マップのタスクに無いコンソール | コンソール「{name}」が受け付けるタスク（{tasks}）が、マップのタスクにありません |
| AUM2701 | `VentStyleUnknown` | エラー | 知らないベントのタイプ | ベントのタイプ {value} は使えません（skeld か polus） |
| AUM2702 | `VentLinkMissing` | エラー | つながる先のベントが無い | 「{building}」に、ベント {vent} がありません |
| AUM2703 | `VentLinkDuplicate` | エラー | ベントのつながりの重複 | ベント「{from}」と「{to}」は、もうつながっているか、同じベントです |
| AUM2704 | `VentTooManyLinks` | エラー | ベントのつながりが多すぎる | ベント「{vent}」のつながりは {max} つまでです |
| AUM2705 | `VentOutsideFloor` | 警告 | ベントが床の外にある | ベント「{vent}」が床の外にあります |
| AUM2706 | `OutdoorVentUnreachable` | 警告 | 屋外のベントに近づけない | ベント「{vent}」は、屋外の歩ける所にありません |
| AUM2801 | `SabotageKindUnknown` | エラー | 知らないサボタージュ | サボタージュの種類 {value} は使えません（{kinds}） |
| AUM2802 | `SabotageKindDuplicate` | エラー | サボタージュの重複 | サボタージュ「{sabotage}」が 2 つ以上あります |
| AUM2803 | `SabotageSecondsInvalid` | エラー | サボタージュの制限時間が正しくない | サボタージュ「{sabotage}」の制限時間 {value} は使えません |
| AUM2804 | `SabotageFixUnknown` | エラー | 知らない復旧方法 | サボタージュ「{sabotage}」の復旧方法 {value} は使えません（{fixes}） |
| AUM2805 | `SabotageConsoleCount` | エラー | 復旧するコンソールの数が合わない | 「{sabotage}」を復旧するコンソールは {need} 必要です（今は {have}） |
| AUM2806 | `SabotageConsoleUnused` | 警告 | サボタージュの無い復旧コンソール | コンソール {id} は「{sabotage}」の復旧にしか使えませんが、マップにそのサボタージュがありません |
| AUM2807 | `SabotageConsoleNumber` | エラー | 復旧するコンソールの番号が正しくない | 「{sabotage}」を復旧するコンソールの番号が 0 からの連番になっていません（{numbers}） |
| AUM2811 | `MinigameInvalid` | エラー | ミニゲームの定義が正しくない | ミニゲーム「{minigame}」のもとになるミニゲームが見つかりません |
| AUM2812 | `MinigameMismatch` | エラー | タスクに合わないミニゲーム | ミニゲーム「{minigame}」は、このタスクには使えません |
| AUM2813 | `TaskTypeFixed` | エラー | 種類を変えられないタスク | タスク {task} は、種類を {taskType} に変えられません |
| AUM2901 | `TransportIdDuplicate` | エラー | 移動装置の UID の重複 | 移動装置の id「{id}」が重複しています |
| AUM2902 | `TransportKindUnknown` | エラー | 知らない移動装置 | 移動装置の種類 {value} は使えません（{kinds}） |
| AUM2903 | `TransportStyleUnknown` | エラー | 知らない移動装置のタイプ | 「{name}」のタイプ {value} は使えません（{styles}） |
| AUM2904 | `TransportSettingInvalid` | エラー | 移動装置の設定が正しくない | 「{name}」の {key} に {value} は使えません |
| AUM2905 | `TransportBuildingUnknown` | エラー | 移動装置の端の建物が無い | 「{name}」の端の建物 {building} がありません |
| AUM2906 | `TransportBuildingUnplaced` | 警告 | 移動装置の端の建物が未配置 | 「{name}」の端の建物「{building}」が未配置です |
| AUM2907 | `LadderNotVertical` | エラー | はしごがまっすぐでない | はしご「{name}」の上の端と下の端の x が違います |
| AUM2908 | `TransportTooShort` | エラー | 移動装置が短すぎる | 「{name}」の{what}は {min} 以上必要です（{value}） |
| AUM2909 | `LadderTooMany` | エラー | はしごが多すぎる | はしごは {max} 個までです |
| AUM2910 | `TransportEndOutsideFloor` | 警告 | 移動装置の端が床の外にある | 「{name}」の{end}が、歩ける床の上にありません |
| AUM3001 | `PatternWallMissing` | エラー | 壁のパターンが無い | 壁のパターンがありません（建物の walls.pattern かスタイルの patterns.wall） |
| AUM3002 | `PatternFloorMissing` | エラー | 床のパターンが無い | 床のパターンがありません（regions.default.floor.pattern かスタイルの patterns.floor） |
| AUM3003 | `PatternUnknown` | エラー | パターンがアセットパックに無い | パターン {reference} がアセットパック {pack} にありません |
| AUM3004 | `PatternRefNoPack` | エラー | パターンのアセットパックが分からない | パターン {reference} がありません（アセットパック/名前 で書いてください） |
| AUM3005 | `PatternValueUnknown` | エラー | バリエーションの値が無い | パターン {pattern} のバリエーション {dimension} に値 {value} がありません（{values}） |
| AUM3006 | `PatternDimensionUnknown` | エラー | バリエーションが無い | パターン {pattern} にバリエーション {dimension} がありません（{dimensions}） |
| AUM3007 | `PatternNameEmpty` | エラー | バリエーションの名前が空 | パターン {pattern} のバリエーションの名前が空です |
| AUM3008 | `PatternDimensionDuplicate` | エラー | バリエーションの名前の重なり | パターン {pattern} のバリエーションの名前「{dimension}」が重なっています |
| AUM3009 | `PatternNoTextures` | エラー | パターンに画像が無い | パターン {pattern} に textures も image もありません |
| AUM3010 | `PatternCoordinateTooLong` | エラー | パターンの座標が長い | {source}: 座標 [{coordinate}] がバリエーションの数 {count} より長いです |
| AUM3011 | `PatternSizeMismatch` | エラー | パターンの大きさが違う | {source}: 大きさ {size} が、ほかのパターン {expected} と違います |
| AUM3012 | `PatternCoordinateDuplicate` | エラー | パターンの座標の重なり | {source}: 座標 [{coordinate}] には {existing} が登録済みです |
| AUM3013 | `PatternDefault` | エラー | パターンの default の長さ | パターン {pattern} の default [{coordinate}] はバリエーションの数 {count} の値の列にしてください |
| AUM3014 | `PatternNoTexture` | エラー | 当てはまる画像が無い | パターン {pattern} の状態 [{coordinate}] に当てはまる画像がありません |
| AUM3030 | `ScriptFailed` | エラー | スクリプトを実行できない | アセット「{asset}」のスクリプト {script}: {error} |
| AUM3101 | `MaskImageMissing` | エラー | マスク画像が無い | マスク画像 {image} がありません |
| AUM3102 | `MaskReadFailed` | エラー | マスク画像を読めない | マスク画像 {image} を読めません: {error} |
| AUM3103 | `MaskTargetUnknown` | エラー | マスクの適用先が無い | targets の {target} はありません（{targets}） |
| AUM3104 | `MaskRegionUnknown` | エラー | マスクの領域が無い | regions の「{region}」という領域も部屋もありません |
| AUM3105 | `MaskLayerConfig` | エラー | マスクの layers の書き方 | layers の「{layer}」の {key} は書けません（targets / regions） |
| AUM3106 | `MaskLayerNotFound` | エラー | マスクにレイヤーが無い | layers の「{layer}」というレイヤーが {image} にありません |
| AUM3107 | `MaskLayerName` | エラー | マスクのレイヤーの名前 | マスク「{mask}」のレイヤー「{layer}」の名前は「バリエーション=値」にしてください（使わないレイヤーは MapImage か、# で始まる名前に） |
| AUM3108 | `MaskLayerMissing` | エラー | .png のマスクに layer が無い | .png のマスクには layer（"バリエーション=値"）を書いてください |
| AUM3109 | `MaskValueUnknown` | エラー | マスクの値がパターンに無い | マスク「{mask}」のレイヤー「{layer}」: パターン {pattern} のバリエーション {dimension} に値 {value} がありません |
| AUM3110 | `MaskLayerUnused` | エラー | マスクのレイヤーの適用先が無い | マスク「{mask}」のレイヤー「{layer}」のバリエーション {dimension} を持つパターンが、対象の面（targets）・領域（regions）にありません（layers でレイヤーごとに targets / regions を変えられます） |
| AUM3201 | `ArtworkImageMissing` | エラー | カスタムレイヤーの画像が無い | カスタムレイヤーの画像 {image} がありません |
| AUM3202 | `ArtworkReadFailed` | エラー | カスタムレイヤーの画像を読めない | カスタムレイヤーの画像 {image} を読めません: {error} |
| AUM3203 | `ArtworkNoMask` | 警告 | カスタムレイヤーに MapMask のレイヤーが無い | カスタムレイヤーの画像 {image} に MapMask のレイヤーがありません（生成した画像は隠しません） |
| AUM3301 | `SoundReadFailed` | エラー | 音のファイルを読めない | 音「{sound}」のファイル {file} を読めません: {message} |
| AUM8001 | `MapSystemTypeBuiltin` | 警告 | 追加する部屋の種類がゲームにある | マップデータ: systemTypes の {name} はゲームにある名前です（追加せずにゲームの値を使います） |
| AUM8002 | `MapSystemTypeUnknown` | 警告 | 部屋の種類が無い | 部屋 {room} の systemType {systemType} は、ゲームにもマップデータにもありません |
| AUM8003 | `MapColorInvalid` | エラー | 色の書き方 | 色「{color}」を読めません（#RRGGBB か #RRGGBBAA） |
| AUM8004 | `MapRoomTypeDuplicate` | エラー | 部屋の種類が重なっている | 部屋 {room} の種類 {systemType} は、部屋 {other} でも使っています |
| AUM8005 | `DoorOpeningUnknown` | エラー | 知らないドアサボタージュのタイプ | ドアサボタージュのタイプ {value} は使えません（auto か minigame） |
| AUM8006 | `DoorCloseSecondsInvalid` | エラー | 封鎖時間が正しくない | 封鎖時間 {value} は使えません（0 より大きい秒数） |
| AUM8007 | `SpawnOutsideGround` | 警告 | スポーン地点が地面の外に出る | {spawn}で、{players} 人のときに地面の外に出るプレイヤーがいます |
| AUM8008 | `SpawnRadiusInvalid` | エラー | スポーン地点の半径が正しくない | スポーン地点の半径 {value} は使えません（0 以上） |
| AUM8009 | `AmbientValueInvalid` | エラー | 環境音の値の誤り | 環境音の {key} に {value} は使えません |
| AUM8101 | `PlacementIdDuplicate` | エラー | 重複した建物id | 建物のid「{id}」が重複しています。 |
| AUM8102 | `PlacementPositionMissing` | エラー | 配置の座標データ欠落 | 建物「{id}」の配置に座標（position）がありません（原点に置いて生成を続けます） |
| AUM8103 | `PlacementBuildingTwice` | エラー | 同じ建物を 2 回置いた | 建物のファイル {path} を 2 回置いています（buildings[{first}] と同じ） |
| AUM8104 | `PlacementPositionIgnored` | 警告 | 道筋の建物の位置は使わない | 道筋（path）の建物の位置（position）は使いません（ドアの位置から決まる） |
| AUM8105 | `AttachBuildingUnknown` | エラー | 接続先の建物が無い | 接続先の建物「{building}」がありません |
| AUM8106 | `AttachDoorUnknown` | エラー | 接続するドアが無い | 建物「{building}」にドア「{door}」がありません |
| AUM8107 | `AttachNotRoom` | エラー | 通路の建物は接続できない | 建物「{child}」と「{parent}」は接続できません（部屋の建物どうしだけ） |
| AUM8108 | `AttachCycle` | エラー | 接続が輪になる | 建物「{id}」の接続が輪になっています（自分の子孫にはつなげません） |
| AUM8109 | `AttachSideMismatch` | エラー | ドアの向きが向かい合っていない | 建物「{id}」のドア「{door}」（{side}）は、「{parent}」のドア「{parentDoor}」（{parentSide}）につなげません（{need} のドアが要ります） |
| AUM8111 | `AttachDoorWidthMismatch` | 警告 | 接続したドアの幅が違う | 建物「{id}」の接続で、ドアの幅が違います（親 {parentWidth}、子 {childWidth}） |
| AUM8112 | `AttachDoorUsedTwice` | エラー | ドアを 2 つの接続で使った | 建物「{building}」のドア「{door}」は、すでに「{other}」の接続で使っています |
| AUM8113 | `AttachPositionIgnored` | 情報 | 接続した建物の位置は使わない | 建物「{id}」は接続で置くので、position は使いません |
| AUM8114 | `AttachDoorUsedByCorridor` | エラー | 接続したドアに通路をつないだ | 建物「{building}」のドア「{door}」は建物の接続で使っているので、通路「{corridor}」はつなげません |
| AUM8115 | `AttachWallHeightMismatch` | エラー | 接続した壁の高さが違う | 建物「{id}」の接続で、壁の高さが違います（親 {parentHeight}、子 {childHeight}） |
| AUM8201 | `TaskDuplicate` | 警告 | 同じタスクを 2 回入れた | タスク {task} を 2 回入れています |
| AUM8202 | `TaskStartAtUnknown` | エラー | タスクの部屋の種類が無い | タスク {task} の startAt「{startAt}」は、ゲームにもマップデータにも無い部屋の種類です |
| AUM8203 | `TaskNoConsole` | エラー | タスクを受け付けるコンソールが無い | タスク {task}（{taskType}）を受け付けるコンソールが、マップにありません |
| AUM8204 | `TaskTooFewConsoles` | エラー | タスクのコンソールが足りない | タスク {task}（{taskType}）には {need} 個のコンソールが要りますが、{have} 個しかありません |
| AUM8205 | `TaskDefinitionInvalid` | エラー | タスクのデータの誤り | タスク {task} のデータ（アセットパックの tasks）に {key} がありません |
| AUM8206 | `TaskListEmpty` | 警告 | タスクの無い種類 | {list}がありません |
| AUM8207 | `TaskConsoleMismatch` | エラー | タスクに合うコンソールが無い | タスク {task}（{taskType}）に必要なコンソールがありません: {need} |
| AUM8301 | `BackgroundIdDuplicate` | エラー | 重複した背景の id | 背景の id「{id}」が重複しています |
| AUM8302 | `ShapeInvalid` | エラー | 形の書き方 | 形を読めません: {error} |
| AUM8303 | `BackgroundEmpty` | 警告 | 背景が空 | 背景「{id}」は、穴をくり抜くと何も残りません |
| AUM8304 | `PaintInvalid` | エラー | 描き込みの書き方 | 背景「{id}」の描き込み {index} を読めません: {error} |
| AUM8305 | `PaintTooMany` | 警告 | 散布の数が多すぎる | 背景「{id}」の描き込み {index} は、{count} 個のうち {max} 個だけを置きました |
| AUM8306 | `PaintMaskMissing` | 警告 | 散布の範囲の画像が無い | 背景「{id}」の描き込み {index} の範囲の画像「{path}」がありません |
| AUM8401 | `SceneryInvalid` | エラー | 景色の書き方 | 景色「{name}」の {key} に、使えない値があります: {value} |
| AUM8402 | `SceneryIdDuplicate` | エラー | 景色の UID が重複 | 景色の UID「{id}」が重複しています |
| AUM8403 | `ParallaxInvalid` | エラー | パララックスの値 | 「{name}」のパララックスの値 {value} は使えません |
| AUM8404 | `ParallaxNotAllowed` | エラー | パララックスを使えない物 | 「{name}」には、パララックスを使えません |
| AUM9001 | `OutputReadFailed` | エラー | 生成済みの出力を読めない | 生成済みの出力（build/game）を読めません: {error} |
| AUM9002 | `BuildFailed` | エラー | 生成できない | 生成できません: {error} |
| AUM9101 | `EditVertexReferenced` | エラー | 参照されている頂点は消せない | 頂点「{vertex}」は {refs} から参照されているので消せません |
| AUM9102 | `EditInsertOnCurve` | エラー | 曲線の辺には頂点を追加できない | 頂点「{vertex}」からの辺は曲線なので、頂点を追加できません |
| AUM9103 | `EditTooFewVertices` | エラー | 頂点が 3 つより少なくなる | 輪郭の頂点は 3 つより少なくできません |
| AUM9105 | `EditMaskNotEditable` | エラー | このマスクはエディタで塗れない | マスク画像 {image} は PSD ではないので、エディタで塗れません |
| AUM9106 | `EditSaveFailed` | エラー | 保存できない | {path} に保存できません: {error} |
| AUM9107 | `EditSaved` | 情報 | 保存した | {path} に保存しました |
| AUM9108 | `EditTooFewPartitionPoints` | エラー | 境界の点が 2 つより少なくなる | 領域の境界の点は 2 つより少なくできません |
| AUM9109 | `EditAssetNameTaken` | エラー | 同じ表示名のアセットがある | {section} に、もう「{name}」があります |
| AUM9110 | `EditAssetNameInvalid` | エラー | アセットの表示名が使えない | アセットの表示名「{name}」は使えません |
| AUM9111 | `EditAssetExportFailed` | エラー | 書き出せなかった | {path} に書き出せませんでした: {error} |
| AUM9112 | `EditAssetExported` | 情報 | 書き出した | {path} に書き出しました |
