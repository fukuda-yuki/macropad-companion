# macropad-companion

左手のマクロパッド（いまは DOIO KB16-01）を、AI エージェントのアプリ（Claude Desktop の Code タブ、GitHub Copilot App など）を操作するための手元のコントローラーにする、Windows の常駐アプリです。

> **いまの状態: 計画中（調査と要件定義）**。実装はまだ始めていません。進め方は Issue [#1](https://github.com/fukuda-yuki/macropad-companion/issues/1) にまとめています。

## なぜ作るのか

KB16 は VIA でキーの割り当てを変えられます。VIA だけでキー配置 v1.4 まで作りましたが、パッド単体では次のことができませんでした。

| やりたいこと | パッド（VIA）だけでできない理由 |
|---|---|
| ノブで推論の強さを 1 段ずつ上げ下げする | パッドは今の段を覚えておけない。Claude Desktop には 1 段ずつ変えるキーがない |
| 前に出ているアプリに合わせて、キーの意味を自動で切り替える | パッドは PC から情報を受け取れないので、どのアプリが前面かわからない |
| 1 回押すだけで、プロファイルの切り替えとアプリの前面化を両方行う | VIA の 1 キーではどちらか一方しかできない |
| 入力欄へ確実にカーソルを移す | Claude Desktop に入力欄へ移るキーがない。今の回避策はセッションが 2 つ以上あるときしか効かない |
| エージェントの状態（考え中・許可待ち・完了）を手元で知る | パッドには状態が届かない |

OpenAI の Codex Micro は、ChatGPT のデスクトップアプリが状態を持つことで、キーの色による状態表示やダイヤルでの推論調整を実現しています。OpenMicro や ClaudeMicro といった個人のプロジェクトも、PC 側で動く常駐プログラムが同じ役割を担っています。このリポジトリでは、その「PC 側の頭脳」を Windows 向けに作ります。

詳しい経緯と調べたことは [docs/research/00-starting-point.md](docs/research/00-starting-point.md) にあります。

## 考え方（仮）

```text
  パッド ── 意味を持たないキー（F13〜F24 など）──▶ 常駐アプリ ── キー送信・前面化・コマンド入力 ──▶ Claude Desktop
                                                    │  ▲                                          GitHub Copilot App
                                                    │  └── 状態（考え中・許可待ち・完了など） ◀──  ブラウザ など
                                                    ▼
                                           通知・画面表示・パッドの LED など
```

- パッドは意味を持たない信号を送るだけにして、意味づけは常駐アプリが前面のアプリごとに行う
- 常駐アプリが、推論の段や今のプロファイルなどの状態を覚えておく
- 割り当てとアクションは設定ファイルで変えられるようにし、アプリやパッドを増やすときにコードを書かなくて済むようにする
- エージェントの状態は Claude Code の hooks などで受け取り、通知や表示で知らせる

細かい方式は、調査と要件定義で決めます。

## ゴール（仮）

1. ノブで推論の強さを 1 段ずつ上げ下げでき、今の段がわかる
2. 前面のアプリに合わせてプロファイルが自動で切り替わる。パッドでアプリを選ぶと、そのアプリが前に出る
3. 入力欄へ移る、新しいセッション、セッションの切り替え、承認などの操作が確実に効く
4. エージェントの状態を、別のアプリを使っているときでも手元で知ることができる
5. 設定ファイルだけで、割り当て・アクション・対象アプリを追加したり変えたりできる

## 当面やらないこと（仮）

- パッドのファームウェアの書き換え（まずは VIA のまま使う）
- Windows 以外の OS への対応
- 他の人への配布（まずは自分用。ただし、ほかのパッドでも使える作りにはする）

どれも要件定義で見直します。

## 進め方

| 段階 | 内容 | マイルストーン |
|---|---|---|
| 0. 調査 | 似たツール、各アプリの操作手段、状態の受け取り方、入出力の手段、技術スタックを調べる | M0 調査 |
| 1. 要件定義 | ユースケースと MVP の範囲、設定の仕組み、機能ごとの仕様、非機能要件、配布の方法を決める | M1 要件定義 |
| 2. 設計と技術検証 | 方式を設計し、不確かなところは小さく試す | 要件定義のあとに作る |
| 3. 実装 | MVP から作る | 同上 |

調査の結果は `docs/research/`、要件定義は `docs/requirements/`、決めたことは [docs/DECISIONS.md](docs/DECISIONS.md) に残します。書き方のルールは [docs/README.md](docs/README.md)、用語は [docs/GLOSSARY.md](docs/GLOSSARY.md) にあります。

## 参考にしているもの

- [Codex Micro（OpenAI と Work Louder のコントローラー）](https://learn.chatgpt.com/docs/features/codex-micro)
- [OpenMicro（ゲームパッドで Claude Code や Codex を操作する）](https://github.com/stephenleo/OpenMicro)
- [ClaudeMicro（Codex Micro を Claude 用に作り変えた記事）](https://note.com/zephel01/n/nd6b67d2d24fb)
- [Claude Desktop Buddy（Claude Desktop の BLE 連携の参考実装）](https://github.com/anthropics/claude-desktop-buddy)
- [agentsd（Stream Deck で Claude Code の承認と状態表示）](https://github.com/paultyng/agentsd)
- [QMK の doio/kb16](https://github.com/qmk/qmk_firmware/tree/master/keyboards/doio/kb16)
