# 02-ui-actions（画面の操作の試し）

PC で 1 回動かすスクリプトです。常駐アプリが Claude Desktop と Copilot App に対してしたい操作を、実際にやってみます。

- #32 UI Automation（画面の部品を名前で探して操作する Windows のしくみ）で、Claude の入力欄へ移る、メニューを開く、録音のボタンを押す
- #36 推論の強さを、Claude はメニューから、Copilot は Ctrl+Shift+8 / 9 で変える。今の段を読む
- #39 日本語入力（IME）がオンのときに、決まり文句が崩れずに入るか。Enter が変換の確定に食われないか

[docs/research/scripts/inspect-apps.ps1](../../docs/research/scripts/inspect-apps.ps1) は読むだけでした。こちらは押したり打ったりします。exe ではなく PowerShell のスクリプトなので、Releases には出しません。

## すること、しないこと

すること:

- Claude と Copilot を前に出し、入力欄にカーソルを移す
- モデルのボタンのメニューを開いて項目を読み、閉じる
- 推論の強さを一度変えて、元に戻す（`-AllowEffortChange` のときだけ）
- 録音のボタンを 1.5 秒だけオンにして、オフに戻す（`-AllowDictation` のときだけ）
- 空の入力欄に試しの文を入れて、消す（`-AllowTyping` のときだけ）
- 自分の小さな窓を開いて、IME のオンとオフで文字を入れる

しないこと:

- メッセージを送らない。Claude と Copilot では Enter を押さない
- 書きかけの文がある入力欄には入れない（送信ボタンが押せる状態なら、やめる）。自分が入れた文のほかは読まない（D-021）
- 応答の途中（停止ボタンが出ている）では、Esc を送らない
- 設定を変えない。変えた推論の強さ、IME の状態、Copilot の窓の位置、前にあった窓は、最後に戻す

記録は `%TEMP%\macropad-companion-check\ui-actions-<日時>.log` に残ります。モデルの名前やメニューの文字は入りますが、会話の文は入りません。

## 動かし方

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\ui-actions.ps1 -AllowEffortChange -AllowDictation -AllowTyping
```

一部だけ動かすときは `-Steps claude-find,claude-menu` のように選びます。手順の名前は、スクリプトの先頭にあります。

## 結果（2026-11-29、PC で 4 回動かした）

| Issue | 確かめたこと | 結果 |
|---|---|---|
| #32 | 入力欄を探してカーソルを移す | できた（0.2 秒で見つかり、0.3 秒で移った） |
| #32 | 録音のボタンを押して始め、もう一度押して止める | できた（`Toggle`）。録音した音が入力欄に文字で入った |
| #32 | 音声入力設定を開いて、キーの欄を探す | できなかった（スクリプトの押し方が合わない）。残り |
| #36 | Claude: モデルのボタン → 「エフォート」の欄 → 段を選ぶ | できた。選ばれている段も読めた。D-026 |
| #36 | Claude: Ctrl+Shift+E | モデルのメニューが開いた（推論の欄が直接開くのではない） |
| #36 | Copilot: Ctrl+Shift+8 / 9 の間隔 | 確かでない。セッションが動いていない状態で、表示が遅れて変わった。残り |
| #39 | 自分の窓の入力欄に、IME オンで Unicode の文字を入れる | カタカナが IME に取られた。IME をオフにすれば全部入った。D-027（仮） |
| #39 | Claude と Copilot の入力欄で同じことをする | 録音の文字が残っていたので、飛ばした。残り |

詳しくは [調査 03 の 4.2](../../docs/research/03-claude-desktop.md)、[調査 04 の 4.2](../../docs/research/04-copilot-app.md)、[調査 07 の 4.2.1](../../docs/research/07-windows-automation.md) にあります。

動かしてわかった、このスクリプトの直したところと注意:

- Windows PowerShell 5.1 は、BOM のない UTF-8 のファイルを日本語の文字コードとして読む。スクリプトは ASCII だけで書き、日本語は `\uXXXX` で書く。
- `-File` で動かすと、`-Steps a,b` が 1 つの文字列になる。スクリプトの中で分けるようにした。
- 推論の強さを元に戻す処理に不具合があり、1 回、Claude と Copilot の段が変わったままになった。直したうえで、こちらで元に戻した。
- 録音のボタンを押すと、部屋の音が入力欄に入る。次に試すときは、録音の後に入った文字を消す。ただし、PC のセッションの安全確認が、入力欄の文字を消す操作を止めることがある。その場合は所有者に消してもらう。
