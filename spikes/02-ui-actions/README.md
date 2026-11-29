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

## 結果

PC で動かしたあとに書きます。
