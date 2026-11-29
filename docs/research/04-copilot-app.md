# 04 GitHub Copilot App を外から操作する手段

- Issue: [#4](https://github.com/fukuda-yuki/macropad-companion/issues/4)
- 調べた日: 2026-11-29
- 調べ方: GitHub Docs の Copilot App のページ（[Open with deep links](https://docs.github.com/en/copilot/how-tos/github-copilot-app/open-with-deep-links)、[agent sessions](https://docs.github.com/en/copilot/how-tos/github-copilot-app/agent-sessions)）を読んだ。リンクの表の一部は、ページが長いため要約で読んだ。DeepWiki の自動生成のページ（App の変更履歴から作られたもの）も読んだ。2026-11-29 に、PC で読むだけのスクリプト（[scripts/inspect-apps.ps1](scripts/inspect-apps.ps1)）を動かした（4.1）。computer use での確認はこれから（6 章）
- 確かめた版: GitHub Copilot App 1.5.0、Windows 11（build 26300）、英語の画面
- 状態: 途中。承認カードと停止ボタンが出ているときの画面と、推論のキーの間隔が残っている
- 前提: [00 の 4 章](00-starting-point.md#4-github-copilot-app)（v1.5.0 で確かめたキー）。hooks と OpenTelemetry は [05 の 2 章](05-agent-status.md#2-github-copilotcli-と-app)

## 結論（承認カードの画面を見るまでは仮）

1. Copilot App の中は、UI Automation（画面の部品を名前で探す Windows の仕組み）で外から読める。タスクトレイにしまってあっても読める（実機）。入力欄、送信ボタン、モデルと推論の強さ、モードの表示が見えた。
2. 一覧の各セッションの部品には、セッションの ID が入っている（実機）。リンク（`ghapp://sessions/<ID>`）や hooks の ID と同じなら、許可待ちのセッションへパッドの 1 キーで移れる（U9）。M2 で確かめる。
3. 推論の強さは、モデルのボタンの名前から読める（実機）。モデルと推論のメニューは Ctrl+Shift+E で開くと表示にあるので、Ctrl+Shift+8 / 9 を何回も送らずに、メニューで直接選べる見込み。

## 1. 操作ごとの手段（案）

#4 の完了の条件の「MVP 候補の操作それぞれに、使う手段と、だめだったときの代わり」です。U の番号は [要件 01](../requirements/01-use-cases.md) のユースケースです。

| 操作 | 使う手段 | 予備の手段 | PC で確かめること |
|---|---|---|---|
| アプリを前に出す（U1） | パッドのキーを受けた直後に `SetForegroundWindow`（07 の 2 章） | 起動していなければ exe を起動する | ホットキーの直後に前に出せるか（01 の 4 章の 5） |
| 入力欄へ移る（U4） | UI Automation で入力欄（4.1）を探し、カーソルを移す | 入力欄の外で文字を打つと入力欄に入る（実機）。今の VIA の「x を打って消す」と同じ | 入力欄は見えた（実機）。カーソルを移せるか |
| 推論の強さ（U3） | 入力欄にカーソルを移してから、Ctrl+Shift+8 / 9 を間をあけて送る（[要件 04](../requirements/04-effort-stepping.md)）。今の段は、モデルのボタンの名前から読み直す（4.1） | モデルと推論のメニュー（Ctrl+Shift+E）で直接選ぶ | 送る間隔。メニューで選べるか（computer use） |
| 状態を知る（U8） | hooks（05 の 2.1）。App でユーザーの hooks が動くかは未確認 | UI Automation で、一覧の各セッションの状態（「Idle」など）を読む（4.1） | 試しの hooks で確かめる（所有者の OK が要る。M2）。許可待ちのときに何と出るか |
| 承認（U5） | VIA の Enter / Esc（[要件 05](../requirements/05-status-and-approval.md) の 4 章） | UI Automation で承認カードのボタンを押す | 承認カードが見えるか（スクリプト。カードが出ているときに動かす） |
| 許可待ちのセッションへ移る（U9） | `ghapp://sessions/<ID>` を開く（3 章。D-022 で Should。まずはアプリを前に出す） | 一覧のセッションの部品を UI Automation で押す（4.1）。コマンドパレット（Ctrl+K） | hooks の `sessionId`、リンクの ID、一覧の部品の ID が同じか（M2） |
| 音声入力（U6） | VIA のまま（Ctrl+Space の長押し。実機） | なし | なし |
| 新しいセッション（U7） | VIA のまま | `ghapp://`（新しい画面を開く） | なし |

## 2. キーと画面

v1.5.0 で確かめたキーは [00 の 4.2](00-starting-point.md#42-手元の-pc-で確かめたことv1502026-11-28) にあります。今回わかったことは次のとおりです。

| こと | 内容 | 根拠 |
|---|---|---|
| コマンドパレット | Ctrl+K で開く。セッションの切り替え（Switch to Session）、リポジトリを選ぶ、設定のページ（Keyboard Shortcuts、MCP Servers など）へ移る、診断のログを集める | 報告（DeepWiki、App の変更履歴から作られたページ） |
| タスクトレイのメニュー | Quick Chat、最近のセッション（5 つ）、診断のログを集める、更新を確かめる、コマンドパレットを開く | 報告（同上） |
| セッションの並び | 左のサイドバーに、リポジトリごとにまとめて並ぶ。クリックで移る。チャットは別の欄 | 公式（agent sessions） |
| セッションの管理 | 設定 → Sessions で、探す、絞り込む、しまう、消す、戻す | 公式（同上） |
| 通知 | 承認待ちや完了を、Windows の通知や音で知らせるかは、ページに書かれていない | 公式のページにない（未確認） |

- 推論の強さを、キー以外で直接選べるかはわかっていません。/ メニューにある項目（00 の 4.2）には、推論の強さとモデルのコマンドが見当たりません（実機、v1.5.0）。6 章の computer use で、メニューと画面下の表示を確かめます。
- ショートカットの設定がどのファイルに保存されるかは、書かれていません（未確認）。6 章のスクリプトで、設定のフォルダのファイル名を見ます。

## 3. リンクで開く（`ghapp://`）

Copilot App は `ghapp://` のリンクを受けます（公式、[Open with deep links](https://docs.github.com/en/copilot/how-tos/github-copilot-app/open-with-deep-links)）。古い書き方の `github-app://` と `gh://` も受けます。主なものは次のとおりです。

| リンク | 動き |
|---|---|
| `ghapp://` | 新しい画面を開く（新しいセッション） |
| `ghapp://sessions/<セッションの ID>` | App の中のセッションを開く |
| `ghapp://chats`、`ghapp://mywork`、`ghapp://recent` | チャットの一覧、自分の作業、最近のものを開く |
| `ghapp://github.com/<owner>/<repo>` | そのリポジトリの準備の画面を開く（なければ clone する） |
| `ghapp://session/new?repo=<owner>/<repo>&prompt=...&mode=plan` | 新しいセッションを、リポジトリ、最初の指示、モードを決めて開く。確かめる画面が出る |

- 指示の文は、入力欄に入るだけで、送られません（公式）。新しいセッション、clone、プラグインのリンクは、確かめる画面が出ます（公式）。
- ブラウザからは、`https://github.com/copilot/app/launch?open=<リンク>` の形でも開けます（公式）。
- App が動いていないときにリンクを開くとどうなるかは、書かれていません（未確認）。

ここから考えたこと（推測）:

- `ghapp://sessions/<ID>` は、許可待ちのセッションへ移る（U9）のに使える見込みです。hooks の入力の `sessionId`（05 の 2.1）と、このリンクの ID が同じものかは、試しの hooks で確かめます。
- 同じなら、Copilot の U9 は MVP の「そのアプリを前に出す」から一歩進められます。Claude Desktop にはこの形のリンクがないので（03 の 3 章）、Copilot だけになります。

## 4. UI Automation

- Claude の computer use で、このアプリを操作できます（実機）。画面の部品が Windows から見えているので、UI Automation でも見える見込みです（推測）。
- 何で作られたアプリか（Electron か WebView2 か）は、まだわかっていません。スクリプトで、部品の種類（`FrameworkId`）を見ます。
- スクリプトで書き出すものは、[03 の 4 章](03-claude-desktop.md#4-ui-automation) と同じです。入力欄の候補、ボタンとメニューの名前、推論の強さとモデルの表示、セッションの並び、リンクの登録先、設定のフォルダのファイル名です。

### 4.1 PC で読んだ結果（2026-11-29）

実機。App はタスクトレイにしまってあり、ウィンドウは隠れていました。ウィンドウは出さずに読みました。承認カードと停止ボタンは、動いているセッションがなかったので見ていません。

アプリの見分け

- プロセス名は `github`（`github.exe`）で、置き場所は `%LOCALAPPDATA%\Programs\GitHub Copilot\` です。インストール先はユーザーごとで、パッケージにはなっていません。
- Tauri（Rust の画面の仕組み）と WebView2（Windows の Edge の部品）で作られています。ウィンドウのクラスは `Tauri Window`、題名は「GitHub Copilot」です。
- 「copilot」という名前で探すと、別のアプリの Microsoft Copilot（`copilotapp.exe`）が見つかります。プロセス名は `github` で探します（スクリプトも直しました）。

中が見えるか

- ふつうの探し方（UI Automation のいちばん上から探す）では見えません。隠れたウィンドウは、いちばん上の一覧に出ないためです。Windows のウィンドウの一覧から、中の WebView2 のウィンドウを直接たどると見えました。部品は 240 個ほどで、1 秒かかりませんでした。最初の数秒は部品が増えていきます。スクリプトは、隠れたウィンドウもたどるように直しました。

| 部品 | 見え方 | 使い道 |
|---|---|---|
| 入力欄 | 種類 Edit、名前「Message」。書き込める。カーソルを置ける。書き込める Edit はこれだけ | U4 |
| 送信ボタン | 「Send message」。入力欄が空のときは押せない状態 | 書きかけがあるかを、中身を読まずに知る |
| モデルのボタン | 名前が「<モデル> <推論の強さ>, model and reasoning, Ctrl + Shift + E」。中に推論の強さの文字がある | 今の推論の強さを読み直す（U3）。メニューで直接選ぶ（予備） |
| モードのボタン | 「Mode: Interactive, Ctrl + Shift + M」 | 今のモードを読む |
| 音声入力 | 「Start voice recording」。キーの表示はない | U6 は VIA の Ctrl+Space のまま |
| 推論の強さの記録 | 会話の欄に「Reasoning effort changed from <前> to <後>」と出る。画面読み上げ用の知らせの欄（ID が決まっている）にも、変わったことが出る | 変わったことを知る合図 |
| セッションの一覧 | 木の形の一覧で、リポジトリごとのまとまりの下に、セッションが「<題名>. <状態>.」の名前で並ぶ（状態は「Idle」など）。部品の ID にセッションの ID が入っている。今開いているものの印はない | U8 の予備、U9 |
| 今のセッション | 画面の上の見出し「Session: <題名>」 | 今開いているセッションを知る |
| キーの表示 | 名前の中にだけある。Ctrl+B（一覧）、Ctrl+K（探す）、Ctrl+[ / ]（戻る / 進む）、Ctrl+,（設定）、Ctrl+Shift+E（モデルと推論）、Ctrl+Shift+M（モード）、Ctrl+Shift+U（使用量）、Ctrl+Alt+Shift+N（新しいプロジェクト） | 00 の 4.2 と合う。Ctrl+Shift+E は新しくわかった |

設定のファイル

- ショートカットを保存するファイルは見つかりませんでした（実機）。表示されているキーは初期値と思われます。変えた値は、WebView2 の保存場所か `%USERPROFILE%\.copilot` のデータベースにある見込みです（推測。中は開いていません）。
- `ghapp://`、`github-app://`、`gh://` のリンクは、どれも `github.exe` に登録されていました（実機）。

### 4.2 PC で操作した結果（2026-11-29、#36）

実機。[spikes/02-ui-actions](../../spikes/02-ui-actions/) のスクリプトと computer use で試しました。版は 1.5.0 です。開いていたセッションは、モデルの欄に「ローカルのセッションが動いているときにモデルが使える」という意味の項目が出ていて、セッションが動いていない状態でした。このため、結果は確かとはいえません。

| 操作 | 結果 |
|---|---|
| 入力欄にカーソルを置く | できた |
| Ctrl+Shift+8 / 9 | 押してから 4 秒のうちに、モデルのボタンの段は変わらなかった。ところが、終わったあとに読むと、段が 1 つ下がっていた。表示が大きく遅れて変わるか、セッションが動いていないために遅れたと見られる |
| モデルのボタンのメニュー | 「Model, <モデル>」「Effort, <段>」の項目がある。UI Automation で「Effort」を開こうとすると、すぐ閉じた。マウスで開くと、このモデルでは High、Extra High、Max の 3 つが出た |
| メニューで Max を選ぶ（マウス） | 会話の欄に「Model changed to <モデル> Max」と出た。入力欄の下の表示は High のままだった |
| 送信ボタン | 名前は「Send message」 |

- 段の並びはモデルで変わります（このモデルは 3 つ）。並びは、メニューを開いて読むのが確かです。
- セッションが動いている状態で、もう一度測る必要があります（#36 に残しました）。

## 5. 連携の口

| 口 | わかっていること | 詳しく書いた場所 |
|---|---|---|
| hooks | App は、リポジトリの hooks とプラグインの hooks に対応する、と説明のページにある。ユーザーの hooks（`%USERPROFILE%\.copilot\hooks\`）が App で動くかは未確認 | 05 の 2.1 |
| OpenTelemetry | http の宛先には送らず、会社の管理設定も要る。状態の手段にしない | 05 の 2.2 |
| リンク（`ghapp://`） | 決まったセッションを開ける | 3 章 |
| `copilot app` コマンド | App を開き、新しいセッションへのリンクを開ける | [00 の 4.1](00-starting-point.md#41-公式の情報) |

## 6. PC で確かめること

| 順 | こと | だれが | 変わるもの |
|---|---|---|---|
| 1 | スクリプトを 1 回動かす（4 章）。済み（4.1） | こちら（PC のセッションで） | なし。一時フォルダは最後に消した |
| 2 | computer use で、推論のキーの間隔を測る（0.3 秒、0.6 秒、1 秒あけて 3 回ずつ）。Ctrl+Shift+E のメニューで、推論の強さを直接選べるかを見る | こちら。所有者がいるときに、一言いってから | 試しのセッションの推論の強さ（終わったら元に戻す） |
| 3 | computer use で、承認カードが出ている間にスクリプトを動かす | こちら。同上 | 試しのセッションで、無害なコマンドを 1 回動かす |
| 4 | 試しの hooks で、App でユーザーの hooks が動くか、`sessionId` とリンクの ID が同じかを見る（05 の 6 章） | こちら。hooks を足すので、所有者の OK が要る | `%USERPROFILE%\.copilot` の hooks（終わったら戻す） |

2 は M2 の #36、3 と 4 は #37 で行います（要件 01 の 8 章の 6 と 7）。

## 7. 決めたこと、決まっていないこと

決めたこと: まだありません。

決まっていないこと:

| こと | 決まる条件 |
|---|---|
| 入力欄へ移る手段（U4） | 入力欄は見えた。カーソルを移せるか（M2）。だめなら、今の VIA の形のまま |
| 推論のキーを送る間隔（U3） | 6 章の 2 で測る |
| Copilot の状態の受け方（U8） | 6 章の 4（M2）。hooks がだめなら UI Automation で読む |
| 許可待ちのセッションへ移る手段（U9） | 6 章の 4 で、ID が同じか |
| ショートカットの設定を常駐アプリの設定と一緒に管理するか | 保存先のファイルは見つからなかった。管理しない見込み |

## 出典

| 資料 | URL |
|---|---|
| Open with deep links（GitHub Docs） | https://docs.github.com/en/copilot/how-tos/github-copilot-app/open-with-deep-links |
| Agent sessions（GitHub Docs） | https://docs.github.com/en/copilot/how-tos/github-copilot-app/agent-sessions |
| Command palette and deep links（DeepWiki、自動生成） | https://deepwiki.com/github/app/3.4-command-palette-and-deep-links |
