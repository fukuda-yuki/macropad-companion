# 02 設定ファイルとカスタマイズの仕組み

> 使う人向けの、今のアプリの書き方は [docs/config.md](../config.md) にあります。この文書は作る前の計画で、今のアプリと違うところがあります（#99）。

- Issue: [#10](https://github.com/fukuda-yuki/macropad-companion/issues/10)
- 書いた日: 2026-11-29
- 状態: 決定（D-012。MVP の範囲は D-022、設定画面は D-023、置き場所は D-024）
- 前提: D-018（.NET 10 の exe 1 つ。D-007 を置き換えた。プルリクエスト #28）、D-008（誤検知を避ける約束）、D-009（VIA にできることは VIA に任せる）、[#9 の所有者のコメント](https://github.com/fukuda-yuki/macropad-companion/issues/9)（設定は常駐アプリが受け持つ操作だけにする）、[調査 02 の 3 章](../research/02-similar-tools.md#3-取り入れるもの)（取り入れるもの）。[#5 の調査](../research/05-agent-status.md)も使う。[#6 の調査](../research/06-pad-and-pc.md)、[#7 の調査](../research/07-windows-automation.md)も使う

## 結論

1. 設定は、コメントを書ける JSON（JSONC）の 1 つのファイルにする。置き場所は `%APPDATA%\macropad-companion\config.jsonc`。保存したらすぐ反映し、壊れていたら前の設定のまま動いて、どこが悪いかを知らせる。
2. 中身は「パッド」「共通の割り当て」「プロファイル」「状態の表示」「細かい設定」の 5 つ。割り当ては「入力」と「アクション」の組で書き、プロファイル（前面のアプリごとのまとまり）には、共通の分との違いだけを書く。
3. 常駐アプリの設定画面は、決まり文句の文面だけを変える小さなものにする（D-023）。画面で変えた分は別のファイル（`app-settings.json`）に入れ、手で書く `config.jsonc` は書き換えない。プラグインは作らない。タスクトレイのメニューから、設定を開く・読み直す・フォルダを開く・直近の入力を見る、ができるようにする。

## 1. 設定に書くもの

- #9 の所有者のコメントのとおり、常駐アプリが受け持つ操作だけを書く。VIA のキー（Esc、Enter、音量、文字のマクロなど）は書かない。
- MVP で書けないといけないもの（[要件 01](01-use-cases.md) の MVP、D-022）:
  - U1 と U2: アプリを前に出すキーと、前面のアプリに合わせたプロファイルの切り替え
  - U3: ノブで推論の強さを 1 段ずつ変える
  - U4: 1 キーで入力欄へ移る
  - U5: 承認
  - U8: 状態を知る（タスクトレイ、Windows の通知、パッドの照明）
  - U9: 待っているセッションのアプリを前に出す
  - U12: 1 つのキーで 1 つの決まり文句を入れる（文面は設定画面で変える。10 章、D-039）
  - U6（Should）: Claude の音声入力を始める、止める
- 7 章のサンプルで、これらがすべて書けることを確かめた。

## 2. ファイルの形式

| 形式 | コメント | .NET 10 で読む | エディタの補完と検証 | 判断 |
|---|---|---|---|---|
| コメント付きの JSON（JSONC） | 書ける | 標準の部品（`System.Text.Json`）で読める。コメントと最後のカンマを読み飛ばす設定がある | VS Code が JSON Schema で補完・検証する | **採用** |
| ふつうの JSON | 書けない | 標準の部品（`System.Text.Json`）で読める | 同上 | コメントが書けないので使わない |
| YAML | 書ける | 外部のライブラリが要る（08 で使わないことにしている） | 拡張機能が要る | 使わない |
| TOML | 書ける | 同上 | 拡張機能が要る | 使わない |
| XML | 書ける | 標準で読めて、標準で検証もできる | 拡張機能が要る。手で書くには長すぎる | 使わない |

- JSONC は、.NET に入っている `System.Text.Json` で読む。コメント（`//` と `/* */`）を読み飛ばし、最後の要素のあとのカンマを許す設定にする（公式、[コメントと最後のカンマ](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/invalid-json)、[08](../research/08-tech-stack.md)）。外部のライブラリは要らない。
- 8 章の「何行目の何が悪いか」は、次のように出せる（実機、クラウドの Linux で試した）。書き方の誤り（カッコの閉じ忘れなど）は、`System.Text.Json` が何行目かを教える。知らない項目のような中身の誤りは、読みながら項目ごとの行を覚えておいて出す。
- VS Code は、ファイルの中の `$schema` でスキーマ（ファイルの形の定義）を知り、入力の候補、説明の表示、誤りの赤い波線を出す（公式、[Editing JSON with Visual Studio Code](https://code.visualstudio.com/docs/languages/json)）。
- VS Code の「コメント付きの JSON」の扱いは、設定ファイル（`settings.json` など）に使われる、とある（公式、同）。拡張子 `.jsonc` のファイルが自動でこの扱いになるかは、書かれていない（未確認）。M2 で確かめ、だめなら `files.associations` の設定で結び付ける方法を書く。

## 3. 置き場所とファイルの分け方

| ファイル | 中身 | 書く人 |
|---|---|---|
| `%APPDATA%\macropad-companion\config.jsonc` | 設定 | 所有者（または頼まれたエージェント） |
| `%APPDATA%\macropad-companion\app-settings.json` | 設定画面で変えた分（いまは決まり文句だけ）。コメントは書けない | 常駐アプリ（設定画面から）。手で直してもよい |
| `%APPDATA%\macropad-companion\config.schema.json` | エディタの補完のためのスキーマ | 常駐アプリ（起動のたびに、版が違えば書き直す） |
| `%APPDATA%\macropad-companion\state.json` | 推論の段の覚えなど | 常駐アプリ。手では書かない |
| `%APPDATA%\macropad-companion\secret.json` | hooks のトークン（#5 の調査の 4.2） | 常駐アプリ。手では書かない |
| `%LOCALAPPDATA%\macropad-companion\logs\` | 記録 | 常駐アプリ（#14） |

- 設定はすべて `%APPDATA%\macropad-companion\` に置く。PC を替えたときは、このフォルダを写せば同じに使える（D-024、[要件 01 の 5 章](01-use-cases.md#5-pc-を替えるとき)）。記録（`logs`）は写さなくてよい。
- 設定には、PC ごとに変わる値（ユーザー名の入ったパスなど）を書かない。パスは `%LOCALAPPDATA%` のような環境変数で書き、常駐アプリが読むときに置き換える。
- トークンを設定と別のファイルにするのは、設定を人に見せたり、このリポジトリにサンプルとして置いたりしても、トークンが漏れないようにするため。
- MVP では、設定を 1 つのファイルにする。アプリごとに分けたくなったら、ほかのファイルを読み込む書き方を、あとで足す。
- `$schema` に相対パス（`./config.schema.json`）を書いて VS Code が見つけるかは、書かれていない（未確認）。M2 で確かめる。だめなら、常駐アプリがサンプルを書き出すときに、スキーマのファイルの場所をそのまま書く。

## 4. 全体の構造

| 項目 | 中身 |
|---|---|
| `version` | 設定の形の版。いまは 1 |
| `pad` | パッドから届くキーに名前を付ける。照明を使うときは、パッドの USB の ID も書く |
| `global` | どのアプリが前にあっても効く割り当て |
| `profiles` | 前面のアプリの条件と、そのアプリの情報（起動のしかた、入力欄の探し方、推論の強さの変え方）と、そのときの割り当て |
| `status` | 状態の表示（パッドの照明、タスクトレイ、Windows の通知）。中身は[要件 05 の 7 章](05-status-and-approval.md#7-設定の書き方)で決めた |
| `options` | 2 回押しの間隔、長押しの時間など |

- プロファイルは、前面のアプリのプロセス名（実行ファイルの名前）で選ぶ。大文字と小文字は区別しない。上から順に見て、最初に合ったものを使う（[調査 02 の 3 章](../research/02-similar-tools.md#3-取り入れるもの)）。
- どのプロファイルにも合わないときは、共通の割り当てだけが効く。
- 同じ入力が共通とプロファイルの両方にあれば、プロファイルの分が勝つ。プロファイルで `"action": null` と書けば、共通の分をそのアプリでは止められる。
- パッドのレイヤーは見ない。意味は前面のアプリで決める（#6 の調査の 3.5）。

## 5. 入力の書き方

- `pad.inputs` で、パッドが送るキーに名前を付ける。例: `"knobC.right": "F14"`。割り当ては名前で書く。VIA でキーを変えたら、ここだけを直せばよい。
- キーは修飾キーなしの `F13`〜`F24` をすすめる（#6 の調査の 2.1）。`Shift+F13` のような書き方もできるが、すすめない。
- 割り当てには、入力の名前と、押し方（`on`）を書く。
  - `press`（1 回押す）: 書かなければこれ
  - `double`（2 回押す）: `options.doublePressMs`（既定 350 ミリ秒）の間に 2 回。このキーの `press` は、2 回目が来ないとわかるまで遅れる
  - `hold`（長押し）: `options.holdMs` より長く押す。押したまま `holdMs` たったときに決まる。短い押しは、キーを離した瞬間に決まる（D-043）。キーの状態が読めないときだけ、キーの繰り返しで判定する（D-033。短い押しが約 0.65 秒遅れる）
- 同時押しは書けない（#6 の調査の 2.3）。
- ノブは、1 クリック（1 目盛り）が 1 回の `press` になる。パッドが 1 目盛りで同じキーを何回も送るときは、`options.knobPulsesPerClick`（既定 2。KB16-01 は 2 回送る、#69）で回数を書く。アプリは 1 目盛りの最初のキーだけを数え、残りを捨てる。対象は、推論の強さを 1 段ずつ変える入力と、決まり文句の一覧で選ぶ入力（一覧を割り当てたとき）。速く回したときの間引きは、推論の強さのアクションの中で行う（#12）。

## 6. アクションの書き方

アクションは `type`（種類）と、種類ごとの項目で書く（[調査 02 の 3 章](../research/02-similar-tools.md#3-取り入れるもの)、OpenMicro の形）。

| `type` | すること | おもな項目 | MVP |
|---|---|---|---|
| `bringToFront` | アプリを前に出す。起動していなければ起動する | `profile`（どのアプリか）、`launch`（起動するか） | 入れる（U1） |
| `focusInput` | 入力欄へ移る。やり方は、そのプロファイルの `focusInput` で決める | なし | 入れる（U4） |
| `effort` | 推論の強さを変える。やり方は、そのプロファイルの `effort` で決める | `step`（+1 か −1）、または `set`（段の名前） | 入れる（U3、#12） |
| `sendKeys` | 前のアプリにキーを送る（#82）。Ctrl などが押されたままのときと、前のアプリが変わったときは送らない | `keys`（`"Ctrl+Enter"`。続けて送るなら配列。8 個まで） | 入れる |
| `typeText` | 文字を入れる。IME に左右されにくい送り方（#7 の調査の 4 章） | `text`、`enter`（最後に Enter を押すか） | 入れる |
| `sequence` | アクションを順に行う | `steps`（アクションの並び）。`{ "type": "wait", "ms": 100 }` で待つ | 入れる |
| `approve` | 許可待ちに返事をする（[#5 の調査の 1.5](../research/05-agent-status.md#15-承認を返すpermissionrequest)） | `decision`（`allowOnce`、`allowSession`（許可して、このセッションではもう聞かない。D-044）、`deny`）、`confirm`（1 回目は中身を見せ、2 回目で答える。既定は `true`。[要件 05 の 4.3](05-status-and-approval.md#43-押したときの流れclaude)） | 入れる（U5） |
| `goToWaiting` | 待っているセッション（許可待ち、入力待ち、完了の順）のアプリを前に出す。Copilot では、できればそのセッションを開く | なし | 入れる（U9） |
| `snippet` | 決まり文句を 1 つ入れる。1 つのキーで 1 つの決まり文句（D-039） | `name`（設定画面の決まり文句の名前）、`enter`（入れたあと送るか。書けば設定画面の「Enter を押す」より優先する。D-040）。文面は `app-settings.json`。名前が `app-settings.json` になければ、最初の決まり文句から探す | 入れる（U12） |
| `snippets` | 決まり文句の一覧を出す。ノブ C で選び、押すと入る（[要件 01 の 4 章](01-use-cases.md#4-決まり文句と常駐アプリの設定画面)）。v0.8.2 から既定の割り当てでは使わない | `prev`、`next`、`choose`（一覧で動かす、選ぶ入力）。文面は `app-settings.json` | 入れる（U12） |
| `dictation` | 音声入力を始める、止める。短く押すと開始と停止。押し続けると、離したときに止まる（D-043）。やり方は、そのプロファイルの `dictation` で決める | なし | Should（U6） |
| `clearInput` | 書きかけの入力欄を空にする（D-044）。入力欄にカーソルを移し、送信ボタンで文があるとわかったときだけ Ctrl+A と Backspace を送る。確かめられなければ何も送らない。プロファイルの `focusInput` と `sendButton` が要る | なし | 入れる |
| `pressButton` | 前のアプリのボタンを 1 つ押す（D-046）。キーがない操作や、画面によってキーが違う操作に使う。ボタンが今の画面になければ、何もせずにエラーを知らせる。キーは送らない | `uia`（ボタンの探し方。7 章と同じ書き方。名前をいくつか書くと、今の画面にあるものを押す） | 入れる |
| `stop` | 止める・断る（D-044）。前のアプリの許可待ちがあれば、確かめなしで断る。なければ、前のアプリに `keys` を送って答えを止める | `keys`（書かなければ `Esc`） | 入れる |
| `profile` | プロファイルを固定する、固定をやめる | `mode`（`lock` か `unlock`） | 後回し |
| `run` | ほかのプログラムを動かす | `path`、`args` | 後回し |

- キーの書き方: 修飾キーは `Ctrl`、`Shift`、`Alt`、`Win`。キーは英字、数字、`F1`〜`F24`、`Enter`、`Esc`、`Tab`、`Space`、矢印（`Up` など）、`Home`、`End`、`PageUp`、`PageDown`、`Backspace`、`Delete`。`;` や `[` のような記号は、今のキー配列でその文字を出すキーに直して送る（推測。JIS 配列で確かめる）。
- アクションが失敗したら（入力欄が見つからない、アプリが起動しないなど）、残りのアクションはやめて、タスクトレイの通知で知らせる。勝手に別のことはしない（[調査 02 の 3 章](../research/02-similar-tools.md#3-取り入れるもの)）。
- 条件で分ける書き方（「許可待ちのときだけ」など）は、MVP では持たない。`approve` は、許可待ちがなければ何もしない。

## 7. サンプル

#6 の調査の 5 章の割り当て案を、この形で書いたものです。`<…>` は、まだ確かめていない値です。`effort` は[要件 04 の 7 章](04-effort-stepping.md#7-設定の書き方)、`status` は[要件 05 の 7 章](05-status-and-approval.md#7-設定の書き方)の形です。

```jsonc
{
  "$schema": "./config.schema.json",
  "version": 1,

  // パッドから届くキーに名前を付ける。VIA の割り当てと合わせる
  "pad": {
    "name": "DOIO KB16-01",
    "inputs": {
      "knobC.left": "F13",
      "knobC.right": "F14",
      "panel": "F15",
      "focusKey": "F16",
      "front.claude": "F17",
      "front.copilot": "F18",
      "front.browser": "F19",
      "approve": "F20",
      "snippet2": "F22",
      "dictation": "F23",
      "snippet1": "F24"
    },
    // 照明で状態を出すときに使う（#6 の調査の 3.2）
    "lighting": { "type": "via", "vendorId": "0xD010", "productId": "0x1601" }
  },

  // どのアプリが前にあっても効く
  "global": {
    "bindings": [
      { "input": "front.claude", "action": { "type": "bringToFront", "profile": "claude", "launch": true } },
      { "input": "front.copilot", "action": { "type": "bringToFront", "profile": "copilot", "launch": true } },
      { "input": "front.browser", "action": { "type": "bringToFront", "profile": "browser" } },
      // 承認は、どのアプリが前にあっても効くように共通に置く（要件 05 の 4.2）
      { "input": "approve", "action": { "type": "approve", "decision": "allowOnce", "confirm": true } },
      // 長押しで拒否。拒否は取り返しがつくので、2 回目を待たない（D-040）
      { "input": "approve", "on": "hold", "action": { "type": "approve", "decision": "deny", "confirm": false } },
      // 1 つのキーで 1 つの決まり文句（D-039）。名前は設定画面の決まり文句の名前
      // 押すと入れるだけ、長押しすると入れて送る（D-042）
      { "input": "snippet1", "action": { "type": "snippet", "name": "続けて", "enter": false } },
      { "input": "snippet1", "on": "hold", "action": { "type": "snippet", "name": "続けて", "enter": true } },
      { "input": "snippet2", "action": { "type": "snippet", "name": "日本語で説明", "enter": false } },
      { "input": "snippet2", "on": "hold", "action": { "type": "snippet", "name": "日本語で説明", "enter": true } }
    ]
  },

  "profiles": [
    {
      "id": "claude",
      "name": "Claude",
      "match": { "process": ["claude.exe"] },   // 調査 03 の 4.1（実機）
      "launch": { "appId": "Claude_pzs8sxrjxfjjc!Claude" },   // MSIX なので、版で変わらないアプリの ID で起動する（実機、#49）
      // 名前は画面の言語で変わり、ID は起動のたびに変わるので、種類とクラスで探す（調査 03 の 4.1）
      "focusInput": { "uia": { "controlType": "Edit", "className": "ProseMirror" } },
      // 送信ボタンは、入力欄が空のときは押せない。決まり文句のあとに Enter を押してよいかを、これで知る（D-021）
      "sendButton": { "uia": { "controlType": "Button", "name": "送信" } },
      // 音声入力のキーはなく、「長押しして録音」のボタンを押す。録音中は「音声入力を停止」に変わる（調査 03 の 4.1、4.2、U6）
      "dictation": { "uia": { "controlType": "Button", "name": ["長押しして録音", "音声入力を停止"] } },
      "effort": {
        "levels": ["low", "medium", "high", "xhigh", "max"],
        "names": { "low": "低", "medium": "中", "high": "高", "xhigh": "超高", "max": "最大" },
        "apply": {
          "type": "menu",              // 推論のメニューで選ぶ（D-026、要件 04 の 7 章）
          "open": { "uia": { "controlType": "Button", "namePrefix": "モデル：" } },
          "submenu": { "uia": { "controlType": "MenuItem", "namePrefix": "エフォート" } },
          "items": { "controlType": "RadioButton" }
        },
        // モデルのボタンの名前「モデル：<モデル> <推論の強さ>」の最後の語を読む（調査 03 の 4.1）
        "read": { "uia": { "controlType": "Button", "namePrefix": "モデル：" } }
      },
      "bindings": [
        { "input": "knobC.left", "action": { "type": "effort", "step": -1 } },
        { "input": "knobC.right", "action": { "type": "effort", "step": 1 } },
        { "input": "focusKey", "action": { "type": "focusInput" } },
        { "input": "dictation", "action": { "type": "dictation" } },
        // 右の欄のボタンは、プロジェクトの画面とセッションの画面で別なので、今の画面にあるほうを押す（D-046）
        { "input": "panel", "action": { "type": "pressButton", "uia": { "controlType": "Button", "name": ["セッションレール", "サイドパネルの表示を切り替え"] } } }
      ]
    },
    {
      "id": "copilot",
      "name": "Copilot",
      "match": { "process": ["github.exe"] },   // 調査 04 の 4.1（実機）
      "launch": { "path": "%LOCALAPPDATA%\\Programs\\GitHub Copilot\\github.exe" },
      // 入力欄は「Message」という名前の Edit（調査 04 の 4.1）。見つからなければ、入力欄の外で文字を打つ（00 の 4.2）
      "focusInput": { "uia": { "controlType": "Edit", "name": "Message" }, "fallback": "typeToFocus" },
      "sendButton": { "uia": { "controlType": "Button", "name": "Send message" } },   // 調査 04 の 4.1
      // 録音中は、録音のボタンが「Cancel recording」と「Use transcript」に入れ替わる。止めるときは「Use transcript」を押す。
      // 始める前に、入力欄へカーソルを入れる（D-047）
      "dictation": {
        "uia": { "controlType": "Button", "namePrefix": "Start voice recording" },
        "stop": { "uia": { "controlType": "Button", "name": "Use transcript" } },
        "focusFirst": true
      },
      "effort": {
        "levels": ["high", "xhigh", "max"],   // 仮。モデルで変わる（#36）
        "names": { "high": "High", "xhigh": "Extra High", "max": "Max" },
        "apply": { "type": "stepKeys", "down": "Ctrl+Shift+8", "up": "Ctrl+Shift+9", "waitMs": 2000 },
        // モデルのボタンの名前「<モデル> <推論の強さ>, model and reasoning, …」から読む（調査 04 の 4.1）
        "read": { "uia": { "controlType": "Button", "nameContains": "model and reasoning" } }
      },
      "bindings": [
        { "input": "knobC.left", "action": { "type": "effort", "step": -1 } },
        { "input": "knobC.right", "action": { "type": "effort", "step": 1 } },
        { "input": "focusKey", "action": { "type": "focusInput" } },
        { "input": "dictation", "action": { "type": "dictation" } }
      ]
    },
    {
      "id": "browser",
      "name": "ブラウザ",
      "match": { "process": ["chrome.exe", "msedge.exe"] },
      "bindings": []
    }
  ],

  // 状態の表示（要件 05 の 7 章）
  "status": {
    "padLighting": {
      "enabled": true,
      // 待機の色は書かない。パッドは元の照明に戻る
      "colors": { "thinking": "blue", "permission": "yellow", "input": "yellow", "done": "green", "error": "red" }
    },
    "tray": { "enabled": true },
    "notify": { "permission": true, "input": true, "done": true, "error": true, "doneMinWorkSeconds": 20, "showName": true }
  },

  "options": {
    "doublePressMs": 350,
    "holdMs": "<#6 の調査の 7 章で確かめてから決める>"
  }
}
```

- 承認（U5）の許可と拒否は、どのアプリが前にあっても効くように、プロファイルではなく共通に置く（[要件 05 の 4.2](05-status-and-approval.md#42-キー)）。
- プロファイルの `dictation` には、録音のボタンの探し方（`uia`）を書く。録音中に別のボタンに入れ替わるアプリでは、止めるボタン（`stop` の `uia`）も書く。`focusFirst` を `true` にすると、録音を始める前に入力欄へカーソルを入れる（そのプロファイルの `focusInput` が要る）。入力欄へ移れなければ、録音を始めない（D-047）。
- Copilot の音声入力は、v0.9.1 から常駐アプリが受け持つ（D-047）。それまでは VIA の Ctrl+Space だった。
- 「長押しして録音」の名前は、Claude Desktop の画面の言語で変わる。名前で探すのは仮で、M2 の試作（#32）で探し方を決める。
- `focusInput` の `fallback` の `typeToFocus` は、「入力欄の外で文字を打つと入力欄に入る」性質を使うやり方の仮の名前。
- `className`、`namePrefix`、`nameContains` は、PC で読んだ結果（調査 03 と 04 の 4.1）に合わせて足した探し方の仮の名前。項目の名前は M2 の試作で確かめて決める。
- 残りの `<…>`（推論のメニューの項目、Copilot の段の並び、起動のしかた）は、M2 の #35 と #36 で埋める。

## 8. 読み込みと、すぐ反映すること

- 起動したときに読む。ファイルがなければ、サンプルを書き出す。書き出しは、一時ファイルに書いてから名前を変える（[調査 02 の 3 章](../research/02-similar-tools.md#3-取り入れるもの)）。
- 常駐アプリは、`config.jsonc` を書き換えない。書くのは、最初のサンプルだけ。設定画面で変えた分は `app-settings.json` に書く（D-023）。書くときは、一時ファイルに書いてから名前を変え、前のファイルを 1 つ残す。
- `app-settings.json` も見張り、手で直したら読み直す。
- ファイルの変更を見張り、保存されたら読み直す。エディタは 1 回の保存で何度か書くことがあるので、少し待ってから読む（推測）。
- 動いている間に `config.jsonc` が消されたり、フォルダの外へ動かされたりしたら、サンプルを書き出して読み直す（#84）。古いファイルをよけて新しい形に入れ替えるときに、アプリを止めなくてよい。
- 壊れているとき（形の誤り、知らない項目、足りない項目、ない名前の参照）:
  - 前の設定のまま動く。起動したときから壊れていれば、割り当てなしで動く。
  - タスクトレイの通知で、何行目の何が悪いかを日本語で知らせる。打ち間違いらしければ、正しい名前の候補も出す。
  - 知らない項目も誤りにする。打ち間違いに気づけるようにするため。

## 9. 検証の方針（JSON Schema）

- スキーマは、エディタの補完と検証のためだけに使う。常駐アプリの中に入れておき、起動したときに設定と同じフォルダへ書き出す。
- 常駐アプリの中の検証は、スキーマとは別に自分で書く。.NET 10 には、C# の型からスキーマを書き出す部品（`JsonSchemaExporter`、.NET 9 から）はある。ただし公式の説明は書き出しだけで、スキーマで設定を検証する部品は見当たらない（公式、[スキーマの書き出し](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/extract-schema)）。外部のライブラリも使わない（D-018、08）。
- スキーマを手で書くか、C# の型から書き出すかは、M2 で決める。書き出せば、スキーマと中の検証がずれにくい（推測）。
- スキーマと中の検証がずれないように、テストで同じサンプルを両方に通す（#15）。

## 10. 設定画面とプラグイン

- **設定画面**: 決まり文句の文面だけを変える小さな画面を作る（D-023、U12）。決まり文句ごとに、名前、文面、入れたあと Enter を押すかを持つ。足す、直す、消す、並べ替える、ができる。保存すると `app-settings.json` に書き、すぐ使われる。
  - キーの割り当てなどは、MVP では画面で変えない。`config.jsonc` に書く。画面で変えたくなるものが出たら、1 つずつ足す。
  - `app-settings.json` の形（例）:

```json
{
  "version": 1,
  "snippets": [
    { "name": "続けて", "text": "続けて", "enter": true },
    { "name": "日本語で説明", "text": "日本語で説明して", "enter": false }
  ]
}
```

- **タスクトレイのメニュー**:
  - 設定（上の画面を開く）
  - 設定ファイルを開く（ふだん使うエディタで `config.jsonc` を開く）
  - 設定を読み直す
  - 設定のフォルダを開く（PC を替えるときに写す。D-024）
  - 直近の入力を見る: 届いたキー、合った割り当て、その結果を、最近の 20 件ほど並べる小さな画面。割り当てが思ったとおりに動かないときに使う（U13、Should）
- **プラグイン**: MVP では持たない（おすすめ）。外のスクリプトを動かす仕組みは、誤検知や社内の審査で不利になりやすく（D-008）、作る量も増える。要るなら、あとで `run` で外のプログラムを呼ぶ形から始める。

## 11. ほかのパッドで使うとき

- `pad.inputs` を書き換えれば、F13〜F24 を送れるパッドなら、どれでも使える。
- 照明は、VIA のパッドだけ（#6 の調査の 3 章）。`pad.lighting` を書かなければ、照明は使わない。

## 12. 決めたことと、決まっていないこと

決めたこと（D-012 は中の作りの話なので、こちらで決めた。D-022〜D-024 は所有者の方針に合わせた）:

- 形式は JSONC の 1 ファイル。置き場所は `%APPDATA%\macropad-companion\config.jsonc`。トークンは別のファイル
- 保存したらすぐ反映する。壊れていたら前の設定のまま動き、ファイルは書き換えない
- 中の検証は自分で書き、JSON Schema はエディタのためだけに使う
- 設定画面は決まり文句だけ。画面で変えた分は `app-settings.json` に入れる（D-023）。プラグインは作らない
- 設定は 1 つのフォルダにまとめ、写せば別の PC で使える（D-024）
- 「直近の入力を見る」画面は Should（D-022 の U13）

決まっていないこと:

- アプリごとの値のうち、まだ確かめていないもの（Claude の起動のしかた、推論のメニューの項目、Copilot の段の並び）: #35、#36
- 部品の探し方の項目の名前（`className`、`namePrefix` など）: M2 の試作で決める
- `.jsonc` と `$schema` の相対パスを VS Code が扱えるか: M2 で確かめる

## 13. ほかの Issue に回すこと

- #35、#36: 7 章の残りの `<…>` の値。#3、#4 で PC で読んだ分は埋めた
- #11: プロファイルの選び方（タイトルの条件を足すか、固定のしかた）
- #12: `effort` の書き方と、速く回したときの間引き → [要件 04](04-effort-stepping.md) で決めた
- #13: `status` の書き方と、状態ごとの色 → [要件 05](05-status-and-approval.md) で決めた
- #14: 記録の置き場所と、知らせ方の文面
- #15: スキーマと中の検証を同じサンプルで確かめるテスト。サンプルの設定を配布物に入れる

## 出典

| 資料 | URL |
|---|---|
| Editing JSON with Visual Studio Code | https://code.visualstudio.com/docs/languages/json |
| #9 の所有者のコメント | https://github.com/fukuda-yuki/macropad-companion/issues/9 |
| System.Text.Json でコメントと最後のカンマを読む | https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/invalid-json |
| System.Text.Json のスキーマの書き出し | https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/extract-schema |
