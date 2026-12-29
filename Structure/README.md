# AUMapSystem の設計

今使っている設計だけを置く。

| 文書 | 内容 |
|---|---|
| [Overview.md](Overview.md) | ツールの分担と、プロジェクトの依存 |
| [DataModel.md](DataModel.md) | マップの入力の構造（ファイルと、JSON の中身） |
| [Classes.md](Classes.md) | クラス図（保存・操作・生成・エディタ） |
| [Flows.md](Flows.md) | 処理の流れ（操作の適用・元に戻す・生成・エディタと AI の同時作業） |
| [Glossary.md](Glossary.md) | 用語集。画面・文書・コードのコメントは、この言葉で書く |

## 決まり

- 設計を変えたら、同じ作業の中で図も直す。
- 使わなくなった図は、ここから消して消す。
- 図は Mermaid で書く。クラス図のクラスの名前と、データの図のプロパティは、コードと同じにする。
- 診断（エラー・警告）の一覧は [Docs/Diagnostics.md](../Docs/Diagnostics.md)。`aumap-cli codes --markdown` で作る。
