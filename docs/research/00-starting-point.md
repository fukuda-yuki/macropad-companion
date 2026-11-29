# 出発点: 計画を始めた時点でわかっていること

- まとめた日: 2026-11-29
- 元にしたもの: KB16 のキー配置 v1.4 を VIA だけで作ったときに確かめたこと（手元の PC で実際に押したものを含む）と、計画のために追加で調べた公開情報
- このメモは出発点です。各 Issue の調査で確かめ直し、結果は `docs/research/` の各ファイルに書きます。

根拠の表し方は次のとおりです。

| 表記 | 意味 |
|---|---|
| 実機 | 手元の PC で実際に押したり、設定画面を見たりして確かめた |
| 公式 | 公式のドキュメントや仕様に書いてある |
| 報告 | issue、ブログ、記事などの報告。まだ自分では確かめていない |
| 未確認 | まだわかっていない |

## 1. パッド（DOIO KB16-01）

| 項目 | 内容 | 根拠 |
|---|---|---|
| 配置 | 4×4 の 16 キーと、ノブ 3 つ（左上の小ノブ A、右上の小ノブ B、右下の大ノブ C）。ノブは押し込める | 実機 |
| VIA | 4 レイヤー、マクロ 16 個。マクロの中で待ち時間（`{150}` など）が使える | 実機 |
| USB ID | VID `0xD010` / PID `0x1601`。QMK の `doio/kb16/rev2`（keyboard_name `KB16-01`）と一致する。→ #6 で調べたところ、この ID は rev1 と共通の設定にあり、ID だけでは版を見分けられません（[06 の 1 章](06-pad-and-pc.md#1-パッドの中身)） | 実機、[QMK info.json](https://cgit.krebsco.de/qmk_firmware/tree/keyboards/doio/kb16/rev2/info.json) |
| 中身 | MCU は STM32F103 系（readme では APM32F103CBT6）。キーごとの RGB（rgb_matrix、WS2812）、エンコーダー 3 つ、OLED 画面 | [QMK readme](https://cgit.krebsco.de/qmk_firmware/plain/keyboards/doio/kb16/rev2/readme.md) |
| マトリクス | 4 行 × 5 列。ノブの押し込みは 4 番（A）、9 番（B）、14 番（C） | 実機（VIA の layout ファイル） |
| PC から操作できること | VIA の照明の設定（色・明るさ）を PC から変えられるか、OLED に何が出せるか、Raw HID で何ができるか。→ #6 で調べ、パッド全体の照明は変えられる見込み、OLED とキーごとの色は今のファームウェアでは変えられない、とわかりました（[06 の 3 章](06-pad-and-pc.md#3-pc-からパッドへ)） | 未確認 |

## 2. VIA だけでやってみてわかった限界

キー配置 v1.4（2026-11-29 に書き込み済み）を作る中でぶつかったことです。

- **推論の強さを 1 段ずつ変えられない。** Claude Desktop には 1 段ずつ上げ下げするキーがなく、要望が出ている段階です（[anthropics/claude-code#111160](https://github.com/anthropics/claude-code/issues/111160)）。v1.2 の「メニューを開いて矢印で選ぶ」マクロは失敗して画面がちらつき、v1.3 の Ctrl+Shift+E は手元の PC でメニューが開きませんでした。いまはノブ C を左に回すと `/effort low`、右に回すと `/effort max`、押すと `/effort high` を打って送っています（実機）。
- **1 回押すだけでは「切り替え」と「前面化」を両方できない。** VIA の 1 キーではレイヤー切り替え（`TO(n)`）とアプリの前面化（Win+数字）のどちらかしかできないので、2 回押しで代用しています。Win+数字はタスクバーの並び順に左右され、すでに前にあるアプリは最小化されます（実機、公式）。→ #7 で調べ、常駐アプリならパッドのキーを受けた直後に前に出せる見込みです（[07 の 2 章](07-windows-automation.md#2-アプリを前に出す)）。
- **入力欄へ確実に戻れない。** Claude Desktop には入力欄へ移るキーがありません（公式の一覧にない）。Ctrl+Tab を 2 回押して元のセッションに戻ると入力欄にカーソルが戻る作り（[#107231](https://github.com/anthropics/claude-code/issues/107231)、[#90743](https://github.com/anthropics/claude-code/issues/90743)）を使っていますが、セッションが 2 つ以上あるときしか効きません。送信したあとはフォーカスが停止ボタンへ移り、次の Enter で応答が止まります（[#84912](https://github.com/anthropics/claude-code/issues/84912)、not planned）。→ #7 で、UI Automation で入力欄にカーソルを移す方式を第一の手段にしました。PC での確認が要ります（[07 の 1 章](07-windows-automation.md#1-4-つの操作の方式)）。
- **Copilot App の推論キーは条件付き。** Ctrl+Shift+8 / 9 は入力欄にカーソルがあるときだけ効きます。変えるたびにモデルへのつなぎ直しが入り、速く回すと画面下の表示と実際の値がずれました。実際の値は会話の欄に出る「Reasoning effort changed …」の記録でわかります（実機）。
- **文字を打つマクロは IME に弱い。** 日本語 IME がオンだと崩れるので、先頭で `{KC_HANJ}` を送って IME を切り、JIS 配列でも崩れない文字だけを使っています（実機）。→ #7 で、IME に左右されにくい送り方（Unicode の文字として送る）を第一の手段にしました。PC での確認が要ります（[07 の 4.2](07-windows-automation.md#42-日本語-ime)）。
- **状態がわからない。** パッドは PC から情報を受け取れないので、考え中・許可待ち・完了を手元で知る方法がありません。

## 3. Claude Desktop（Code タブ）

### 3.1 公式に載っているショートカット

公式の表は macOS の表記です。Windows では Cmd を Ctrl、Cmd+Option を Alt、Cmd+Ctrl を Ctrl+Alt に読み替える、と同じページに書いてあります（[公式 desktop](https://code.claude.com/docs/en/desktop)）。

| 操作 | Windows のキー | 補足 |
|---|---|---|
| 新しいセッション | Ctrl+N | |
| セッションの切り替え | Ctrl+Tab / Ctrl+Shift+Tab | Windows では直前に使った順に移るという報告あり（#107231） |
| 次 / 前のセッション | Ctrl+Shift+] / Ctrl+Shift+[ | |
| サイドチャット | Ctrl+; | `/btw` と同じ |
| モデルのメニュー | Ctrl+Shift+I | Opus 5 では推論の強さもこのメニューの中で選ぶ |
| 推論の強さのメニュー | Ctrl+Shift+E | 手元の PC では開かなかった（実機、v1.3） |
| 権限モードのメニュー | Ctrl+Shift+M | Manual・Accept edits・Plan・Auto・Bypass permissions。Desktop では Shift+Tab でモードは巡回しない |
| 応答を止める | Esc | |
| ショートカットの一覧 | Ctrl+/ | |
| セッションを閉じる | Ctrl+W | |
| 開いているメニューの項目を選ぶ | 1〜9 | |

### 3.2 載っていないもの、問題になりそうなもの

- 入力欄へ移るキー、承認・拒否のキー、音声入力のキーは公式の一覧にありません（公式）。
- 承認: 2026 年 10 月以降は「Allow once」が Ctrl+Enter、「Always allow」が Ctrl+Shift+Enter という報告があります（古い版では逆）。許可カードの主ボタンが「Always allow」になり、反射的に押すと常に許可されてしまうという報告もあります（[#102136](https://github.com/anthropics/claude-code/issues/102136)）。どちらも未確認です。→ #3 で、並びによってキーの意味が変わる報告と、見ていない許可カードが答えられていた報告を見つけました。承認はキーではなく hooks の返事で返します（[03 の 2.3](03-claude-desktop.md#23-承認のキー報告)）。
- 音声入力: 初期値は Ctrl+D で、設定で変更と「Hold to record」ができるという非公式の情報があります（未確認）。→ #3 で、「Desktop には音声入力のキーがなく、マイクのボタンしかない」という報告も見つけました。PC で設定を見て確かめます（[03 の 2.4](03-claude-desktop.md#24-音声入力報告)）。
- `keybindings.json` は Desktop では読まれません（[#84101](https://github.com/anthropics/claude-code/issues/84101)）。キーの割り当てをアプリ側で変える手段は今のところ見つかっていません。
- 入力欄にカーソルがあると PgUp / PgDn が効きません（[#104413](https://github.com/anthropics/claude-code/issues/104413)）。
- 左サイドバーは Ctrl+B という報告があります（[#105136](https://github.com/anthropics/claude-code/issues/105136)、未確認）。右のセッションレールはボタンでしか開閉できません（公式）。

### 3.3 推論の強さ

- `/effort` コマンドで `low`・`medium`・`high`・`xhigh`・`max`・`auto` を指定できます（[公式 commands](https://code.claude.com/docs/en/commands)）。
- 今の段をほかのプログラムから読む方法（設定ファイルのキー、ステータス行など）は見つかっていません（未確認）。→ #12 で、hooks に届く段と、アプリの画面（推論のメニューなど）から読み直すことにしました。画面から読めるかは #3 で確かめます（[要件 04 の 3 章](../requirements/04-effort-stepping.md#3-今の段の知り方)）。

### 3.4 設定ファイルと hooks

- Desktop は CLI と同じ設定ファイルを読む、と公式にあります（`permissions.defaultMode` の説明の中）。`~/.claude/settings.json` の `env` はローカルのセッションに効きます（公式）。
- hooks は、ターミナル、IDE の拡張、Desktop アプリ、クラウドのセッションで同じように動く、と hooks の公式リファレンスにあります（[公式 hooks](https://code.claude.com/docs/en/hooks)）。手元の PC ではまだ確かめていません。
- hooks の種類は `command`、`http`、`mcp_tool`、`prompt`、`agent` です。HTTP の hooks は `url`・`headers`・`timeout` などを書き、イベントの JSON が POST で届きます。つながらないときは Claude Code がそのまま続ける（既定）とされていますが、細かい挙動はまだ読み切れていません（公式、一部未確認）。→ #5 で確かめました（[05 の 1.2](05-agent-status.md#12-hooks-の種類と常駐アプリが止まっているときの動き)）。
- どの hooks にも `session_id`、`transcript_path`、`cwd`、`permission_mode`、`hook_event_name` が届きます。ツールのイベントには推論の強さ（`effort`）も入るという記載がありますが、まだ確かめていません。入っていれば、今の段を知る手がかりになります（#12）。→ #5 で公式に確かめました（[05 の 1.3](05-agent-status.md#13-届く情報)）。
- 外からセッションを開いたりプロンプトを送ったりする URL スキームや CLI は見つかっていません（未確認）。→ #3 で調べました。`claude://` のリンクで新しいセッションは開けますが、書きかけの文と入れ替わるので、常駐アプリでは使いません。今あるセッションを開くリンクはありません（[03 の 3 章](03-claude-desktop.md#3-リンクで開くclaude)）。

### 3.5 UI Automation

- [Claude-Dictate-Hotkey](https://github.com/AweGuider/Claude-Dictate-Hotkey)（AutoHotkey v2、Windows 用）は、UI Automation で Claude Desktop の Dictate ボタンを名前で探して押しています。画面の座標はクリックしていません。Windows の Claude Desktop は UI Automation で要素をたどれる見込みが高いです（報告）。
- ただし、この方法は英語の UI 前提で、UI が変わると壊れます。このツールは、ボタンが見つからないときは音を鳴らして止まる作りです（報告）。→ #7 で、.NET の UI Automation で Claude Desktop の中まで見えるかを、M2 の最初に PC で確かめることにしました（[07 の 5 章](07-windows-automation.md#5-ui-automation)）。

### 3.6 Claude Desktop Buddy（BLE）

Anthropic が 2026 年 5 月に公開した、Claude Desktop と Bluetooth（BLE）でつながる机上デバイスの参考実装と仕様です（[README](https://github.com/anthropics/claude-desktop-buddy)、仕様は同じリポジトリの `REFERENCE.md`）。

- macOS と Windows の Claude Desktop で使えます。開発者モードが必要で、「公式にサポートされた機能ではない」と明記されています（公式）。
- 有効にする手順: Help → Troubleshooting → Enable Developer Mode で Developer メニューを出し、Developer → Open Hardware Buddy… → Connect で、スキャン結果からデバイスを選びます（公式）。
- Desktop がスキャンして接続する側で、デバイスは名前が `Claude` で始まる Nordic UART Service（`6e400001-b5a3-f393-e0a9-e50e24dcca9e`）を広告する側です（公式）。
- やり取りは 1 行に 1 つの JSON です。Desktop からは状態のまとめ（`total`、`running`、`waiting`、`msg`、`entries`、`tokens`、`tokens_today`、判断が必要なときは `prompt` に `id`・`tool`・`hint`）が、変化したときと 10 秒ごとに届きます（公式）。
- デバイスからは `{"cmd":"permission","id":"…","decision":"once"}` または `"deny"` を返して、1 回だけ許可するか拒否できます。セッションの切り替え、推論の強さ、プロンプトの送信はできません（公式）。
- 「Nordic UART Service を広告して改行区切りの JSON を読めれば、Arduino、ESP32、nRF52、BLE ドングル付きの Raspberry Pi など何でもよい」とあります（公式）。PC 自身がこのデバイスの役を兼ねられるかは書かれていません（未確認）。→ #5 で調べ、PC だけでは難しい見込みです（[05 の 3 章](05-agent-status.md#3-claude-desktop-buddyble)）。

## 4. GitHub Copilot App

### 4.1 公式の情報

- Copilot CLI の上に作られたアプリです。macOS・Linux・Windows で動き、セッションごとに git の worktree とブランチを作ります。モードは Interactive・Plan・Autopilot、推論の強さはセッションごとに変えられます（[公式](https://docs.github.com/en/copilot/concepts/agents/github-copilot-app)、[ブログ](https://github.blog/news-insights/product-news/github-copilot-app-the-agent-native-desktop-experience/)）。
- `copilot app` コマンドでアプリを開き、新しいセッションへのディープリンクを開けます。ディープリンクの説明ページもあります（[CLI リファレンス](https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-command-reference)、[Open with deep links](https://docs.github.com/en/copilot/how-tos/github-copilot-app/open-with-deep-links) は未読）。→ #4 で読みました。`ghapp://sessions/<ID>` で決まったセッションを開けます（[04 の 3 章](04-copilot-app.md#3-リンクで開くghapp)）。
- CLI には hooks と OpenTelemetry での監視があります（[hooks の説明](https://docs.github.com/en/copilot/concepts/customizations/hooks) は未読）。App で同じ hooks が動くかは未確認です。→ #5 で調べました（[05 の 2 章](05-agent-status.md#2-github-copilotcli-と-app)）。
- 設定ファイルは `~/.copilot/settings.json` と、リポジトリの `.github/copilot/settings.json` です（公式）。
- 公式のスラッシュコマンド一覧ページは、実際のアプリより項目が少ないです（実機で確認済み）。

### 4.2 手元の PC で確かめたこと（v1.5.0、2026-11-28）

| 操作 | キー | 補足 |
|---|---|---|
| キーの割り当ての変更 | 設定 → Accessibility → Keyboard shortcuts | すべてのコマンドを変えられる |
| 左 / 右のサイドバー | Ctrl+B / Ctrl+Alt+B | |
| 使用量 | Ctrl+Shift+U | `/usage` と同じ画面 |
| モードの巡回 | Ctrl+Shift+M | Interactive → Plan → Autopilot。入力欄にカーソルがあるとき |
| 推論の強さ −/＋ | Ctrl+Shift+8 / 9 | 入力欄にカーソルがあるときだけ効く。速く押すと表示がずれる |
| 承認 / 拒否 | Enter / Esc | 承認カードで。Esc は応答中なら停止 |
| 音声入力 | Ctrl+Space（長押し） | 設定で Push to talk をオン。日本語には多言語モデルが要る |

- 入力欄へ移るコマンドはありません。入力欄の外で文字を打つと入力欄に入ります。セッションを移ると入力欄にカーソルが入ります。
- / メニューにあるもの: `/ask`（別名 `/btw`）、`/side`、`/goal`（別名 `/autopilot`）、`/usage`、`/context`、`/fork`、`/clear`（`/reset`、`/new`）、`/research`、`/chronicle`。ないもの: `/rewind`、`/undo`、`/recap`。
- Claude の computer use でこのアプリを操作できます（調査や確認に使える）。Claude Desktop のほうは computer use で操作できませんでした。

### 4.3 関連するリポジトリ

- [fukuda-yuki/local-agent-monitor](https://github.com/fukuda-yuki/local-agent-monitor): Copilot Chat と Copilot CLI の OpenTelemetry のデータを集めて分析する検証リポジトリ。Copilot の状態を受け取る方法として使える可能性があります。

## 5. 似たツール

| 名前 | 形 | 対象 | OS | 状態の受け取り方 | 操作の送り方 | 設定 |
|---|---|---|---|---|---|---|
| [Codex Micro](https://learn.chatgpt.com/docs/features/codex-micro) | 専用の機器（キー、ダイヤル、スティック、キーごとの LED）。2026 年 7 月、230 ドル | ChatGPT デスクトップアプリの Codex | macOS（Windows 対応の報告あり） | アプリ自身が状態を持つ | アプリが直接 | アプリの設定画面。ほかのアプリ用のレイヤーは Work Louder Input で |
| [OpenMicro](https://github.com/stephenleo/OpenMicro) | ゲームパッド | Claude Code CLI、Codex CLI、Codex アプリ | macOS 優先 | hooks を自動で入れる | CLI を PTY で包んで直接入力する。Codex アプリは `codex://` ディープリンクとキー送信 | `~/.openmicro/config.json`（layers、bindings、actions） |
| [ClaudeMicro](https://note.com/zephel01/n/nd6b67d2d24fb) | Codex Micro を流用し、F1〜F20 だけを送る | Claude Code、Claude の Cowork | macOS | 画面の隅に表示（取り方は記事にない） | Hammerspoon が前面アプリに合わせてキーを送る | Lua（Hammerspoon） |
| [Claude Desktop Buddy](https://github.com/anthropics/claude-desktop-buddy) | ESP32 などの BLE 機器 | Claude Desktop | macOS、Windows | Desktop から BLE で届く | BLE で許可・拒否を返す | ファームウェア |
| [agentsd](https://github.com/paultyng/agentsd) | Stream Deck | Claude Code | macOS のみ | HTTP の hooks（16 種類）を `127.0.0.1:9200` で受ける | 承認は PermissionRequest の hook の応答で返す。停止は Ctrl+C | なし |
| [streamdeck-claude](https://github.com/JulienCr/streamdeck-claude) | Stream Deck | Claude Code CLI | macOS、Windows | hooks を状態の遷移に変換する | 作業フォルダのコピー、ターミナルのタブを前へ | なし |
| [Claude-Dictate-Hotkey](https://github.com/AweGuider/Claude-Dictate-Hotkey) | キーボードのホットキー | Claude Desktop | Windows | なし | UI Automation でボタンを押す | 設定画面（ini ファイル） |
| [Stream Deck の Claude 向けプロファイル](https://www.elgato.com/explorer/products/stream-deck/control-claude-with-stream-deck-for-faster-workflows/) | Stream Deck | Claude、Claude Code | — | 一部のプラグインは使用量を表示 | スラッシュコマンド（57 個）など | Stream Deck アプリ |

## 6. 取り入れたいアイデアの候補

| アイデア | 出どころ |
|---|---|
| パッドは意味を持たないキーだけを送り、PC 側で前面アプリに合わせて意味をつける | ClaudeMicro（F1〜F20） |
| 状態ごとに色を決める（例: 白 = 待機、青 = 考え中、緑 = 完了、黄 = 入力待ち、赤 = エラー） | Codex Micro、agentsd |
| 2 回押し（350 ミリ秒以内）でアプリを前に出す | Codex Micro |
| 承認・拒否はキー操作ではなく、hooks の応答で返す | agentsd（PermissionRequest） |
| 推論の強さは常駐アプリが今の段を覚え、1 段ずつ `/effort` を送る | OpenMicro（`thinking_depth` と `delta`） |
| 設定は layers・bindings・actions の形にする。設定が壊れていたら起動を止め、ファイルを上書きしない | OpenMicro |
| hooks が登録されているかを自分で点検する | streamdeck-claude |
| UI が変わってボタンが見つからないときは、勝手に動かず止まって知らせる | Claude-Dictate-Hotkey |
| 偽のエージェントを用意して、端から端までの自動テストをする | agentsd（testagent） |

## 7. まだわかっていないこと

次の Issue で調べます。

| 調べること | Issue |
|---|---|
| 似たツールの詳しい比較と、取り入れるものの判断 | [#2](https://github.com/fukuda-yuki/macropad-companion/issues/2) |
| Claude Desktop を外から操作する手段（入力欄、承認、音声、推論、hooks、UI Automation、Buddy） | [#3](https://github.com/fukuda-yuki/macropad-companion/issues/3) |
| GitHub Copilot App を外から操作する手段（ディープリンク、hooks、OpenTelemetry、UI Automation） | [#4](https://github.com/fukuda-yuki/macropad-companion/issues/4) |
| エージェントの状態の受け取り方と、パッドからの承認の返し方 | [#5](https://github.com/fukuda-yuki/macropad-companion/issues/5) |
| パッドと PC のあいだ（F13〜F24、どのパッドからの入力かの見分け、VIA の照明や OLED） | [#6](https://github.com/fukuda-yuki/macropad-companion/issues/6) |
| Windows で他のアプリを操作する手段（キー送信、IME、前面化、UI Automation） | [#7](https://github.com/fukuda-yuki/macropad-companion/issues/7) |
| 常駐アプリの技術スタック | [#8](https://github.com/fukuda-yuki/macropad-companion/issues/8) |
