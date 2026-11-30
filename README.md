# macropad-companion

手持ちのマクロパッド（いまは DOIO KB16-01）を、AI エージェントのアプリ（Claude Desktop の Code タブ、GitHub Copilot App など）のための手元のコントローラーに変える、Windows の常駐アプリです。画面をほとんど出さず、タスクトレイに常駐します。パッドのキーの大半は VIA のままにして、このアプリは VIA ではできないことと、VIA では不自然になることだけを受け持ちます。

> **いまの状態: 所有者の PC で毎日使っている（v0.9.1、2026-12-01）**。最初に作る範囲（MVP）は、すべて入りました。いまは、ほかの人にも配れる形にしている途中です（M4、[#91](https://github.com/fukuda-yuki/macropad-companion/issues/91)）。新しい PC への入れ方は [docs/install.md](docs/install.md)、PC での確かめ方は [docs/checks/pc-checklist.md](docs/checks/pc-checklist.md) にあります。

## いまできること

パッドのキーを押すと、常駐アプリが次のことをします。どれも、前に出ているアプリ（Claude Desktop か GitHub Copilot App）に合わせて動きます。

| 手の動き | 起きること |
|---|---|
| アプリのキーを押す | そのアプリが前に出る。閉じていれば起動する |
| 「入力欄へ」を押す | 入力欄にカーソルが入る |
| ノブを回す | 推論の強さが 1 段ずつ変わる |
| 決まり文句のキーを押す | 「続けて」などの文が入力欄に入る。長押しすると、入れて送る |
| 「話す」を押す | 音声入力が始まる。もう一度押すと止まる。押し続けると、押している間だけ録音する |
| 「許可」を 2 回押す | Claude の許可待ちに、1 回だけ許可を返す。2 回目を長押しすると、そのセッションではもう聞かれない |
| 「止める」を押す | 書きかけの入力欄を空にする。長押しすると、許可待ちを断るか、応答を止める |
| 右上のノブを押す（Claude） | 右の欄を開け閉めする |

Claude が許可を待っているかどうかは、タスクトレイのアイコンの色でわかります。アプリは、エラーのとき以外は通知を出しません。

まだできないことは、Copilot App の状態を受け取ること（[#37](https://github.com/fukuda-yuki/macropad-companion/issues/37)）、パッドの光で状態を知らせること（[#38](https://github.com/fukuda-yuki/macropad-companion/issues/38)）、サインインのときに自分で起動すること（[#87](https://github.com/fukuda-yuki/macropad-companion/issues/87)）、英語の表示の Claude Desktop で動くこと（[#88](https://github.com/fukuda-yuki/macropad-companion/issues/88)）です。

## どんなふうに使うか

作業の途中でパッドのキーを押すと、Claude Desktop が前に出て、入力欄にカーソルが入ります。ノブを回すと、推論の強さが 1 段ずつ変わります。Copilot App に切り替えると、同じキーの意味が Copilot 用に変わります。Claude が許可を待っているときは、タスクトレイのアイコンの色が変わります。許可のキーを 2 回押すと、1 回だけ許可します。決まり文句のキーを押すと、その文が入力欄に入ります。

アプリは、UI Automation（画面の部品を外から読んだり押したりする Windows の仕組み）で、入力欄やボタンを探して操作します。常駐アプリの作りは [docs/design/01-architecture.md](docs/design/01-architecture.md) にあります。

## なぜ作るのか

KB16 は VIA でキーの割り当てを変えられます。VIA だけでキー配置 v1.4 まで作りましたが、パッド単体では次のことができませんでした。

| やりたいこと | パッド（VIA）だけでできない理由 |
|---|---|
| ノブで推論の強さを 1 段ずつ上げ下げする | パッドは今の段を覚えておけない。Claude Desktop には 1 段ずつ変えるキーがない |
| 前に出ているアプリに合わせて、キーの意味を自動で切り替える | パッドは PC から情報を受け取れないので、どのアプリが前面かわからない |
| 1 回押すだけで、プロファイルの切り替えとアプリの前面化を両方行う | VIA の 1 キーではどちらか一方しかできない |
| 入力欄へ確実にカーソルを移す | Claude Desktop に入力欄へ移るキーがない。今の回避策はセッションが 2 つ以上あるときしか効かない |
| エージェントの状態（考え中・許可待ち・完了）を手元で知る | パッドには状態が届かない |

逆に、新しいセッション（Ctrl+N）、セッションの切り替え、送信（Enter）など、VIA のキーで自然にできることは VIA に残します。Copilot の音声入力（Ctrl+Space）は、最初は VIA に残しましたが、入力欄にカーソルがないと録音がおかしくなるので、v0.9.1 から常駐アプリが受け持ちます（D-047）。

OpenAI の Codex Micro は、ChatGPT のデスクトップアプリが状態を持つことで、キーの色による状態表示やダイヤルでの推論調整を実現しています。OpenMicro や ClaudeMicro といった個人のプロジェクトも、PC 側で動く常駐プログラムが同じ役割を担っています。このリポジトリでは、その「PC 側の頭脳」を、手持ちのパッドと Windows 向けに作ります。

詳しい経緯と調べたことは [docs/research/00-starting-point.md](docs/research/00-starting-point.md) にあります。

## Codex Micro との違い

Codex Micro は、OpenAI と Work Louder が作った専用の機器です。ChatGPT のデスクトップアプリと組み合わせて動き、アプリが持っているチャットの状態を、キーの色で知らせます。このリポジトリは、同じことを手持ちのパッドと、Claude や Copilot の組み合わせでやろうとするものです。

| 項目 | Codex Micro | このリポジトリ |
|---|---|---|
| 何を使うか | OpenAI と Work Louder の専用機器（限定生産） | すでに持っている KB16 と、この常駐アプリ |
| 対象のアプリ | ChatGPT デスクトップアプリの Codex だけ。ほかのアプリは Work Louder Input の追加レイヤーで、普通のキー割り当てとして使う | Claude Desktop の Code タブ、GitHub Copilot App など |
| OS | macOS（Windows は未確認） | Windows だけ |
| 状態の入手 | ChatGPT アプリ自身がチャットの状態を知っている | hooks などでアプリの外から受け取る |
| 推論の強さ | ダイヤルがアプリの設定を直接動かす | Claude Desktop には 1 段ずつ変えるキーがないので、常駐アプリがモデルのメニューを開いて、次の段を選ぶ（D-026） |
| キーの光 | アプリが直接制御する | パッドの LED を PC から制御できるかは、まだ試していない（#38）。いまはタスクトレイのアイコンで知らせる |
| 向き | 製品として売られている | 自分用に作り、ほかの人にも配れる形にしていく（D-048）。ほかのパッドやアプリは設定で足せる |

操作の感じは Codex Micro から借ります（2 回押しでアプリを前に出す、状態を色や通知で見せる、ダイヤルで推論を変える）。ただし、Codex Micro はアプリと機器が一体なので、状態も推論も正確です。こちらはアプリの外から同じことをするので、アプリの画面が変わると、効かなくなる操作があります。そのときは、設定ファイルのボタンの名前を直します。

## 考え方（仮）

```mermaid
flowchart LR
  pad["パッド（KB16）"] -->|"ほとんどのキー（VIA）"| targets["Claude Desktop<br>GitHub Copilot App<br>ブラウザ など"]
  pad -->|"アプリ用の数個（F13〜F24）"| app["常駐アプリ"]
  app -->|"キー送信・前面化・コマンド入力"| targets
  targets -.->|"状態（考え中・許可待ち・完了など）"| app
  app -->|"知らせる"| notify["通知・画面の表示<br>パッドの光 など"]
```

- VIA で自然にできることは VIA に任せる。常駐アプリが受け持つのは、VIA ではできないことだけにする（前面アプリの判定、状態の受け取り、推論の段を覚えること）
- VIA では不自然な動きになることも、常駐アプリが受け持つ（メニューを開いて選ぶ、入力欄へ戻す）
- 常駐アプリが受け持つキーは、意味を持たないキー（F13〜F24 など）にする。意味づけは、前面のアプリごとに常駐アプリが行う
- 常駐アプリが、推論の段や今のプロファイルなどの状態を覚えておく
- 常駐アプリが受け持つ操作の割り当ては、設定ファイルで変えられるようにする
- エージェントの状態は Claude Code の hooks などで受け取り、通知や表示で知らせる

細かい方式は [docs/DECISIONS.md](docs/DECISIONS.md) にあります。

## 作りの約束（決定）

- C# で作る。Windows の常駐 exe 1 つ。インストールは不要で、管理者権限も要らない
- .NET 10 で作る。.NET は exe に詰めず、PC に入っているもの（会社の PC にも入っている）を使う。.NET Framework 4.8 は使わない
- exe は 1 ファイルにする。v0.9.1 は約 640 KB
- ウイルス対策ソフトに誤認されにくい作りにする。グローバルのキーボードフックを使わず、待ち受けは 127.0.0.1 だけ。自動起動は本人が選んだときだけ。配布前に Defender と会社のセキュリティで確かめる
- パッドのキーの大半は VIA に残す。このアプリが受け持つのは、VIA ではできないことと、VIA では不自然になることだけ

## ゴール

1. ノブで推論の強さを 1 段ずつ上げ下げでき、今の段がわかる
2. 常駐アプリが受け持つキーの意味が、前面のアプリに合わせて自動で切り替わる。パッドでアプリを選ぶと、そのアプリが前に出る
3. 入力欄へ移る、承認など、キーを送るだけでは確実に効かない操作が確実に効く
4. エージェントの状態を、別のアプリを使っているときでも手元で知ることができる
5. 常駐アプリが受け持つ操作を、設定ファイルだけで追加したり変えたりできる。決まり文句の文面は、常駐アプリの小さな設定画面で変えられる
6. PC を替えても、設定のフォルダを写せば同じに使える

新しいセッション、セッションの切り替えなど、VIA のキーで足りる操作は VIA に残します。

## 当面やらないこと

- パッドのファームウェアの書き換え（まずは VIA のまま使う。元に戻せるなら、あとでやってもよい）
- ハードウェアを足すこと（BLE の小さな機器など）
- パッドのキーの割り当てを全部このアプリに移すこと（VIA に残す）
- キーボードやマウスの汎用の割り当てツールになること
- Windows 以外の OS への対応
- .NET を exe に入れること、インストーラーを作ること（exe 1 つのままにする）

要件定義で決めました（D-022）。「他の人への配布」は、最初はやらないことに入れていましたが、2026-12-01 に、配れる形にすると決めました（D-048、[#91](https://github.com/fukuda-yuki/macropad-companion/issues/91)）。

## 進め方

| 段階 | 内容 | マイルストーン |
|---|---|---|
| 0. 調査 | 似たツール、各アプリの操作手段、状態の受け取り方、入出力の手段、技術スタックを調べる | M0 調査 |
| 1. 要件定義 | ユースケースと MVP の範囲、設定の仕組み、機能ごとの仕様、非機能要件、配布の方法を決める | M1 要件定義 |
| 2. 設計と技術検証 | 方式を設計し、不確かなところは小さく試す | M2 設計と技術検証（[#42](https://github.com/fukuda-yuki/macropad-companion/issues/42)） |
| 3. 実装 | MVP から作る | M3 MVP を作る（済み。v0.9.1） |
| 4. 配る | 英語の表示への対応、ライセンス、正式版の公開 | M4 ほかの人に配る（[#91](https://github.com/fukuda-yuki/macropad-companion/issues/91)） |

調査の結果は `docs/research/`、要件定義は `docs/requirements/`、決めたことは [docs/DECISIONS.md](docs/DECISIONS.md) に残します。書き方のルールは [docs/README.md](docs/README.md)、用語は [docs/GLOSSARY.md](docs/GLOSSARY.md) にあります。

## ライセンス

[MIT ライセンス](LICENSE)です。だれでも、使う、直す、配ることができます。条件は、著作権の表示とライセンスの文を残すことだけです。無保証です。

## 参考にしているもの

- [Codex Micro（OpenAI と Work Louder のコントローラー）](https://learn.chatgpt.com/docs/features/codex-micro)
- [OpenMicro（ゲームパッドで Claude Code や Codex を操作する）](https://github.com/stephenleo/OpenMicro)
- [ClaudeMicro（Codex Micro を Claude 用に作り変えた記事）](https://note.com/zephel01/n/nd6b67d2d24fb)
- [Claude Desktop Buddy（Claude Desktop の BLE 連携の参考実装）](https://github.com/anthropics/claude-desktop-buddy)
- [agentsd（Stream Deck で Claude Code の承認と状態表示）](https://github.com/paultyng/agentsd)
- [QMK の doio/kb16](https://github.com/qmk/qmk_firmware/tree/master/keyboards/doio/kb16)
