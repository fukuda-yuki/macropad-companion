# 03 Claude Desktop（Code タブ）を外から操作する手段

- Issue: [#3](https://github.com/fukuda-yuki/macropad-companion/issues/3)
- 調べた日: 2026-11-29
- 調べ方: Claude Code の公式ドキュメント（[desktop](https://code.claude.com/docs/en/desktop)、[deep-links](https://code.claude.com/docs/en/deep-links)、[voice-dictation](https://code.claude.com/docs/en/voice-dictation)）と、Claude ヘルプセンターの記事を読んだ。anthropics/claude-code の issue の報告を読んだ。2026-11-29 に、PC で読むだけのスクリプト（[scripts/inspect-apps.ps1](scripts/inspect-apps.ps1)）を動かした（4.1）
- 確かめた版: Claude Desktop 6.28899.6（Microsoft Store 形式のパッケージ）、中の Claude Code 2.1.330、Windows 11（build 26300）、日本語の画面
- 状態: 途中。許可カードと停止ボタンが出ているときの画面と、7 章のキーの確認が残っている
- 前提: D-008（パッドの F13〜F24 を受ける）、D-009（VIA にできることは VIA に任せる）。[05 の調査](05-agent-status.md)を使う。[07 の調査](07-windows-automation.md)も使う

## 結論（許可カードの画面を見るまでは仮）

1. Claude Desktop の中は、UI Automation（画面の部品を名前で探す Windows の仕組み）で外から読める（実機）。入力欄、送信ボタン、モデルと推論の強さの表示、音声入力のボタンが見えた。入力欄へ移る（U4）と、今の推論の強さを読み直す（U3）は、この方法で作れる見込み。
2. 送信ボタンは、入力欄が空のときだけ押せない状態になる（実機）。常駐アプリは、文の中身を読まずに「書きかけがあるか」がわかる。書きかけがあるときは `/effort` を送らない、という守り方ができる。
3. 承認をキーで返すのは危ない（報告）。承認は hooks の返事で返す形（D-011）のままにする。公式のリンク（`claude://code/new`）も、書きかけの文を入れ替えるので使わない。

## 1. 操作ごとの手段（案）

#3 の完了の条件の「MVP 候補の操作それぞれに、使う手段と、だめだったときの代わり」です。U の番号は [要件 01](../requirements/01-use-cases.md) のユースケースです。

| 操作 | 使う手段 | 予備の手段 | PC で確かめること |
|---|---|---|---|
| アプリを前に出す（U1） | パッドのキーを受けた直後に `SetForegroundWindow`（07 の 2 章） | 起動していなければ exe を起動する | ホットキーの直後に前に出せるか（01 の 4 章の 5） |
| 入力欄へ移る（U4） | UI Automation で入力欄（4.1）を探し、カーソルを移す | 入力欄のあたりをクリックする。今の VIA と同じ Ctrl+Tab 2 回 | 入力欄は見えた（実機）。カーソルを移せるか（所有者がいるときに試す） |
| 推論の強さ（U3） | 入力欄が空のときだけ、`/effort <段>` を送る（[要件 04](../requirements/04-effort-stepping.md)）。今の段は、モデルのボタンの表示から読み直す（4.1） | 推論のメニュー（Ctrl+Shift+E） | メニューが開くか（7 章） |
| 状態を知る（U8） | HTTP の hooks（[05](05-agent-status.md)、D-010） | Claude Desktop Buddy（BLE）。UI Automation で画面の表示を読む | Code タブで hooks が届くか（試しの hooks を足すので、所有者の OK が要る。M2） |
| 承認（U5） | PermissionRequest の hooks への返事（D-011） | なし。キーでは返さない（2.3） | 許可カードのボタンとキーの表示（7 章の手順） |
| 許可待ちのセッションへ移る（U9） | Claude Desktop を前に出すまで（D-022）。公式のリンクに、今あるセッションを開く形はない（3 章）。そのあとは VIA の次のセッションのキー | サイドバーのセッションのボタンを UI Automation で押す（4.1。推測） | サイドバーは見えた。どのボタンが許可待ちのセッションかを、hooks の情報と結びつけられるか（M2） |
| 音声入力（U6） | 常駐アプリが UI Automation で「長押しして録音」のボタンを押す（2.4、4.1。D-022 で Should） | 設定にキーがあれば、VIA に戻す | 設定に音声入力のキーがあるか（7 章の手順） |
| 新しいセッション、切り替え（U7） | VIA のまま（Ctrl+N、Ctrl+Tab、Ctrl+Shift+] / [） | `claude://code/new`（3 章） | なし |

## 2. キーと画面

### 2.1 公式の一覧で増えていたもの

[00 の 3.1](00-starting-point.md#31-公式に載っているショートカット) の表に、次のキーが足されていました（公式、[desktop の Keyboard shortcuts](https://code.claude.com/docs/en/desktop#keyboard-shortcuts)、2026-11-29 に読んだ）。公式の表は macOS の表記で、Windows では Cmd を Ctrl、Cmd+Option を Alt、Cmd+Ctrl を Ctrl+Alt に読み替えます。

| 操作 | Windows のキー |
|---|---|
| 差分の画面を開く / 閉じる | Ctrl+Shift+D |
| ブラウザの画面を開く / 閉じる | Ctrl+Shift+B |
| ブラウザの中の部品を選ぶ | Ctrl+Shift+S |
| ターミナルの画面を開く / 閉じる | Ctrl+` |
| 選んでいる画面を閉じる | Ctrl+\ |
| 分割表示からセッションを外す | Ctrl+Alt+W |
| 表示の細かさを切り替える | Ctrl+O |
| 新しいセッションの画面で、環境を選ぶ | Alt+1〜9 |
| 空の入力欄で、提案された文を使う | Tab または → |

- 推論の強さのメニュー（Ctrl+Shift+E）は、今も一覧にあります（公式）。手元の PC では開きませんでした（実機、2026-11-28、[00 の 2 章](00-starting-point.md#2-via-だけでやってみてわかった限界)）。理由は 7 章の手順で確かめます。
- 入力欄へ移るキー、承認のキー、音声入力のキーは、今も一覧にありません（公式）。

### 2.2 キーの割り当てを変える手段

- `keybindings.json` は Desktop では読まれません（報告、[00 の 3.2](00-starting-point.md#32-載っていないもの問題になりそうなもの)）。CLI の音声入力のキー（`voice:pushToTalk`）を書いても、Desktop では効かないという報告もあります（[#59400](https://github.com/anthropics/claude-code/issues/59400)、Windows 10、Claude Code 2.1.86）。
- Desktop の設定で変えられるキーは、Quick Entry（Ctrl+Alt+Space）だけという報告があります（同じ issue）。7 章の手順で、今の版の設定を見ます。

### 2.3 承認のキー（報告）

- Windows の許可カードでは、「Allow once」（1 回だけ許可）が Ctrl+Enter です。ボタンには Mac の記号（⌘↵）が出ていた、という報告があります（[#56344](https://github.com/anthropics/claude-code/issues/56344)、Windows 11、Claude 1.5354.0、2026 年 4 月）。
- 選択肢の並びが変わることがあり、それによって Ctrl+Enter と Ctrl+Shift+Enter のどちらが「Allow once」になるかが変わる、という報告があります（[#54842](https://github.com/anthropics/claude-code/issues/54842)、macOS）。許可カードの主ボタンが「Always allow」（常に許可）になっていたという報告もあります（[#102136](https://github.com/anthropics/claude-code/issues/102136)）。
- 画面で見ていないのに、許可カードが「Allow once」で答えられていた、という報告があります（[#102582](https://github.com/anthropics/claude-code/issues/102582)、2026-10-15、Windows 11、Desktop 2.42304.0）。許可を求められてから約 4 秒後でした。報告者は、ほかの場所で打っていたキーか、ウィンドウを戻したクリックが、許可カードに効いた疑いがあるとしています。原因はわかっていません。

ここから考えたこと（推測）:

- キーで承認すると、取り違えが起きうる。今のパッドの承認キー（Claude では Ctrl+Enter）も同じです。Claude が前にあるときしか効かず、並びが変わると「常に許可」になるおそれがあります。
- 常駐アプリは、承認を hooks の返事で返します（D-011）。Claude Desktop に Ctrl+Enter と Ctrl+Shift+Enter を送ることはしません。これは、承認（U5）を常駐アプリで受け持つことをすすめる理由の 1 つになります（[要件 05](../requirements/05-status-and-approval.md) の 4 章）。

### 2.4 音声入力（報告）

- Desktop には音声入力を始めるキーがなく、マイクのボタンを押すしかない、という報告があります。Desktop では `/voice` も使えません（[#59400](https://github.com/anthropics/claude-code/issues/59400)、Windows 10、Claude Code 2.1.86）。キーを足してほしい、初期値は Ctrl+Space がよい、という要望です。
- 「初期値は Ctrl+D で、設定で変えられ、押している間だけ録音できる」という非公式の情報もあります（未確認、[00 の 3.2](00-starting-point.md#32-載っていないもの問題になりそうなもの)）。どちらが今の版に合うかは、7 章の手順で確かめます。
- PC の画面には、「音声入力」のまとまりの中に「長押しして録音」のボタンと「音声入力設定」のボタンがありました。ボタンにキーの表示はありません（実機、4.1）。設定のファイルにも、音声入力のキーの項目はありませんでした（実機）。
- CLI（ターミナル）の音声入力は、スペースを押している間だけ録音でき、キーも変えられます（公式、[voice-dictation](https://code.claude.com/docs/en/voice-dictation)）。Desktop の話ではありません。

ここから考えたこと（推測）: Desktop に音声入力のキーがないなら、パッドの音声キー（今は Ctrl+Space）は Claude では効いていません。そのときは、常駐アプリが UI Automation でマイクのボタンを押す形（[Claude-Dictate-Hotkey](https://github.com/AweGuider/Claude-Dictate-Hotkey) と同じ）が考えられます。常駐アプリはキーを離したことがわからないので（08）、1 回押すと始まり、もう 1 回押すと止まる形になります。→ #9 で、Claude の U6 は常駐アプリがボタンを押す形にしました（Should、D-022）。所有者に線引きを任されたためです。7 章の 12〜13 でキーが見つかれば、VIA に戻します。

## 3. リンクで開く（`claude://`）

Claude Desktop は `claude://` のリンクを受けます（公式、[Open Claude Desktop with a link](https://support.claude.com/en/articles/14729294-open-claude-desktop-with-a-link)、2026-06-30 の記事）。アプリが動いていなければ、OS が先に起動します。

| リンク | 動き |
|---|---|
| `claude://code/new` | Code タブの新しいセッションの画面を開く。`q`（または `prompt`）で入力欄に文を入れる。`folder` で作業フォルダを指定すると、毎回確かめる画面が出る |
| `claude://claude.ai/new` | 新しいチャットを開く。`q` で入力欄に文を入れる |
| `claude://claude.ai/chat/{ID}`、`claude://claude.ai/project/{ID}` | チャットやプロジェクトを ID で開く |
| `claude://cowork/new` | Cowork の新しいセッションを開く |

- 入れた文は送られません。送るのは人です（公式）。
- SSH のリンクの説明には、リンクの文は「まだ送っていない文と入れ替わる」とあります。先頭の `/` もコマンドとしては扱われず、ただの文になります（公式、[desktop の Open an SSH session from a link](https://code.claude.com/docs/en/desktop#open-an-ssh-session-from-a-link)）。`claude://code/new` でも同じ扱いになる見込みです（推測）。
- 今あるセッション（Code タブ）を開くリンクは、一覧にありません（公式の一覧にない。未確認）。
- `claude-cli://` のリンクもありますが、これは CLI 用で、ターミナルを開きます。Desktop は開きません（公式、[deep-links](https://code.claude.com/docs/en/deep-links)）。

→ 常駐アプリからは使いません。書きかけの文が消えるうえ、`/effort` も送れないためです。新しいセッションは、今の VIA の Ctrl+N で足ります。リンクが登録されているかは、スクリプトで確かめます。

## 4. UI Automation

- わかっていること: Claude-Dictate-Hotkey は、UI Automation でボタンを名前で探して押しています（報告、[00 の 3.5](00-starting-point.md#35-ui-automation)）。Claude Desktop は Electron（Chromium）で作られているので、Chromium の UI Automation の仕組みで中が見える見込みです（推測、07 の 5 章）。
- Claude の computer use では、Claude Desktop を操作できません（実機）。このため、PC で読むだけのスクリプトを 1 回動かして確かめます。

スクリプト（[scripts/inspect-apps.ps1](scripts/inspect-apps.ps1)）で書き出すもの:

| 書き出すもの | 使い道 |
|---|---|
| アプリのウィンドウのプロセス名、クラス名、版、置き場所 | 前面のアプリの見分け（[要件 03](../requirements/03-profile-switching.md)） |
| 入力欄の候補（カーソルを置ける Edit と Document）と、使える操作 | U4 |
| ボタンとメニューの名前、ショートカットのキーの表示 | U3、U5、U6 |
| 「High」「Opus」など、短い表示の文字 | 今の推論の強さとモデルを読めるか（U3） |
| 部品の木の全体（数に上限あり） | サイドバーのセッションの並び（U9） |
| `claude://` などのリンクの登録先 | 3 章 |
| 設定のフォルダのファイル名（中身は読まない） | 設定の置き場所 |

- スクリプトは読むだけです。クリック、キー、カーソルの移動、設定の変更はしません。入力欄の中の文も読みません。
- 画面に出ている会話の文やセッション名が、書き出したファイルに入ることがあります。ファイルは PC の一時フォルダ（`%TEMP%\macropad-companion-check`）にだけ置き、リポジトリには、部品の種類と名前の形だけを書きます。

### 4.1 PC で読んだ結果（2026-11-29）

実機。日本語の画面で、Code タブのプロジェクトの画面（左に一覧、右にチャットとスレッド）を開いていたときの結果です。許可カードと停止ボタンは、画面に出ていなかったので見ていません。

アプリの見分け

- プロセス名は `claude`、ウィンドウのクラスは `Chrome_WidgetWin_1`、題名はいつも「Claude」です。題名にセッション名は入りません。前面のアプリはプロセス名で見分けます（[要件 03](../requirements/03-profile-switching.md)）。
- 置き場所は `%ProgramFiles%\WindowsApps\Claude_<版>_x64__<発行元>\app\Claude.exe` です。版ごとに場所が変わるので、起動するときは場所を覚えず、`claude://` のリンクの登録先や、パッケージの情報から探します（推測）。

中が見えるか

- 見えます。ただし、最初の問い合わせの直後は、題名の欄のボタン 3 つしか見えません。少し待つと、操作できる部品が 161 個見えました。全体を読むのに 5〜7 秒かかりました。スクリプトは、少なすぎたら 1 回読み直すように直しました。

| 部品 | 見え方 | 使い道 |
|---|---|---|
| 入力欄 | 種類 Edit、クラスに `ProseMirror` が入る。書き込める（ValuePattern）。カーソルを置ける | U4。名前は日本語で、ID は起動のたびに変わるので、種類とクラスで探す |
| 入力欄が 2 つあるとき | チャットとスレッドの両方を開くと、入力欄が 2 つになる | カーソルがある方、なければスレッドの方を選ぶ |
| 送信ボタン | 「送信」（Enter）。入力欄が空のときは押せない状態 | 書きかけがあるかを、中身を読まずに知る（U3 の守り） |
| モデルのボタン | 「モデル：<モデル> <推論の強さ>」。スレッドの入力欄のほうにだけ、推論の強さが出る | 今の推論の強さを読み直す（U3） |
| 推論のメニュー | 別のボタンはない。モデルのボタンを開く形 | 7 章の 9〜10 で確かめる |
| 音声入力 | 「長押しして録音」（オンとオフを切り替える部品）と「音声入力設定」 | U6 の予備 |
| モード | 「Claude」と「Code」の 2 つの選択肢。今どちらかがわかる | Code タブを開いているかの確認 |
| 動いているか | 「Claude が処理中です」「実行中」の表示。一覧の項目の名前にも「実行中」が付く | U8 の予備 |
| セッションの一覧 | 左の一覧は、ボタンが平らに並ぶ形。名前は「<題名>, <状態>」。今開いているものの印はない。閉じたまとまりの中身は見えない | U9 の予備。今開いているものは、別の方法で知る必要がある |
| キーの表示 | Ctrl+B（一覧を隠す）、Ctrl+K（探す）、Ctrl+N（新規作成）、Alt+← / →（戻る / 進む）、Ctrl+Alt+Enter（解決）、Ctrl+.（横の欄） | 2.1 の公式の一覧と合う |

設定のファイル

- このパッケージの版は、データを `%LOCALAPPDATA%\Claude-Data\<パッケージ名>\` に置きます。`%APPDATA%\Claude` には目印のファイルしかありません（実機）。
- 設定のファイルに、ショートカットや音声入力のキーの項目はありませんでした。`customShortcutsLatched` という項目だけがあり、ショートカットを変える機能の準備のように見えます（推測）。

## 5. 連携の口

| 口 | わかっていること | 詳しく書いた場所 |
|---|---|---|
| hooks | Desktop でも同じように動くと公式にある。手元では未確認。所有者の `settings.json` には、すでにほかの hooks が入っている（実機）。常駐アプリが hooks を入れるときは、消さずに足す | [05 の 1 章](05-agent-status.md#1-claude-code-の-hooks)、[要件 07](../requirements/07-build-and-release.md) の 4 章 |
| Claude Desktop Buddy（BLE） | 状態の受け取りと、1 回だけの許可と拒否ができる。開発者モードが要る | 05 の 3 章、[00 の 3.6](00-starting-point.md#36-claude-desktop-buddyble) |
| リンク（`claude://`） | 新しいセッションは開ける。今あるセッションは開けない | 3 章 |
| 会社の管理設定 | この PC には、Claude Code の管理設定はなかった（実機。claude.ai の組織から届く設定は、PC からは見えない） | 05 の 6 章、[要件 06](../requirements/06-non-functional.md) の 4.2 |
| PC の決まり | スクリプトを止めるグループポリシーはなく、スマート アプリ コントロール（評判のないアプリを止める Windows の機能）はオフだった（実機） | 要件 06 の 4.2 |

## 6. PC で確かめること

| 順 | こと | だれが | 変わるもの |
|---|---|---|---|
| 1 | スクリプトを 1 回動かす（4 章）。済み（4.1） | こちら（PC のセッションで） | なし。一時フォルダは最後に消した |
| 1b | 許可カードと停止ボタンが出ているときに、もう一度動かす | こちら。所有者に、許可カードを出したままにしてもらう | なし |
| 2 | キーを押して確かめる（7 章の手順） | 所有者 | なし。試しのセッションで `echo` を 1 回動かす |
| 3 | 入力欄に UI Automation でカーソルを移せるか | こちら。所有者がいるときに、一言いってから | カーソルの位置だけ |
| 4 | Code タブで hooks が届くか（05 の 6 章） | こちら。試しの hooks を `settings.json` に足すので、所有者の OK が要る | `settings.json`（終わったら戻す） |

3 と 4 は、M2 の小さな試し（要件 01 の 8 章の 2 と 4）と同じものです。M2 の #32 と #34 で行います。7 章の手順も、#32（音声入力）、#34（許可カード）、#36（推論のメニュー）に移しました。

## 7. 所有者に確かめてもらう手順（キー）

所要時間は 10 分ほどです。どの手順も、元に戻せないことはしません。結果は、スクリーンショットか、短いメモでスレッドに送ってください。

準備

1. Claude Desktop の Code タブで、新しいセッションを開きます（Ctrl+N）。作業フォルダは、どこでもかまいません。
2. 権限モードを「Manual」（毎回聞く）にします。Ctrl+Shift+M でメニューが開きます。終わったら元のモードに戻します。

許可カードのキー

3. 入力欄に「`echo test` を実行して」と打って送ります。
4. 許可カードが出たら、ボタンの文字と、ボタンに書いてあるキー（例: Ctrl+Enter）を、スクリーンショットで撮ります。どのボタンが強調されているかも見ます。
5. Esc を押します。拒否になったか、応答が止まったかを見ます。
6. もう一度 3 を送ります。今度は Ctrl+Enter を押します。1 回だけ許可されたかを見ます。
7. もう一度 3 を送ります。また許可カードが出れば、6 は「1 回だけ」でした。カードはそのまま Esc で閉じます。
8. 「Always allow」（常に許可）は押しません。押すと、許可が保存されるためです。

推論の強さのメニュー

9. 入力欄をクリックしてから、Ctrl+Shift+E を押します。メニューが開くかを見ます。
10. 開かなければ、Ctrl+Shift+I（モデルのメニュー）を押し、その中で推論の強さを選べるかを見ます。何も選ばずに Esc で閉じます。
11. 入力欄のまわりの、モデルと推論の強さが出ているところを、スクリーンショットで撮ります。会話の部分は写らなくてかまいません。

音声入力

12. 設定を開き、音声入力（Dictation、Voice など）の項目があるかを見ます。キーを変える欄と、「Hold to record」（押している間だけ録音）があるかを見ます。値は変えません。
13. 入力欄のマイクのボタンにマウスを重ねて、キーの表示が出るかを見ます。

終わったら

14. 権限モードを元に戻し、試しのセッションを閉じます（Ctrl+W）。

## 8. 決めたこと、決まっていないこと

決めたこと:

- 常駐アプリは、Claude Desktop にキーで承認を送らない。承認は hooks の返事で返す（D-019。D-011 のまま。2.3）
- 常駐アプリは、`claude://` のリンクを使わない（D-020。3 章）
- 入力欄に書きかけの文があるときは、何も書き込まない（D-021。4.1）

決まっていないこと:

| こと | 決まる条件 |
|---|---|
| 入力欄へ移る手段（U4） | 入力欄は見えた。カーソルを移せるか（M2） |
| 推論のメニューを使うか（U3 の予備） | 7 章の 9〜10 の結果 |
| 音声入力のキーが設定にあるか（U6） | 7 章の 12〜13 の結果。あれば VIA に戻す。なければ、常駐アプリがボタンを押す（D-022） |
| 許可待ちのセッションを開く手段（U9 の先） | 一覧は見えたが、hooks のセッションとどう結びつけるかがわからない。MVP では、そのアプリを前に出すまで（D-022） |

## 出典

| 資料 | URL |
|---|---|
| Claude Code の Desktop のドキュメント | https://code.claude.com/docs/en/desktop |
| Claude Code のリンクのドキュメント（CLI 用） | https://code.claude.com/docs/en/deep-links |
| Claude Code の音声入力のドキュメント（CLI 用） | https://code.claude.com/docs/en/voice-dictation |
| Open Claude Desktop with a link（ヘルプセンター） | https://support.claude.com/en/articles/14729294-open-claude-desktop-with-a-link |
| 音声入力のキーの要望 | https://github.com/anthropics/claude-code/issues/59400 |
| Windows の許可カードのキーの表示 | https://github.com/anthropics/claude-code/issues/56344 |
| 選択肢の並びとキー | https://github.com/anthropics/claude-code/issues/54842 |
| 見ていない許可カードが答えられた報告 | https://github.com/anthropics/claude-code/issues/102582 |
| Claude-Dictate-Hotkey | https://github.com/AweGuider/Claude-Dictate-Hotkey |
