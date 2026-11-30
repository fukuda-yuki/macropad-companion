# ドキュメント

| 場所 | 中身 |
|---|---|
| [research/](research/) | 調査のメモ。調査の Issue 1 つにつき 1 ファイル（例: `research/02-similar-tools.md`）。出発点は [00-starting-point.md](research/00-starting-point.md) |
| [requirements/](requirements/) | 要件定義。ユースケース、機能ごとの仕様、非機能要件。要件定義の Issue で作る。最初は [02-config.md](requirements/02-config.md)（設定ファイル） |
| [design/](design/) | 設計。常駐アプリの作り（部品、係、設定の読み込み、テストのしかた）。最初は [01-architecture.md](design/01-architecture.md) |
| [install.md](install.md) | 入れ方。新しい PC で使い始める手順と、PC やアプリが違うときに直すところ |
| [checks/](checks/) | PC での確かめ方。版ごとに、本物のパッドとアプリで確かめる項目（[pc-checklist.md](checks/pc-checklist.md)） |
| [DECISIONS.md](DECISIONS.md) | 決めたことの記録。何を選び、なぜそうしたか |
| [GLOSSARY.md](GLOSSARY.md) | 用語集。要件や設定で使う言葉をそろえる |

## 書き方のルール

- 事実には根拠を付けます。URL、確かめた日、アプリのバージョンを書き、「実機」「公式」「報告」「未確認」のどれかを添えます（意味は [00-starting-point.md](research/00-starting-point.md) の冒頭）。
- 「できない」「ない」と書く前に、実際のアプリで確かめます。確かめ方も書きます。公式の一覧ページは実際のアプリより遅れていることがあります。
- 推測は推測と書きます。
- 個人の環境の情報（ユーザー名が入ったパス、アカウント名など）は書きません。パスは `%USERPROFILE%` や `%APPDATA%` で書きます。
- 1 つの Issue が終わったら、結論をファイルの先頭に 3 行以内でまとめ、決めたことは DECISIONS.md に足します。
