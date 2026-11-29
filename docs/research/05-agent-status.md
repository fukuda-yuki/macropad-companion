# 05 エージェントの状態の受け取り方と承認の返し方

- Issue: [#5](https://github.com/fukuda-yuki/macropad-companion/issues/5)
- 調べた日: 2026-11-29
- 調べ方: Claude Code の hooks の公式リファレンスを全文読んだ（Markdown 版。v2.1.332 までの記載がある版）。GitHub Docs の Copilot の hooks と OpenTelemetry のページ、Microsoft Learn の Bluetooth のページを読んだ。Copilot のページは長く、一部は読めていない。読めていないところは「未確認」と書く
- PC ではまだ確かめていない。PC で確かめることは [6 章](#6-pc-で確かめること)にまとめた

## 結論

1. Claude Desktop の状態（考え中・許可待ち・完了・エラー）は、Claude Code の hooks で常駐アプリに届けられる。承認も hooks への返事で返せるので、別のアプリを見ていてもパッドのキーで許可・拒否できる見込み。画面の許可カードも同時に待つので、常駐アプリが止まっていても困らない（公式。PC での確認は #3）。
2. Copilot App はまだ決められない。App が読む hooks はリポジトリとプラグインのものとされ、承認を HTTP で返すには https が要る。OpenTelemetry は http の宛先に送らず、承認待ちも出ない。PC で hooks を確かめ（#4）、だめなら UI Automation で承認カードを見る。
3. Claude Desktop Buddy（BLE）は、PC だけでは使いにくい（Windows は Bluetooth の無線を 1 つしか使えない）。中継の機器が要るので、MVP では使わない。

## 1. Claude Code の hooks

出典はすべて [hooks の公式リファレンス](https://code.claude.com/docs/en/hooks)です。ほかの出典のときだけ書きます。

### 1.1 動く場所と、設定を書く場所

- hooks は、ターミナル、IDE の拡張、Desktop アプリ、クラウドのセッションで、同じイベントが起きる（公式）。Code タブで本当に動くかは PC で確かめる（#3）。
- Claude Desktop と VS Code の拡張は、Claude Code を Agent SDK の `canUseTool`（許可をアプリ側の画面で聞く仕組み）で動かしている（公式、Notification の節）。このため、許可の扱いがターミナルと少し違う（1.5）。
- 常駐アプリが書く場所は `%USERPROFILE%\.claude\settings.json`。すべてのプロジェクトに効く。プロジェクトの `.claude/settings.json` などの hooks とは足し合わされ、同じ hooks が 2 か所にあっても 1 回だけ動く（公式）。
- 設定ファイルを直接書き換えると、ふつうは自動で読み直される（公式）。開いているセッションにすぐ効くかは PC で確かめる。
- 一部の hooks だけを止める設定はない。止めるときは `disableAllHooks` で全部止まる（公式）。
- 次の設定があると、常駐アプリの hooks は動かない（公式）。会社の PC では効いているかもしれないので、PC で確かめる（6 章）。
  - 管理設定（会社が配る設定）の `allowManagedHooksOnly`: 会社が配った hooks しか動かない
  - どこかの設定の `allowedHttpHookUrls`: 一覧にない URL の HTTP の hooks は動かない
  - 対話のセッションでは、フォルダを信頼する確認に答えるまで、自分の設定の hooks も止められる。Desktop でこの確認がどう出るかは未確認

### 1.2 hooks の種類と、常駐アプリが止まっているときの動き

使う候補は 2 種類です。ほかに `mcp_tool`、`prompt`、`agent` がありますが、使いません。

| 種類 | 動き |
|---|---|
| `command` | イベントのたびにプログラムを起動し、JSON を標準入力で渡す |
| `http` | イベントの JSON を URL に POST する。返事の本文で答えを返す |

HTTP の hooks で失敗したときの動きは次のとおりです（公式）。ここでの「失敗」では、Claude はそのまま続けます。

| 起きたこと | 結果 |
|---|---|
| つながらない（常駐アプリが止まっている） | 失敗。Claude は続ける |
| 2xx で本文が空 | 成功。何も決めない |
| 2xx で本文が JSON | 読む。形が合わなければ失敗 |
| 2xx で本文が JSON ではない | 失敗 |
| 2xx 以外 | 失敗 |
| 時間切れ | 取り消し。何も決めない |

気をつけること:

- 失敗すると、PreToolUse などでは会話に「hook error」の表示が出る（公式。command の hooks の説明）。HTTP の hooks でも出るか、Desktop でどう見えるかは未確認。常駐アプリが止まっていると、ツールを使うたびに表示が出るおそれがある。
- 待ち時間の既定は、HTTP の hooks で 600 秒。UserPromptSubmit は 30 秒、SessionEnd は全体で 1.5 秒（公式）。常駐アプリが受け取ったまま固まると、その間 Claude も待たされる。UserPromptSubmit で固まるとセッション全体が止まる（公式）。
  - → 常駐アプリは PermissionRequest 以外にはすぐ空の返事をする。hooks の設定でも、PermissionRequest 以外の待ち時間を数秒にする。
- `onFailure: "block"` を付けると、失敗したときに動作を止める。PermissionRequest では拒否になる（公式）。常駐アプリが止まると Claude まで止まるので、付けない。
- Git Bash のない Windows では、shell 形式の `command` の hooks のうち PreToolUse・PermissionRequest などは、失敗するとツールの実行を止めることがある（公式）。HTTP の hooks にはこの話はない。
- SessionStart では `command` と `mcp_tool` しか使えない（公式）。HTTP にそろえるため、SessionStart は使わない。初めて見る session_id のイベントを、セッションの始まりとみなす。

### 1.3 届く情報

どのイベントにも届く項目です（公式）。

| 項目 | 中身 | 使い道 |
|---|---|---|
| `session_id` | セッションごとの番号 | セッションを分ける |
| `cwd` | 作業フォルダ | セッションの見分け（フォルダ名を出す） |
| `permission_mode` | 権限モード。`default`・`plan`・`acceptEdits`・`auto`・`dontAsk`・`bypassPermissions`。Manual は `default` で届く | 今のモードを知らせる |
| `effort` | `{"level": "high"}` のような推論の強さ。`low`〜`max` | 常駐アプリが覚えている段を合わせ直す（#12） |
| `agent_id`、`agent_type` | サブエージェントの中で起きたときに付く | サブエージェントの数を数える |
| `hook_event_name` | イベントの名前 | |

- `effort` は、PreToolUse・PostToolUse・Stop・SubagentStop など、ツールを使う流れのイベントに入る。モデルがその段に対応していなければ、実際に動いた段が入る。変えたばかりの段は、効き始める前に入ることがある（公式）。`/effort auto` のときに何が入るか、UserPromptSubmit に入るかは未確認。
- モデルは、SessionStart の `model`（ないこともある）と、モデルを変えたあとの PostModelSwitch の `from_model`・`to_model` でわかる（公式）。
- セッションの名前は、自分で名前を付けたときだけ `session_title` で届く。自動で付いた名前は届かない（公式）。
- イベントごとの項目は、次の判定表の「条件」の列にあるものを使う。プロンプトの文、ファイルの中身、応答の文も届くが、使わずに捨てる（[08](08-tech-stack.md) の約束）。

### 1.4 状態の判定表（案）

状態の名前は [GLOSSARY.md](../GLOSSARY.md) の仮のものです。名前と色は #13 で決めます。

| イベント | 条件 | 状態 | 補足 |
|---|---|---|---|
| UserPromptSubmit | | 考え中 | 自分で打ったときのほか、予約したタスク、バックグラウンドのサブエージェントの報告、ほかのセッションからのメッセージでも起きる（公式） |
| PreToolUse | `tool_name` が `AskUserQuestion` | 入力待ち | Claude がこちらに質問している |
| PreToolUse | `tool_name` が `ExitPlanMode` | 許可待ち（計画の承認） | |
| PreToolUse | それ以外 | 考え中 | |
| PermissionRequest | `tool_name` が `AskUserQuestion` | 入力待ち | 質問にも届くかは未確認 |
| PermissionRequest | それ以外 | 許可待ち | 許可を聞く直前に届く。何の許可かは `tool_name` と `tool_input` でわかる |
| PostToolUse、PostToolUseFailure | | 考え中 | 許可待ちと入力待ちを解く |
| Notification | `notification_type` が `permission_prompt` | 許可待ち | 許可を聞いて約 6 秒後に届く。PermissionRequest の取りこぼしに備える。サンドボックスのネットワークの許可は PermissionRequest が来ないので、これで知る（公式） |
| Notification | `elicitation_dialog`、`elicitation_url_dialog` | 入力待ち | MCP サーバーが入力フォームを出した（公式） |
| Notification | `idle_prompt` | 変えない | 応答が終わってから約 60 秒、何も打っていない（公式） |
| Stop | | 完了 | `background_tasks` が空でなければ「裏で作業中」を添えられる（公式） |
| StopFailure | `error` が `rate_limit`・`server_error`・`authentication_failed` など | エラー | 失敗の種類がわかる。通知の文面から推測しない（#2） |
| SessionEnd | `reason` | 終了（一覧から消す） | `/clear` と `/resume` のときも起きる（公式） |

気をつけること:

- **画面で止めたときは、Stop が届かない。** ユーザーが応答を止めると、Stop は起きない（公式）。パッドの停止キーで止めたときは、常駐アプリが自分で止めたことを知っているので、待機に戻せる。画面のボタンで止めたときは、次のイベントまで考え中のままに見える。見分け方は #3 で調べる（UI Automation で停止ボタンを見る、など）。
- **画面のカードで拒否したときに何が届くかは、はっきりしない。** PermissionDenied は届かない。これは auto モードが自分で拒否したときだけ起きる（公式）。このため、同じセッションで次のイベント（PreToolUse、Stop など）が来たら、許可待ちを解く。
- **完了から待機に戻す時機**（そのセッションを開いたら、一定の時間がたったら、など）は #13 で決める。
- サブエージェントの中で起きたイベントには `agent_id` が付く。公式の例では、`session_id` は親のセッションと同じ（公式）。状態は `session_id` ごとにまとめる。

### 1.5 承認を返す（PermissionRequest）

わかったこと（公式）:

- PermissionRequest は、許可を聞く直前に届く。Notification の `permission_prompt` は約 6 秒後に届く。Desktop では、それより前に誰かが答えれば `permission_prompt` は届かない。
- **Desktop では、画面の許可カードと hooks が同時に待ち、先に答えたほうが効く。** 原文: "the hooks run alongside your host, and whichever decides first applies"。Desktop は 1.1 の `canUseTool` で動いているので、これに当たる。
  - hooks が先に答えたときに画面のカードが消えるか、画面で先に答えたときに hooks の要求が切られるかは未確認（PC で確かめる）。
- 許可するときは、返事の本文を次の JSON にする。拒否は `"behavior": "deny"` にする。拒否には、Claude に理由を伝える `message` と、Claude を止める `interrupt: true` を付けられる。

  ```json
  {"hookSpecificOutput": {"hookEventName": "PermissionRequest", "decision": {"behavior": "allow"}}}
  ```

- 「常に許可」に当たるのは `updatedPermissions` でルールを足すこと。届いた `permission_suggestions` をそのまま返してもよい。ただし、画面の選択肢と同じとは限らない。
- 拒否のルールに当たるツールは、hooks では許可できない。
- `AskUserQuestion`（Claude からの質問）と `ExitPlanMode`（計画の承認）を許可するには、`updatedInput` で答えや元の入力を返す必要がある。許可だけを返しても足りない。
- hooks の待ち時間が切れると、何も決めないまま取り消される。

ここから考えたこと（推測）:

- 常駐アプリは、待ちきれなくなっても拒否しない。何も返さずに、画面のカードに任せる。#2 では agentsd にならって「時間切れは拒否」としたが、agentsd はターミナルが前提。Desktop ではカードが残るので、席を外していたときに勝手に拒否しないほうがよい。
- パッドの「許可」は、1 回だけの許可だけを返す。「常に許可」は返さない（#2 のとおり）。
- `AskUserQuestion` と `ExitPlanMode` は、パッドの許可キーの対象にしない。答えや計画の中身を確かめずに返すことになるため。状態を知らせるだけにする。

### 1.6 承認の 3 つの方法の比較

#9 で、承認（U5）を VIA に任せるか常駐アプリが受け持つかを決めるための材料です。→ #9 で、常駐アプリが hooks の返事で受け持つことにしました（D-022、D-019）。

| | hooks の返事（常駐アプリ） | VIA のキー（Ctrl+Enter など） | UI Automation でボタンを押す（常駐アプリ） |
|---|---|---|---|
| 別のアプリを見ているとき | 使える | 使えない。Claude が前に出ている必要がある | 前に出さずに押せる見込み（未確認、#3） |
| どのセッションの許可か | `session_id` でわかる | 前に出ているセッションだけ | 画面に出ているセッションだけ |
| 何の許可かを常駐アプリが知る | 知る（ツール名とコマンド） | 知らない | 知らない。08 の約束で、読むのはボタンの名前だけ |
| 「常に許可」を誤って押す危険 | ない。1 回だけの許可しか返さない | ある。主ボタンが Always allow という報告がある（[00 の 3.2](00-starting-point.md#32-載っていないもの問題になりそうなもの)） | ボタンを名前で選べばない |
| アプリの更新で壊れるか | 壊れにくい（公式の仕組み） | キーが変わると壊れる。古い版ではキーが逆だった報告がある | ボタンの名前や構造が変わると壊れる |
| 常駐アプリが止まっているとき | 画面のカードで答えればよい | 影響なし | 押せない |
| 準備 | hooks の設定を入れる | なし | なし |

おすすめ: 承認は常駐アプリが受け持ち、hooks の返事で返す。別のアプリを見ているときに承認するのは VIA ではできないので、D-009 の考え方（VIA でできないことだけをアプリが受け持つ）にも合う。VIA の Ctrl+Enter は、Claude が前に出ているときの予備として残してもよい（キーが正しいかは #3 で確かめる）。

## 2. GitHub Copilot（CLI と App）

### 2.1 hooks

わかったこと（[CLI の hooks リファレンス](https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-hooks-reference)、[hooks の説明](https://docs.github.com/en/copilot/concepts/customizations/hooks)。どちらも公式）:

- イベントは sessionStart、sessionEnd、userPromptSubmitted、preToolUse、postToolUse、postToolUseFailure、permissionRequest、notification、agentStop、subagentStart、subagentStop、errorOccurred、preCompact など。入力の項目名は `sessionId`・`cwd`・`toolName` のような書き方（一部は要約で読んだので未確認）。
- ユーザーの hooks は `%USERPROFILE%\.copilot\hooks\` のファイルと、`~/.copilot/settings.json` の中に書く。リポジトリの hooks は `.github/hooks/*.json`。ほかにプラグインと、会社のポリシーの hooks がある。
- **App で動くかは、ページによって書き方が違う。** 説明のページは「GitHub Copilot app は、リポジトリの hooks とプラグインの hooks に対応」と書く。CLI のリファレンスは「hooks に対応するのは Copilot CLI と cloud agent の 2 つ」と書く。ユーザーの hooks（`%USERPROFILE%\.copilot\hooks\`）が App で動くかは、どちらにも書かれていない（未確認）。
- **permissionRequest は、許可を聞くかどうかを決める前に起きる。** 原文: "Fires before the permission service runs (rules engine, session approvals, auto-allow/auto-deny, and user prompting)"。allow か deny を返すと、ふだんの流れを飛ばす。
- notification は、許可の確認、入力フォーム、エージェントの完了や待機、シェルの完了などで起きる。セッションを待たせない（"Fire-and-forget"）。種類の値の一覧と入力の項目は読めていない（未確認）。
- agentStop の `stopReason` は `"end_turn"`。sessionEnd の `reason` は `complete`・`error`・`abort`・`timeout`・`user_exit`。errorOccurred の入力は書かれていない。
- HTTP の hooks がある。項目は `url`、`headers`、`allowedEnvVars`、`timeoutSec`（既定 30 秒）。**preToolUse と permissionRequest の URL は https でなければならない。** `allowedEnvVars` も https が要る。command の hooks は、時間切れになると動作を止めずに続ける。

ここから考えたこと（推測）:

- permissionRequest は、自動で許可されるツールでも起きるように読める。常駐アプリが返事を待たせると、自動で許可されるはずのツールまで止まる。このため、Claude と同じように「返事を待たせて承認する」使い方はできない。
- 許可待ちは notification の許可の確認で知る。承認は App が前にあるときの Enter / Esc（実機、[00 の 4.2](00-starting-point.md#42-手元の-pc-で確かめたことv1502026-11-28)）か、UI Automation で押す。
- App がユーザーの hooks を読まないなら、プラグインとして hooks を配る道がある。App にプラグインをどう入れるかは #4 で調べる。リポジトリの hooks は、リポジトリごとにファイルを足すことになるので使わない。

状態の判定表（案、すべて未確認）:

| イベント | 状態 |
|---|---|
| userPromptSubmitted、preToolUse、postToolUse、postToolUseFailure | 考え中 |
| notification（許可の確認） | 許可待ち |
| notification（入力フォーム） | 入力待ち |
| agentStop | 完了 |
| errorOccurred | エラー |
| sessionEnd | 終了（`reason` が `error` ならエラー） |

### 2.2 OpenTelemetry

わかったこと（[OpenTelemetry のリファレンス](https://docs.github.com/en/copilot/reference/enterprise-administrators/opentelemetry-reference)、[App の OpenTelemetry のお知らせ](https://github.blog/changelog/2026-09-22-opentelemetry-in-the-github-copilot-app)。どちらも公式）:

- **http の宛先には送らない。** 原文: "If the `otlp-http` exporter resolves to an `http://` endpoint, including the default `http://localhost:4318`, export is disabled rather than sent in cleartext"。同じ PC の中でも、受けるには https の受け口と証明書が要る。
- App では、会社の管理設定（`managed-settings.json` の `telemetry`）で有効にする。環境変数の表は CLI・App・VS Code に共通の仕組みのものとされるが、App が環境変数をどう読むかは書かれていない（未確認）。
- 許可待ちや入力待ちを表すデータは見当たらない（一覧はすべてではない、と書いてある）。推論の強さの項目もない。どのくらいの間隔で送るかも書かれていない。
- [local-agent-monitor](https://github.com/fukuda-yuki/local-agent-monitor) は、VS Code の Copilot Chat から `http://127.0.0.1:4320` で受けている（README）。上の決まりと合わないので、VS Code の拡張は別の仕組みで送っているのかもしれない（推測）。

→ OpenTelemetry は状態の手段にしない。会社の管理設定を変える必要があり、許可待ちもわからないため。

### 2.3 hooks が使えないときの代わり

- UI Automation で、App の承認カードや応答中の表示を見つける（#4、#7）。
- 承認は、App が前にあれば Enter / Esc で足りる（実機）。D-009 に合わせて VIA に任せるか、UI Automation で押すかは、#4 のあとで決める。

## 3. Claude Desktop Buddy（BLE）

Buddy では、Claude Desktop が BLE の機器を探してつなぎ、状態のまとめを送ります。機器からは 1 回だけの許可か拒否を返せます（[00 の 3.6](00-starting-point.md#36-claude-desktop-buddyble)）。

PC 自身が機器の役を兼ねられるか:

- Windows は Bluetooth の無線を 1 つしか扱えない。原文: "The Bluetooth stack in Windows supports only one Bluetooth radio"（公式、[Bluetooth FAQ](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-faq)）。
- PC が機器の役（BLE のペリフェラル）をできるかは、Bluetooth の部品しだい。アプリから `IsPeripheralRoleSupported` で確かめられる（公式、[API](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothadapter.isperipheralrolesupported)、[開発者向け FAQ](https://learn.microsoft.com/en-us/windows/uwp/devices-sensors/bluetooth-dev-faq)）。
- デスクトップのアプリからも、これらの Bluetooth の API は使える。原文: "Yes, all these APIs should work"（公式、開発者向け FAQ）。
- 同じ PC の中で、Desktop（探す側）が自分の広告（機器の役）につなげるかは書かれていない（未確認）。BLE のつながりは 2 つの無線のあいだのものなので、1 つの無線では自分自身につなげないと考える（推測）。USB の Bluetooth の部品を足しても、Windows は 1 つしか使えない。

→ PC だけでは難しい（推測）。使うなら、ESP32 などの小さな機器を Buddy として Desktop とつなぎ、USB で常駐アプリに中継する。新しい機器とそのプログラムが要り、開発者モードも要る。hooks のほうが細かい情報（セッションごとの状態、何の許可か、推論の強さ）を受けられるので、MVP では使わない。hooks が Code タブで動かなかったときの予備として残す。

## 4. 受け口の形と守り方

### 4.1 方式の比較

| 方式 | 承認を返せるか | 速さ | 常駐アプリが止まっているとき | 守り | 手間 |
|---|---|---|---|---|---|
| **HTTP の hooks → 127.0.0.1 の受け口**（おすすめ） | 返せる | 速い。プログラムを起動しない | つながらずに失敗し、Claude は続ける（公式） | トークンで確かめる（4.2） | hooks の設定を入れるだけ |
| command の hooks → 小さな exe → 名前付きパイプ | 返せる。exe が返事を待って JSON を出す | 遅め。イベントのたびに exe を起動する | exe がすぐ終われば続く。ただし 1.2 の Git Bash の注意がある | パイプは自分のユーザーだけに絞れる | exe をもう 1 つ配る。ウイルス対策ソフトの確認も 2 つ |
| command の hooks → ファイルに追記 → 常駐アプリが見張る | 返せない | 遅め | 影響しない | ファイルの権限 | 簡単だが、承認に使えない |

- HTTP にする。08 で決めたとおり、受け口は `TcpListener` で `127.0.0.1` だけを待つ。
- hooks の URL は `localhost` ではなく `127.0.0.1` で書く。`localhost` だと IPv6 の `::1` に向かうことがあり、`127.0.0.1` だけで待つ常駐アプリにつながらないおそれがある（推測）。

### 4.2 守り方

まず、守れる範囲を決めます。同じ Windows のユーザーで動くプログラムは、`settings.json` を直接書き換えられます。これはこの仕組みでは防げないので、信頼する前提にします（推測）。守るのは、ブラウザで開いたページや、関係のないアプリからの偽の送信です。

- 待ち受けは `127.0.0.1` だけ。ほかの PC からは届かない（D-008）。
- **トークン**: hooks の設定の `headers` に、常駐アプリだけが知る値を入れる。常駐アプリは、値が合わない要求を捨てる。
  - トークンは hooks を入れるときに作り、常駐アプリの設定フォルダに保存する。起動ごとには変えない。起動ごとに変えると、そのたびに `settings.json` を書き換えることになり、開いているセッションにいつ効くかもわからないため。08 の「起動ごとに作るトークン」はこのように変える。
- 次の要求も捨てる。ブラウザのページから同じ PC の受け口を狙うやり方（DNS rebinding など）への備え（推測）。
  - `Host` が `127.0.0.1:<ポート>` でない
  - `Content-Type` が `application/json` でない
- 許可の返事は、Claude Code から届いた PermissionRequest の要求への返事としてだけ出す。外から常駐アプリに許可させる口は作らない。偽の要求が届いても、表示がずれるだけで、許可は通らない。
- 届いた中身は保存しない（08 の約束）。承認の画面に出すのは、ツール名とコマンドの先頭だけにする。
- ポートは固定にする。起動したときにほかのプログラムが使っていたら、知らせて止まる。

### 4.3 hooks の設定の入れ方

- `%USERPROFILE%\.claude\settings.json` の `hooks` に足す。ほかのツールの hooks は残し、外すときは自分の分だけを消す。自分の分は URL のパス（`/macropad-companion/`）で見分ける（#2 のとおり）。
- 書くときは、一時ファイルに書いてから置き換える。`settings.json` が壊れていたら、触らずに知らせる（#2 のとおり）。
- 入っているかは、ターミナルの Claude Code なら `/hooks` で見られる（公式）。Desktop で使えるかは未確認。
- MVP で入れるイベントは、1.4 の表にある UserPromptSubmit、PreToolUse、PermissionRequest、PostToolUse、PostToolUseFailure、Notification、Stop、StopFailure、SessionEnd の 9 つ。

設定の例です。ほかのイベントも UserPromptSubmit と同じ形で、待ち時間は数秒にします。数字は仮です。

```json
{
  "hooks": {
    "UserPromptSubmit": [
      {
        "hooks": [
          {
            "type": "http",
            "url": "http://127.0.0.1:<ポート>/macropad-companion/v1/UserPromptSubmit",
            "timeout": 3,
            "headers": { "X-Macropad-Companion-Token": "<トークン>" }
          }
        ]
      }
    ],
    "PermissionRequest": [
      {
        "hooks": [
          {
            "type": "http",
            "url": "http://127.0.0.1:<ポート>/macropad-companion/v1/PermissionRequest",
            "timeout": 600,
            "headers": { "X-Macropad-Companion-Token": "<トークン>" }
          }
        ]
      }
    ]
  }
}
```

## 5. 複数のセッションの見分け方

- `session_id` で分ける（Copilot は `sessionId`）。
- 画面に出す名前は、作業フォルダ（`cwd`）の最後のフォルダ名。自分で名前を付けたセッションは `session_title` を使う。
- 許可待ちのセッションへパッドから移る（#9 の U9）には、hooks のセッションと Desktop の画面のセッションを結びつける必要がある。hooks だけではわからないので、#3 で UI Automation を調べる。
- Copilot App はセッションごとに worktree（作業用のフォルダ）を作るので、`cwd` で見分けやすい見込み（推測、[00 の 4.1](00-starting-point.md#41-公式の情報)）。

## 6. PC で確かめること

試しの hooks を `settings.json` に一時的に足す必要があります。PC の設定を変えるので、やる前に所有者に確かめます。

Claude Desktop（#3）

1. Code タブのセッションで、HTTP の hooks がどのイベントで届くか。入っている Claude Code の版
2. PermissionRequest に許可を返したとき、画面の許可カードが消えて先に進むか。画面で先に答えたとき、hooks の要求が切られるか
3. 常駐アプリが止まっているときに、会話に「hook error」が出るか。出るなら、どのくらい目立つか
4. 推論の強さを変えたあと、`effort` に新しい段が入るか。`/effort auto` のとき何が入るか（#12）
5. 画面の停止ボタンで止めたとき、画面のカードで拒否したときに、どのイベントが届くか
6. `AskUserQuestion` と `ExitPlanMode` のときに、PermissionRequest が届くか
7. `settings.json` を書き換えたあと、開いているセッションにすぐ効くか

Copilot App（#4）

1. `%USERPROFILE%\.copilot\hooks\` の hooks が、App のセッションで動くか。動かなければ、プラグインの hooks を試す
2. permissionRequest が、自動で許可されるツールでも届くか
3. notification の種類の実際の値
4. hooks がだめなとき、UI Automation で承認カードを見つけられるか

会社の管理設定（#14）

1. 次のどれかに Claude Code の管理設定があるか（公式、[管理設定](https://code.claude.com/docs/en/managed-settings)）。あれば、`allowManagedHooksOnly` と `allowedHttpHookUrls` を見る
   - `C:\Program Files\ClaudeCode\managed-settings.json`
   - レジストリの `HKLM\SOFTWARE\Policies\ClaudeCode` と `HKCU\SOFTWARE\Policies\ClaudeCode` の `Settings`
   - claude.ai の組織の設定（サインインしている組織が配るもの）

## 7. 決めたこと、決まっていないこと

決めたこと（[DECISIONS.md](../DECISIONS.md) の D-010、D-011）:

- Claude の状態と承認は、HTTP の hooks で受ける。URL は `http://127.0.0.1:<ポート>/...`。トークンは hooks を入れるときに作り、起動ごとには変えない
- 承認は PermissionRequest への返事で返す。返すのは 1 回だけの許可と拒否だけ。待ちきれなくなっても拒否しない

決まっていないこと:

| こと | 決まる条件 |
|---|---|
| 承認（U5）を MVP に入れるか | 所有者が決める（#9）。おすすめは入れること（1.6） |
| Copilot App の状態の受け方 | PC で hooks を確かめたあと（#4） |
| 状態の名前と色、完了から待機に戻す時機、パッドの許可キーがどのセッションに効くか、許可の前に何を見せるか | #13 |
| 常駐アプリが止まっているときの「hook error」の表示をどう扱うか | PC で確かめたあと（#13、#14） |

## 8. ほかの Issue に回すこと

- #3: 6 章の Claude Desktop の確認。画面で止めたことの見分け方。hooks のセッションと画面のセッションの結びつけ方
- #4: 6 章の Copilot App の確認。プラグインの入れ方
- #12: `effort` で段を合わせ直す仕組み
- #13: 1.4 の表をもとに状態の名前と色を決める。承認の前に見せるもの。時間切れの扱い
- #14: 会社の管理設定の確認。ポートが使われていたときの動き
- #15: hooks を入れる・外す手順

## 出典

| 資料 | URL |
|---|---|
| Claude Code hooks リファレンス | https://code.claude.com/docs/en/hooks |
| Claude Code 設定のリファレンス（`allowedHttpHookUrls`、`allowManagedHooksOnly`） | https://code.claude.com/docs/en/settings-reference |
| Claude Code 管理設定 | https://code.claude.com/docs/en/managed-settings |
| Copilot CLI hooks リファレンス | https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-hooks-reference |
| Copilot hooks の説明 | https://docs.github.com/en/copilot/concepts/customizations/hooks |
| Copilot OpenTelemetry リファレンス | https://docs.github.com/en/copilot/reference/enterprise-administrators/opentelemetry-reference |
| Copilot App の OpenTelemetry（お知らせ） | https://github.blog/changelog/2026-09-22-opentelemetry-in-the-github-copilot-app |
| Windows の Bluetooth FAQ | https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-faq |
| Windows の Bluetooth 開発者向け FAQ | https://learn.microsoft.com/en-us/windows/uwp/devices-sensors/bluetooth-dev-faq |
| `IsPeripheralRoleSupported` | https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothadapter.isperipheralrolesupported |
| Windows の GATT サーバー | https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/gatt-server |
| Claude Desktop Buddy | https://github.com/anthropics/claude-desktop-buddy |
