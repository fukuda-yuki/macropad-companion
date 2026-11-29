# 07 Windows でほかのアプリを操作する手段

- Issue: [#7](https://github.com/fukuda-yuki/macropad-companion/issues/7)
- 調べた日: 2026-11-29
- 調べ方: Microsoft の公式ドキュメント（Win32 API と .NET）、Microsoft の開発者ブログ（The Old New Thing）、Electron と Chromium の公式ドキュメントを読んだ。PC ではまだ試していない
- 前提: [08](08-tech-stack.md) と D-018・D-008 の約束。C# と .NET 10 で作る（D-018 で D-007 の .NET Framework 4.8 から切り替えた。プルリクエスト #28）。キーボードのフックは使わず、パッドの F13〜F24 を `RegisterHotKey` で受ける。キーは対象アプリが前面にあるときだけ送る

## 結論

1. パッドのキーを受けた直後なら、ふつうの方法（`SetForegroundWindow`）でアプリを前に出せる見込み。ホットキーを受けたウィンドウは前面にする権利をもらえる、と Microsoft の開発者ブログにある。
2. 文字は、IME に左右されにくい Unicode の送り方（`SendInput` の `KEYEVENTF_UNICODE`）を第一にする。日本語 IME がオンでも崩れないかは、PC で確かめる。だめなら、IME をいったん切るか、貼り付けにする。
3. 入力欄へ移るには、UI Automation で入力欄を探してカーソルを移す。いちばん大きな不確かさは、.NET の UI Automation のクラスで Claude Desktop の中が見えるか。M2 の最初に PC で確かめる。

## 1. 4 つの操作の方式

#7 の完了の条件の「使う手段と予備の手段」です。どれも仮で、M2 の技術検証で確かめてから決めます。

| 操作 | 使う手段 | 予備の手段 | PC で確かめること |
|---|---|---|---|
| アプリを前に出す | パッドのキーを受けた処理の中で `SetForegroundWindow`。最小化されていれば元に戻してから | 起動していなければ起動する。前に出せなかったら知らせる | ホットキーから Claude Desktop と Copilot App を前に出せるか |
| 入力欄へ移る | UI Automation で入力欄を探し、カーソルを移す（`SetFocus`） | 入力欄のあたりをクリックして、マウスを元の位置に戻す。または、今の VIA と同じく Ctrl+Tab を 2 回送り、元のセッションに戻って入力欄にカーソルを戻す（セッションが 2 つ以上あるときだけ） | 入力欄が UI Automation で見つかるか。Copilot App は、入力欄の外で文字を打っても入力欄に入る（実機） |
| 文字を入れる | `SendInput` の Unicode | IME をいったん切ってから送る。貼り付け | 日本語 IME がオンのとき、`/effort high` と Enter が崩れずに効くか |
| キーを送る | `SendInput` の仮想キー | なし | 押したままの修飾キーが混ざらないか |

## 2. アプリを前に出す

### 2.1 Windows の制限

`SetForegroundWindow` で前に出せるのは、次の条件のときだけです（公式、[SetForegroundWindow](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setforegroundwindow)）。

- 次のすべてが必要: 呼ぶ側がデスクトップアプリである。前面のアプリが `LockSetForegroundWindow` で止めていない。メニューが開いていない
- 次のどれかが必要: 前面を守る時間が切れている。呼ぶ側が前面のプロセスである。前面のプロセスから起動された。前面のウィンドウがない。呼ぶ側が最後の入力を受けた。デバッグ中である
- 条件を満たしても拒否されることがある
- 拒否されると、前には出ず、タスクバーのボタンが点滅する

### 2.2 ホットキーを受けた直後なら前に出せる

- 登録したホットキーが押されると、常駐アプリは `WM_HOTKEY` と一緒に、前面を変える権利をもらえる。ホットキーの処理の中で `SetForegroundWindow` を呼べば、前面が変わる。原文: "If you call `SetForegroundWindow` from inside your hotkey handler, the foreground window will change according to your instructions."（報告、[Microsoft の開発者ブログ、2009](https://devblogs.microsoft.com/oldnewthing/20090226-00/?p=19013)）
- API の説明ページには、この権利のことは書かれていない（公式、[RegisterHotKey](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey)、[WM_HOTKEY](https://learn.microsoft.com/windows/win32/inputdev/wm-hotkey)）。
- ほかのアプリのウィンドウを前に出すときにも効くかは、ブログにも書かれていない（未確認）。2.1 の「呼ぶ側が最後の入力を受けた」に当たるので効く、と考えている（推測）。7 章の 4 で確かめる。
- → 常駐アプリは、`WM_HOTKEY` を受けたその処理の中で前に出す。あとでタイマーなどから呼ぶと、拒否されるおそれがある（推測）。
- 今の VIA の方法（Win+数字）は、タスクバーの並びに左右され、すでに前にあるアプリを最小化してしまう（実機、[00 の 2 章](00-starting-point.md#2-via-だけでやってみてわかった限界)）。常駐アプリなら、どちらも避けられる。

### 2.3 ウィンドウの探し方と、そのほかの場合

- 探し方: トップレベルのウィンドウを順に見て、プロセスの実行ファイル名が合い、表示されていて、タイトルがあるものを選ぶ（推測）。Electron のアプリは同じ名前のプロセスがいくつも動くが、ウィンドウを持つのはそのうちの 1 つの見込み（推測）。
- 最小化されているときは、元の大きさに戻してから前に出す（推測）。
- 起動していないときは起動する。起動のしかた（exe の場所、インストールの形）は #3 と #4 で調べる。
- 別の仮想デスクトップにあるとき: ウィンドウが前面になると、Windows はそのウィンドウの仮想デスクトップに切り替える。仮想デスクトップをプログラムから切り替えてはいけない（報告、[Microsoft の開発者ブログ、2017](https://devblogs.microsoft.com/oldnewthing/20171002-00/?p=97116)）。今の仮想デスクトップにあるかは `IsWindowOnCurrentVirtualDesktop` でわかる（公式、[API](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-ivirtualdesktopmanager-iswindowoncurrentvirtualdesktop)）。
- 別のモニターにあるとき: 特別な扱いは要らない見込み（推測）。

## 3. 前面のアプリを知る

- `SetWinEventHook` で `EVENT_SYSTEM_FOREGROUND`（前面のウィンドウが変わった）を受ける。`WINEVENT_OUTOFCONTEXT` を付けると、自分の関数はほかのプロセスに入り込まない。すべてのプロセスのイベントを受けられる。受ける側のスレッドにはメッセージループが要る。WinForms にはある（公式、[SetWinEventHook](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setwineventhook)）。
- イベントは遅れて届くことがあるが、順番は守られる（公式、同）。届いたときには、そのウィンドウがもう閉じていることもあるので、失敗に備える（報告、[Microsoft の開発者ブログ、2013](https://devblogs.microsoft.com/oldnewthing/20131202-00/?p=2503)）。
- これはキーボードのフックではなく、アクセシビリティのイベントの仕組み（公式、[WinEvents](https://learn.microsoft.com/windows/win32/winauto/winevents-overview)）。D-008 の「キーボードのフックを使わない」に反しない。
- プロセス名の取り方: `GetWindowThreadProcessId` でウィンドウからプロセスの番号を取り、`OpenProcess` で開き、`QueryFullProcessImageName` で実行ファイルのパスを取る。開くときの権利は `PROCESS_QUERY_LIMITED_INFORMATION` でよい（公式、[QueryFullProcessImageName](https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-queryfullprocessimagenamew)。組み合わせ方は上の 2013 年のブログ）。
- タイトルが変わったことは、前面のイベントでは届かない見込み（推測）。MVP はプロセス名で判定するので、困らない（[02 の 3 章](02-similar-tools.md#3-取り入れるもの)のとおり、プロセス名が基本）。
- 念のため、数秒ごとに前面のウィンドウを確かめ直すと、取りこぼしに強くなる（推測）。

## 4. 文字とキーを送る

### 4.1 SendInput

- キーは仮想キーで送る。Unicode の文字を送るときは `KEYEVENTF_UNICODE` を付け、仮想キーを 0 にする。対象には `VK_PACKET` というキーとして届き、文字に変わる。文字は前面のアプリに届く（公式、[KEYBDINPUT](https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-keybdinput)）。
- 送ったキーは、ユーザーのキー入力と混ざらずに続けて入る（公式、[SendInput](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-sendinput)）。
- **押したままのキーに注意。** 原文: "Any keys that are already pressed when the function is called might interfere with the events that this function generates"（公式、同）。たとえばユーザーが Ctrl を押していると、送った文字が Ctrl 付きになる（推測）。
  - → 常駐アプリが受けるキーは、修飾キーなしの F13〜F24 にする（#6 の方針と同じ）。送る前に修飾キーが押されていたら、離されるまで待つ（推測）。
- **管理者で動くアプリには送れない。** 送れるのは、同じかそれより低い権限のアプリだけ。送れなかったことは、戻り値でもエラーでもわからない（公式、同）。対象アプリはふつうの権限で動くので、困らない見込み。

### 4.2 日本語 IME

- 今の VIA のマクロは、日本語 IME がオンだと崩れるので、先頭で IME を切っている（実機、[00 の 2 章](00-starting-point.md#2-via-だけでやってみてわかった限界)）。
- `KEYEVENTF_UNICODE` の文字を IME がどう扱うかは、公式の文書に書かれていない。IME を通らずにそのまま入る見込みだが、PC で確かめる（推測）。→ #39 で確かめた（下の 4.2.1）。
- ほかのアプリの IME をオフにする公式の手段は見当たらない。
  - `ImmGetContext` は、ほかのプロセスのウィンドウには使えない（報告、[Microsoft Q&A](https://learn.microsoft.com/en-us/answers/a/1885356)。AI の回答で、確かとはいえない）。
  - IME のウィンドウに `WM_IME_CONTROL` の `IMC_SETOPENSTATUS` を送る方法は、Windows CE の文書にはあるが、デスクトップの文書の一覧には載っていない（公式、[WM_IME_CONTROL](https://learn.microsoft.com/windows/win32/intl/wm-ime-control)、[CE の IMC_SETOPENSTATUS](https://learn.microsoft.com/en-us/previous-versions/windows/embedded/ee491734(v=winembedded.80))）。使うなら、文書にない方法になる。
- 変換中でまだ確定していない文字は、入力欄にまだ入っていない（報告、[Microsoft の社員だった人のブログの保存版、2006](https://archives.miloush.net/michkap/archive/2006/03/11/549624.html)）。ユーザーが変換の途中で常駐アプリが文字を送ると、混ざるおそれがある（推測）。

#### 4.2.1 PC で確かめた結果（2026-11-29、#39）

実機。Windows 11、Microsoft IME、キー配列は日本語。[spikes/02-ui-actions](../../spikes/02-ui-actions/) のスクリプトが自分で開いた小さな窓（Windows の標準の入力欄）で試しました。Claude と Copilot の入力欄では、まだ試していません。

| 試したこと | IME オフ | IME オン（ひらがな） |
|---|---|---|
| 決まり文句を `KEYEVENTF_UNICODE` で入れる（英字、数字、記号、カタカナ、漢字） | 全部そのまま入った | カタカナの「テスト」だけが IME に取られ、未確定の「てすと」になった。英字、数字、記号、漢字は入った |
| ふつうのキー（仮想キー）で `abc` を打つ | `abc` が入った | 未確定の「あｂｃ」になった |
| そのあと Enter | 入力欄に Enter が届いた | Enter は変換の確定に使われ、入力欄には届かなかった |
| Unicode で入れたあとに Enter | 届いた | 届いた（未確定の文字がないとき） |

- IME のオンとオフは、`WM_IME_CONTROL`（`IMC_SETOPENSTATUS`）で、外から読んで変えられた。元にも戻せた。
- このことから、決まり文句を入れるときは、IME を一時的にオフにしてから入れ、終わったら元に戻すのが安全です（D-027、仮）。IME がオンのまま `KEYEVENTF_UNICODE` で入れると、カタカナが崩れることがある。
- Claude（Chromium）と Copilot（WebView2）の入力欄で同じになるかは、まだ確かめていない（#39 に残した）。

### 4.3 貼り付け（クリップボード）

- 文字をクリップボードに入れて Ctrl+V で貼り、元の中身に戻す方法。IME やキー配列に左右されない（推測）。
- Windows のクリップボードの履歴（Win+V）とクラウドへの同期に残さない形式がある（公式、[クリップボードの形式](https://learn.microsoft.com/windows/win32/dataxchg/clipboard-formats)）。
  - `ExcludeClipboardContentFromMonitorProcessing`: 中身は何でもよい。履歴と同期の両方から外れる
  - `CanIncludeInClipboardHistory`: 0 にすると履歴から外れる
  - `CanUploadToCloudClipboard`: 0 にすると同期から外れる
- 元の中身は、完全には戻せない。アプリ独自の形式があるため。履歴のサービスは非同期で、速い変化を取りこぼすことがある（報告、[Microsoft の開発者ブログ、2025](https://devblogs.microsoft.com/oldnewthing/20250508-00/?p=111162) と、その筆者のコメント）。
- → 予備の手段にする。使うときは、履歴に残さない形式を付ける。

### 4.4 UI Automation で値を入れる

- 入力欄が値を直接入れる仕組み（`ValuePattern`）に対応していれば、値を入れられる。ただし、Electron の入力欄はこれに対応していないことが多く、入れられてもアプリの中の状態とずれるおそれがある（推測）。→ 使わない。

## 5. UI Automation

### 5.1 Electron のアプリで使えるか

- Electron は、スクリーンリーダーなどの支援技術があると、アクセシビリティを自動で有効にする。アプリが自分で有効にする API もある（公式、[Electron](https://electronjs.org/docs/latest/tutorial/accessibility)）。ふつうの UI Automation のプログラムで有効になるかは、書かれていない（未確認）。
- Chromium は 138 版から、Windows で UI Automation にそのまま対応している（公式、[Chrome のブログ、2025-08](https://developer.chrome.com/blog/windows-uia-support-update)）。Claude Desktop の Electron が使う Chromium の版は未確認。
- Claude-Dictate-Hotkey は、UI Automation で Claude Desktop のボタンを名前で探して押している（報告、[00 の 3.5](00-starting-point.md#35-ui-automation)）。使える見込みは高い。
- FlaUI の FAQ には "Chrome does not provide accessibility by default" とあり、起動のオプション `--force-renderer-accessibility` で回避している（報告、[FlaUI FAQ](https://github.com/FlaUI/FlaUI/wiki/FAQ)、2022 年の記述で古い）。

### 5.2 .NET 10 での使い方

- 08 は、.NET に入っている UI Automation のクラス（`System.Windows.Automation`）を使う、としている。.NET 10 では、このクラスは WPF の部品に入っている。プロジェクトに WPF の参照（`UseWPF`）を足すと使える（実機、クラウドの Linux で試しにビルドした。要件 07 の 7 章）。部品は PC の .NET に入っているので、exe の隣に DLL を置かなくてよい。
- このクラスの説明ページは、最新の情報は Windows の UI Automation（COM の API）の文書を見るように、と書いている（公式、[.NET の UI Automation](https://learn.microsoft.com/dotnet/framework/ui-automation/ui-automation-overview)）。新しい Chromium の画面の中まで、この古いクラスで見えるかは確かめる必要がある（推測）。
- 見えなければ、Windows の UI Automation の COM の API を直接使う。.NET 10 からも COM として呼べる見込み。追加の DLL を置かずに exe 1 つにまとめられる見込み（推測、M2 で確かめる）。

### 5.3 探し方、速さ、見つからないとき

- 名前（Name）、AutomationId、種類（ControlType）で探す。名前は画面の言語で変わる（[00 の 3.5](00-starting-point.md#35-ui-automation)）ので、AutomationId があればそれを使う（推測）。
- 画面全体をたどって探すと遅い（推測）。見つけた要素を覚えておき、使う前に今も有効かを確かめる（推測）。速さの目安は M2 で測る。
- 見つからないときは、勝手に別の操作をせず、止まって知らせる（[02 の 3 章](02-similar-tools.md#3-取り入れるもの)のとおり）。
- 読むのはボタンや入力欄の名前だけにする。画面の文字は読まない（08 の約束）。

### 5.4 調べる道具

- Accessibility Insights for Windows（Microsoft の無料の道具）や、Windows SDK に入っている Inspect で、画面の要素の名前と種類を見られる。会社の PC に入れてよいかは確かめる。
- 何も入れなくても、Windows に入っている PowerShell 5.1 から `System.Windows.Automation` を呼べば、Claude Desktop の要素の一覧をファイルに書き出せる（推測）。これは 5.2 の「古いクラスで中まで見えるか」の確認にもなる。M2 の最初に試す候補にする。

## 6. そのほか

- **長押しの判定**（#6 の続き）: `RegisterHotKey` に `MOD_NOREPEAT` を付けなければ、キーを押し続けている間、キーの自動の繰り返しに合わせて `WM_HOTKEY` が何度も届く。付けると最初の 1 回だけになる（公式、[RegisterHotKey](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey)、[Microsoft の開発者ブログ、2017](https://devblogs.microsoft.com/oldnewthing/20171026-00/?p=97295)）。キーを離したことを知らせる仕組みは、どの文書にもない。
  - → 繰り返しが届かなくなったら、離したとみなせる（推測）。キーボードの設定で決まる「繰り返しが始まるまでの時間」より短い押し方は、長押しと見分けられない（推測）。#6 で検討する。
- **キーボードのフック**: D-008 で使わないと決めた。この調査でも、フックがなければできない操作は見つからなかった。

## 7. PC で確かめること（M2 の候補）

1〜3 は画面を読むだけです。4〜7 は Claude Desktop や Copilot App を前に出したり、文字を打ったりするので、所有者が PC を使っていないときに行い、終わったら元に戻します。

1. PowerShell で Claude Desktop の UI Automation の要素を書き出し、入力欄と許可カードのボタンが見えるか（Windows PowerShell 5.1 の .NET Framework のクラスで。常駐アプリが使う .NET 10 のクラスも同じ作りなので、結果は同じ見込み（推測））
2. Claude Desktop と Copilot App の実行ファイル名と、ウィンドウの数
3. Alt+Tab、クリック、Win+数字のどれで切り替えても、前面のイベントが届くか
4. F13 を受けて、Claude Desktop と Copilot App を前に出せるか。最小化されているとき、別の仮想デスクトップにあるとき
5. 入力欄に `SetFocus` でカーソルが入るか
6. 日本語 IME がオンのとき、`SendInput` の Unicode で `/effort high` と Enter を送って、崩れずに効くか
7. 修飾キーを押したままパッドのキーを押したとき、何が起きるか

## 8. ほかの Issue に回すこと

- #3: 入力欄と許可カードの UI Automation での名前。Claude Desktop の起動のしかた
- #4: Copilot App の実行ファイル名と起動のしかた
- #6: 長押しの判定（6 章）
- #8: UI Automation を .NET のクラスで使うか、COM の API を使うか（5.2）
- #10: アクションの種類（前に出す、入力欄へ移る、文字を入れる、キーを送る）と、失敗したときの動き
- #12: 入力欄に書きかけの文があると、`/effort` の文字がその文に混ざる。送る前に入力欄が空かを確かめるか、メニュー（Ctrl+Shift+I）から選ぶ方法と比べる
- #14: 前に出してから文字を送るまでの待ち時間などの速さの目安

## 出典

| 資料 | URL |
|---|---|
| SetForegroundWindow | https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setforegroundwindow |
| ホットキーと前面化（Microsoft の開発者ブログ、2009） | https://devblogs.microsoft.com/oldnewthing/20090226-00/?p=19013 |
| RegisterHotKey | https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey |
| WM_HOTKEY | https://learn.microsoft.com/windows/win32/inputdev/wm-hotkey |
| ホットキーの自動の繰り返し（同、2017） | https://devblogs.microsoft.com/oldnewthing/20171026-00/?p=97295 |
| 仮想デスクトップと前面（同、2017） | https://devblogs.microsoft.com/oldnewthing/20171002-00/?p=97116 |
| IsWindowOnCurrentVirtualDesktop | https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-ivirtualdesktopmanager-iswindowoncurrentvirtualdesktop |
| SetWinEventHook | https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setwineventhook |
| WinEvents の概要 | https://learn.microsoft.com/windows/win32/winauto/winevents-overview |
| 前面のプロセスを記録する例（同、2013） | https://devblogs.microsoft.com/oldnewthing/20131202-00/?p=2503 |
| QueryFullProcessImageName | https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-queryfullprocessimagenamew |
| SendInput | https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-sendinput |
| KEYBDINPUT | https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-keybdinput |
| WM_IME_CONTROL | https://learn.microsoft.com/windows/win32/intl/wm-ime-control |
| IMC_SETOPENSTATUS（Windows CE） | https://learn.microsoft.com/en-us/previous-versions/windows/embedded/ee491734(v=winembedded.80) |
| ほかのプロセスの ImmGetContext（Microsoft Q&A） | https://learn.microsoft.com/en-us/answers/a/1885356 |
| 変換中の文字（Microsoft の社員だった人のブログの保存版、2006） | https://archives.miloush.net/michkap/archive/2006/03/11/549624.html |
| クリップボードの形式 | https://learn.microsoft.com/windows/win32/dataxchg/clipboard-formats |
| クリップボードの履歴（同、2025） | https://devblogs.microsoft.com/oldnewthing/20250508-00/?p=111162 |
| Electron のアクセシビリティ | https://electronjs.org/docs/latest/tutorial/accessibility |
| Chromium の UI Automation 対応（Chrome のブログ） | https://developer.chrome.com/blog/windows-uia-support-update |
| FlaUI FAQ | https://github.com/FlaUI/FlaUI/wiki/FAQ |
| .NET Framework の UI Automation | https://learn.microsoft.com/dotnet/framework/ui-automation/ui-automation-overview |
| UI Automation のクラス（.NET の API の説明） | https://learn.microsoft.com/dotnet/api/system.windows.automation.automationelement |
