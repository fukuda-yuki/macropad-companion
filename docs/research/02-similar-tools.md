# 02 似たツールの比較

- Issue: [#2](https://github.com/fukuda-yuki/macropad-companion/issues/2)
- 調べた日: 2026-11-29
- 調べ方: 各ツールの README、公式ドキュメント、ソースコード（OpenMicro と agentsd は GitHub の生ファイルを読んだ）

## 結論

1. Windows でそのまま使える「AI エージェント用のパッド連携」は見つからなかった。agentsd・OpenMicro・ClaudeMicro は macOS 向けで、Windows で動く streamdeck-claude は状態を表示するだけ。
2. 仕組みは借りられる。とくに「パッドは F キーだけを送り PC 側で意味をつける」（ClaudeMicro）、「承認は hooks への応答で返す」（agentsd）、「今の段を覚えて `/effort` を送る」（OpenMicro）、「UI Automation でボタンを名前で押す」（Claude-Dictate-Hotkey）の 4 つ。
3. 汎用のキー割り当てツールは、前面アプリごとの割り当てはできるが、状態を持つこととエージェントの状態を受け取ることができない。自作の常駐アプリで、これらのよいところを 1 つにまとめる。

## 1. AI エージェント向けのツール

| | Codex Micro | OpenMicro | ClaudeMicro | Claude Desktop Buddy | agentsd | streamdeck-claude | Claude-Dictate-Hotkey |
|---|---|---|---|---|---|---|---|
| 形 | 専用の機器 | ゲームパッド | Codex Micro を流用 | ESP32 などの BLE 機器 | Stream Deck | Stream Deck | キーボードのホットキー |
| 対象 | ChatGPT デスクトップの Codex | Claude Code CLI、Codex CLI、Codex アプリ | Claude Code、Cowork | Claude Desktop | Claude Code | Claude Code CLI | Claude Desktop |
| OS | macOS（Windows の報告あり） | macOS 優先 | macOS | macOS、Windows | macOS のみ | macOS、Windows | Windows |
| 入力の受け取り | アプリが直接 | ゲームパッドの HID レポートを直接読む | パッドは F1〜F20 を送り、Hammerspoon が受ける | BLE | Stream Deck の SDK | Stream Deck の SDK | ホットキー |
| 状態の受け取り | アプリ自身が持つ | command の hooks（curl で localhost に POST） | 記事に記載なし | Desktop から BLE で届く | HTTP の hooks | hooks | なし |
| 操作の送り方 | アプリが直接 | CLI を PTY で包んで文字を流し込む | Hammerspoon がキーを送る | BLE で許可・拒否を返す | hooks への応答で許可・拒否、停止は Ctrl+C | 作業フォルダのコピー、ターミナルのタブを前へ | UI Automation でボタンを押す |
| 推論の強さ | ダイヤル | 今の段を覚えて `/effort` を送る | Cowork は文言を足すだけ | できない | なし | なし | なし |
| 設定 | アプリの設定画面 | `~/.openmicro/config.json` | Lua（Hammerspoon） | ファームウェア | 環境変数だけ | なし | 設定画面（ini ファイル） |
| ライセンス | 製品 | MIT | MIT | 記載を確かめていない | MIT | MIT（キャラクター画像は AGPL-3.0） | MIT |

### 1.1 OpenMicro（ソースコードで確かめたこと）

- **設定**: `~/.openmicro/config.json`。ファイルがなければ既定値で作る。JSON が壊れているか、スキーマ（zod）に合わないときは起動を止め、ファイルには触らない。保存は一時ファイルを書いてから置き換える。
- **形**: `layers`（6 枚ちょうど）と `workflows`（名前と文面の組）。各レイヤーは `name`、`color`（`r`・`g`・`b`）、`bindings`（操作部の ID からアクションへの対応）。
- **アクション**: `accept`、`reject`、`push_to_talk`、`new_chat`、`thinking_depth`（`delta` が +1 か −1）、`workflow`（`presetId`）、`prompt`（`text`）、`focus_session`（`index`）、`layer`（`index`）、`herdr_space`、`keys`（`bytes`）。種類ごとに必要な項目が決まっている。
- **hooks**: `~/.claude/settings.json` に command の hooks を入れる。中身は `curl -s --max-time 1 -X POST http://127.0.0.1:48762/om-hook/<イベント名>` で、待ちは 1 秒まで。ほかのツールの hooks は残し、書き込みは一時ファイルからの置き換え。対象のイベントは SessionStart、UserPromptSubmit、Stop、Notification、PreToolUse（`AskUserQuestion` のときだけ）、PostToolUse、SessionEnd。
- **状態の決め方**: SessionStart で待機、UserPromptSubmit と PostToolUse で実行中、Stop で完了（8 秒たつと待機に戻る）、Notification は文面に error・failed・denied があればエラー、なければ待ち。PreToolUse（質問）で待ち。SessionEnd で消す。セッションは session_id で分ける。
- **推論の強さ**: 段の並びは `low`・`medium`・`high`・`xhigh`・`max`。今の段をセッションごとに覚え（最初は `high`）、`/effort <段>` と Enter を打つ。端では同じ段をもう一度打つ。Claude の本当の段は読まないので、手で `/effort` を変えるとずれる。速く回したときの間引きはない。

出典: [src/layers.ts](https://raw.githubusercontent.com/stephenleo/OpenMicro/main/src/layers.ts)、[src/hooks-install.ts](https://raw.githubusercontent.com/stephenleo/OpenMicro/main/src/hooks-install.ts)、[src/harness/claude.ts](https://raw.githubusercontent.com/stephenleo/OpenMicro/main/src/harness/claude.ts)、[src/state.ts](https://raw.githubusercontent.com/stephenleo/OpenMicro/main/src/state.ts)、[src/cli.ts](https://raw.githubusercontent.com/stephenleo/OpenMicro/main/src/cli.ts)

### 1.2 agentsd（ソースコードで確かめたこと）

- **hooks**: `~/.claude/settings.json` に HTTP の hooks を入れる。各イベントに `{ "type": "http", "url": "http://127.0.0.1:9200/hooks/<イベント名>", "timeout": … }`。待ちは PermissionRequest だけ 120 秒、ほかは 5 秒。すでに入っていれば足さず、外すときは自分の分だけを消す。
- **承認**: PermissionRequest の要求への応答をすぐには返さず、ボタンが押されたら返す。許可は `{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}`、拒否は `behavior` を `"deny"` にして `message` を付ける。120 秒たつと「Timed out」で拒否する。
- **常に許可**: 許可の応答に `updatedPermissions` を付け、そのセッションの間だけ、そのツールを許可するルール（`"type":"addRules"`、`"destination":"session"`）を足す。
- **状態**: DISCONNECTED、IDLE、PROCESSING、AWAITING_PERMISSION、AWAITING_ELICITATION の 5 つ。SessionStart で IDLE、UserPromptSubmit と PreToolUse で PROCESSING、PermissionRequest で AWAITING_PERMISSION、Stop で IDLE、SessionEnd で DISCONNECTED。失敗は PostToolUseFailure と StopFailure で記録する。60 秒動きのない待機中のセッションは消す。
- **テスト**: Claude Code の偽物（testagent）を使って、端から端まで自動で確かめている。

出典: [scripts/hooks.mjs](https://raw.githubusercontent.com/paultyng/agentsd/main/scripts/hooks.mjs)、[src/hook-server.ts](https://raw.githubusercontent.com/paultyng/agentsd/main/src/hook-server.ts)、[README](https://raw.githubusercontent.com/paultyng/agentsd/main/README.md)

### 1.3 そのほか

- **Codex Micro**: キーの色で状態を出す（白 = 待機、青 = 考え中、緑 = 完了で未読あり、琥珀 = 入力待ち、赤 = エラー）。キーを 350 ミリ秒以内に 2 回押すと ChatGPT を前に出す。ほかのアプリ用のレイヤーは Work Louder Input で作る。[公式](https://learn.chatgpt.com/docs/features/codex-micro)
- **ClaudeMicro**: パッドの割り当ては F1〜F20 だけにして、意味づけはすべて Mac 側。macOS では F21 以上が使えなかった。状態は画面の隅に出している。Hammerspoon が動いていないことに気づけず困った、という話もある。[記事](https://note.com/zephel01/n/nd6b67d2d24fb)
- **Claude Desktop Buddy**: Desktop が状態のまとめを 10 秒ごとと変化したときに送り、デバイスは `once` か `deny` を返せる。開発者モードが必要で、公式サポート外。[README](https://github.com/anthropics/claude-desktop-buddy)
- **streamdeck-claude**: 状態を細かく分けている（作業中、サブエージェント、待機、承認待ち、計画の承認待ち、圧縮中、制限中、エラー、完了）。hooks が入っているかを点検するキーがあり、入っていなければ警告を出す。長押しで固まった状態を戻せる。[README](https://github.com/JulienCr/streamdeck-claude)
- **Claude-Dictate-Hotkey**: UI Automation で Claude Desktop の Dictate ボタンを名前で探して押す。画面の座標はクリックしない。ボタンが見つからないときは音を鳴らして止まる。英語の UI が前提。Ctrl+Space は中国語や日本語の IME の切り替えとぶつかることがある、と書いてある。署名がないので、ウイルス対策ソフトや SmartScreen の警告が出やすい。[README](https://github.com/AweGuider/Claude-Dictate-Hotkey)
- **doio-kb16-codex-micro**: KB16-01 rev2 用の、QMK をもとにした改造ファームウェア。VIA での割り当てを残したまま、作業の状態のランプと OLED の表示を足している。PC の側の作りは未確認（[06 の 4.2](06-pad-and-pc.md#42-kb16-での公開例)）。[リリースのページ](https://github.com/Shinku-Chen/doio-kb16-codex-micro/releases/tag/v0.7.1-qmk)

## 2. 汎用のキー割り当てツール

| | PowerToys Keyboard Manager | AutoHotkey v2 | kanata | komokana | Stream Deck の Smart Profiles |
|---|---|---|---|---|---|
| 前面アプリごとの割り当て | できる（プロセス名で指定） | できる（`#HotIf` でウィンドウの条件を書く） | 単体ではできない | できる（kanata のレイヤーを切り替える） | できる（前面のアプリでプロファイルが変わる） |
| できるアクション | キーの置き換え、文字の入力、アプリの起動、URI を開く | ほぼ何でも（スクリプト） | レイヤー、タップと長押し、マクロ、Unicode の入力。プログラムの起動はビルドの設定しだい | レイヤーの切り替えだけ | Stream Deck のアクション |
| 状態を持つ | できない | できる（スクリプトの変数） | レイヤーのみ | 今のレイヤー名をファイルに書ける | できない |
| 外からの合図を受ける | できない | 自分で書けばできる | TCP サーバーでレイヤーを変えられる | komorebi（タイル型のウィンドウマネージャー）の通知を受ける | プラグインしだい |
| F13〜F24 | 割り当てられると明記 | 使える | 記載なし | — | — |
| どのキーボードからかの区別 | できない | 単体ではできない | 記載なし | — | — |
| 設定 | 設定画面 | スクリプト | Lisp に似た `.kbd` ファイル。書き換えるとすぐ反映 | YAML | Stream Deck アプリ |
| 注意 | 管理者として動くウィンドウには効かない | 条件の判定が重いと、キーが遅れたり届かなくなったりする | Windows ではドライバー（Interception）を使う形もある | komorebi と kanata が必要。ライセンスで再配布と商用が禁止 | Stream Deck のウィンドウを開いている間は切り替わらない |
| ライセンス | 確かめていない | 確かめていない | LGPL-3.0 | PolyForm Strict を元にしたもの | 製品 |

出典: [PowerToys Keyboard Manager](https://learn.microsoft.com/windows/powertoys/keyboard-manager)、[AutoHotkey v2 の #HotIf](https://ahkscript.github.io/ja/docs/v2/lib/_HotIf.htm)、[kanata の README](https://raw.githubusercontent.com/jtroo/kanata/main/README.md)、[komokana](https://github.com/LGUG2Z/komokana)、[Smart Profiles](https://help.elgato.com/hc/en-us/articles/360053419071)

## 3. 取り入れるもの

| アイデア | 出どころ | 使う Issue |
|---|---|---|
| パッドは意味を持たないキー（F13〜F24 など）だけを送り、意味づけは PC 側で前面アプリに合わせて行う | ClaudeMicro | #6、#10、#11 |
| 前面アプリの判定はプロセス名を基本にし、必要ならタイトルの条件を足す。→ #11 で、MVP はプロセス名だけで判定し、タイトルの条件は足さないことにした（[要件 03 の 2.1](../requirements/03-profile-switching.md#21-条件)） | PowerToys、komokana | #11 |
| 設定は「レイヤー（プロファイル）・割り当て・アクション」の形にし、アクションは種類ごとに必要な項目を決める。スキーマで検証する | OpenMicro | #10 |
| 設定が壊れていたら、ファイルを上書きせずに知らせる。保存は一時ファイルからの置き換え | OpenMicro | #10、#14 |
| 書き換えたらすぐ反映する | kanata | #10 |
| 推論の強さは常駐アプリが今の段を覚えて、1 段ずつ送る。ただし、速く回したときの間引きと、実際の段とのずれの直し方を足す（OpenMicro にはない）。→ #12 で、手が止まってから 1 回だけ変え、hooks とアプリの画面で読み直すことにした（[要件 04](../requirements/04-effort-stepping.md)） | OpenMicro | #12 |
| 状態は hooks で受け、session_id でセッションを分ける | OpenMicro、agentsd | #5、#13 |
| 失敗は StopFailure と PostToolUseFailure で知る（通知の文面から推測しない） | agentsd | #5、#13 |
| 承認は hooks への応答で返す。時間切れは拒否。「常に許可」は既定では割り当てない。→ #5 で「時間切れでも拒否しない」に変えた（D-011、[05 の 1.5](05-agent-status.md#15-承認を返すpermissionrequest)） | agentsd | #5、#13 |
| hooks を入れるときは、ほかのツールの設定を残し、外すときは自分の分だけを消す。→ #15 で入れ方と外し方を決めた（[要件 07 の 4.3](../requirements/07-build-and-release.md#43-hooks-を入れる外す)） | OpenMicro、agentsd | #5、#15 |
| hooks が入っているか、常駐アプリが動いているかを点検して、だめなら知らせる | streamdeck-claude、ClaudeMicro の失敗談 | #13、#14 |
| 状態ごとに色を決める（白・青・緑・黄・赤）。→ #13 で、考え中は青、許可待ちと入力待ちは黄、完了は緑、エラーは赤にし、待機ではパッドを元の照明に戻すことにした（[要件 05 の 2.1](../requirements/05-status-and-approval.md#21-状態の種類と色)） | Codex Micro、agentsd | #13 |
| 2 回押しや長押しは常駐アプリの側で判定する | Codex Micro | #6、#10 |
| UI Automation では、ボタンを名前で探して押す。見つからなければ勝手に動かず、止まって知らせる | Claude-Dictate-Hotkey | #3、#7、#14 |
| 偽のエージェントで、端から端まで自動でテストする。→ #15 で、偽のエージェントと偽の対象アプリを GitHub Actions の Windows で動かすことにした。画面の要るテストが動くかは M2 で確かめる（[要件 07 の 5 章](../requirements/07-build-and-release.md#5-自動で確かめる範囲)） | agentsd | #15 |

## 4. 取り入れないもの

| もの | 理由 |
|---|---|
| CLI を PTY で包んで文字を流し込む（OpenMicro） | 対象は Claude Desktop と Copilot App で、CLI ではない |
| ゲームパッドの HID レポートを読む（OpenMicro） | KB16 はキーボードとしてキーを送る機器 |
| 通知の文面からエラーを推測する（OpenMicro） | 当て推量で外れる。失敗のイベントを使う |
| komokana | komorebi が必要で、ライセンスが再配布を禁じている |
| kanata を土台にする | パッドの割り当ては VIA で足りている。状態や hooks を扱うには、結局まわりを自分で作ることになる |
| Stream Deck と Codex Micro の機器 | 新しい機器が要る。KB16 を使う前提 |

## 5. 既存のツールで代わりになる部分

- PowerToys Keyboard Manager は、F13〜F24 を前面アプリごとに決まったキーや文字に置き換えることはできる。ただし、状態（推論の段）、入力欄へのフォーカス、エージェントの状態の受け取りはできない。PC に入っていないので、入れる手間も同じようにかかる。
- AutoHotkey v2 は何でも書けるが、設定がスクリプトになるので、「設定ファイルだけで変えられる」という目標（README のゴール 5）と合わない。試作の道具としては使える（#8 で検討）。
- このため、代わりにできる部分は小さく、常駐アプリを作る判断（D-003）は変わらない。

## 6. ほかの Issue に回すこと

- PermissionRequest の hooks が応答を待っている間、Claude Desktop の画面の許可カードはどうなるか（両方から答えられるか）。常駐アプリが止まっているときに、hooks の待ち時間のぶん Claude が待たされないか → #5
- Code タブのセッションで hooks が動くか。公式の hooks リファレンスには「Desktop アプリでも同じように動く」とあるので、手元の PC で確かめる → #3、#5
- Claude Desktop Buddy の BLE を PC 自身が兼ねられるか → #5
- PowerToys、AutoHotkey、Stream Deck のライセンスは確かめていない（取り入れないので、この Issue では追わない）
