# 設定の書き方（config.jsonc）

- 書いた日: 2026-12-01（v0.10.0 から）
- 対象: このアプリを使う人。ここには、今のアプリが読む項目だけを書きます。作る前の計画は [要件 02](requirements/02-config.md) にありますが、今のアプリと違うところがあります（#99）。

設定のファイルは `%APPDATA%\macropad-companion\config.jsonc` です。タスクトレイのメニューの「設定ファイルを開く」で開けます。保存すると、すぐ反映されます。書きまちがいがあると、前の設定のまま動き、何行目が悪いかを右下に出します。読めるけれど効かない項目には、「注意」を出します。

最初の形は、アプリの中の[初期設定](../src/MacropadCompanion.Core/Config/DefaultConfig.jsonc)です。メニューの「設定ファイルを最初の形に戻す」で、いつでも戻せます。今のファイルは、同じフォルダに `config-<日時>.jsonc.bak` として残ります。

同じ大きい番号（1.x など）の間は、前の版の `config.jsonc` をそのまま読めます。新しい版で初期設定が変わったかは、Releases の説明の「設定とパッド」に書きます（D-052）。

`//` から行の終わりまではコメントです。最後の項目のあとの `,` は、あってもかまいません。

## 1. 全体の形

```jsonc
{
  "version": 1,
  "pad": { ... },        // パッドから届くキーに名前を付ける
  "global": { ... },     // どのアプリが前にあっても効く割り当て
  "profiles": [ ... ],   // 前のアプリごとの割り当て
  "status": { ... },     // 通知（書かなくてよい）
  "options": { ... }     // 押し方の時間など（書かなくてよい）
}
```

## 2. pad: パッドのキーに名前を付ける

```jsonc
"pad": {
  "name": "DOIO KB16-01",
  "inputs": { "focusKey": "F16", "knobC.left": "F13", "knobC.right": "F14" }
}
```

- `inputs` の左は、自分で付ける名前です。割り当ての `input` で使います。
- 右は、パッドが送るキーです。F13〜F24 をすすめます。ほかのキーも書けますが、ふだん使うキーと重なると、そのキーが効かなくなるので、注意を出します。
- `lighting`（パッドの光）は、まだ効きません（#38）。書くと「注意」を出します。
- 書けるキー: `A`〜`Z`、`0`〜`9`、`F1`〜`F24`、`Enter`、`Esc`、`Tab`、`Space`、`Backspace`、`Delete`、`Home`、`End`、`PageUp`、`PageDown`、`Up`、`Down`、`Left`、`Right`。前に `Ctrl+`、`Shift+`、`Alt+`、`Win+` を付けられます。記号のキー（`;` など）は書けません。

## 3. 割り当て（`bindings`）

```jsonc
{ "input": "focusKey", "on": "hold", "action": { "type": "focusInput" } }
```

| 項目 | 意味 |
|---|---|
| `input` | `pad.inputs` の名前 |
| `on` | 押し方。`"press"`（短く押す。書かなければこれ）、`"hold"`（長押し）、`"double"`（2 回押し） |
| `action` | すること（4 章）。プロファイルの割り当てで `null` と書くと、そのアプリでは共通の割り当てを止める |

同じキーに、共通（`global`）とプロファイルの両方の割り当てがあるときは、プロファイルのほうを使います。

## 4. アクション（action の type）

| type | すること | ほかの項目 |
|---|---|---|
| `bringToFront` | そのプロファイルのアプリを前に出す | `profile`（必須）、`launch`（閉じていたら起動する。true か false）、`whenFront`（もう前にあるとき: `"nothing"` か `"nextWindow"`） |
| `focusInput` | 前のアプリの入力欄にカーソルを入れる | なし。プロファイルの `focusInput` を使う |
| `effort` | 推論の段を変える | `step`（`1` か `-1`）か、`set`（段の名前） |
| `sendKeys` | キーを送る | `keys`（例: `"Ctrl+Alt+B"`。並びで書くと順に送る） |
| `pressButton` | 前のアプリのボタンを 1 つ押す | `uia`（ボタンの探し方。5 章） |
| `snippet` | 決まり文句を 1 つ入れる | `name`（設定画面の名前）、`enter`（入れたあと送るか） |
| `snippets` | 決まり文句の一覧を出して選ぶ | `prev`、`next`、`choose`（一覧を動かす入力の名前） |
| `dictation` | 音声入力を始める・止める | なし。プロファイルの `dictation` を使う |
| `approve` | Claude の許可待ちに答える | `decision`（`"allowOnce"`、`"allowSession"`、`"deny"`）、`confirm`（2 回目で答える。既定 true） |
| `clearInput` | 書きかけの入力欄を空にする | なし |
| `stop` | 許可待ちを断る。なければキーを送って答えを止める | `keys`（既定 `"Esc"`） |
| `goToWaiting` | 待っている Claude のセッションのアプリを前に出す | なし |

`typeText`、`sequence`、`profile`、`run` は、まだ作っていません。書くと「注意」を出し、押しても何も起きません。

## 5. プロファイル（profiles）

```jsonc
{
  "id": "claude",
  "name": "Claude",
  "match": { "process": ["claude.exe"] },
  "launch": { "appId": "Claude_pzs8sxrjxfjjc!Claude" },
  "focusInput": { "uia": { "controlType": "Edit", "className": "ProseMirror" } },
  "sendButton": { "uia": { "controlType": "Button", "name": ["送信", "Send"] } },
  "dictation": { "uia": { "controlType": "Button", "name": ["長押しして録音", "Press and hold to record"] } },
  "effort": { ... },
  "bindings": [ ... ]
}
```

| 項目 | 意味 |
|---|---|
| `id` | 名前。`bringToFront` の `profile` で使う |
| `match` | `process` に、このプロファイルを使う、前のアプリの exe の名前。上のプロファイルから順に見る |
| `launch` | 起動のしかた。`path`（exe の場所。`%LOCALAPPDATA%` などが使える）と `args`、またはストアのアプリの `appId` |
| `focusInput` | 入力欄の探し方（`uia`）。`"fallback": "typeToFocus"` と書くと、見つからなくても止めない（打てば入力欄に入るアプリ用） |
| `sendButton` | 送信ボタンの探し方。決まり文句のあとに送るか決めるときに使う |
| `dictation` | 録音のボタンの探し方（`uia`）。録音中に別のボタンに替わるアプリは `stop` にそのボタン。`focusFirst: true` で、先に入力欄へ移る |
| `effort` | 推論の段（6 章） |
| `bindings` | このアプリが前にあるときの割り当て（3 章） |

### 画面の部品の探し方（uia）

アプリのボタンや入力欄を、UI Automation（画面の部品を外から読む Windows の仕組み）で探します。書いた条件をすべて満たす部品を使います。

| 項目 | 意味 |
|---|---|
| `controlType` | 部品の種類。`Button`、`Edit`、`MenuItem`、`RadioButton` など |
| `className` | クラスの名前。クラスの語の 1 つと同じならよい |
| `name` | 名前がこれと同じ |
| `namePrefix` | 名前がこれで始まる（大文字と小文字は区別しない） |
| `nameContains` | 名前にこれを含む（大文字と小文字は区別しない） |

名前の 3 つは、並びで書けます。どれか 1 つに合えばよいので、アプリの表示の言語ごとの名前を並べます（例: `"name": ["送信", "Send"]`）。初期設定には、Claude Desktop の日本語と英語の名前が入っています。ほかの言語で使うときは、その言語の名前を足します。部品の名前は [research/scripts/inspect-apps.ps1](research/scripts/inspect-apps.ps1) で読めます（読むだけのスクリプト）。

## 6. 推論の段（effort）

```jsonc
"effort": {
  "levels": ["low", "medium", "high", "xhigh", "max"],
  "names": { "low": ["低", "Low"], "xhigh": ["超高", "Extra high"] },
  "ends": "stop",
  "apply": { "type": "menu", "open": { "uia": { ... } }, "submenu": { "uia": { ... } }, "items": { "controlType": "RadioButton" } },
  "read": { "uia": { "controlType": "Button", "namePrefix": ["モデル：", "Model: "] } }
}
```

| 項目 | 意味 |
|---|---|
| `levels` | 段の並び。下から上へ |
| `names` | 画面に出る段の名前。1 つか、言語ごとの並び。書かなければ `levels` の名前のまま |
| `ends` | 端に来たとき。`"stop"`（止まる。既定）か `"wrap"`（一周する） |
| `settleMs` | 段を変えたあと、次の操作まで待つ時間（ミリ秒、既定 300） |
| `apply` | 変え方。`"menu"`（メニューを開いて選ぶ: `open`、`submenu`、`items`）か、`"stepKeys"`（キーで 1 段ずつ: `down`、`up`、`waitMs`） |
| `read` | 今の段を読む部品（`uia`）。名前の最後の語を段の名前として読む |

## 7. status: 通知

アプリは、エラーのとき以外は通知を出しません（D-045）。Claude のセッションの状態も知らせたいときだけ書きます。

```jsonc
"status": { "notify": { "permission": true, "input": false, "done": true, "error": true } }
```

`permission`（許可待ち）、`input`（入力待ち）、`done`（終わった）、`error`（エラー）の 4 つです。既定は `error` だけ true です。ほかの項目は読みません。書くと「注意」を出します。

## 8. options: 押し方の時間など

| 項目 | 意味 | 既定 |
|---|---|---|
| `holdMs` | 長押しとみなす長さ（ミリ秒、200〜5000） | 600 |
| `doublePressMs` | 2 回押しとみなす間隔（ミリ秒、100〜2000） | 350 |
| `knobPulsesPerClick` | ノブを 1 目盛り回したときに、パッドが同じキーを送る回数（1〜4）。KB16-01 は 2 | 2 |
| `hooksPort` | Claude の hooks の知らせを受け取るポート（1025〜65535）。変えたら hooks を入れ直す | 47613 |
