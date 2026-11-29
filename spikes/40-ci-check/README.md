# 40-ci-check（GitHub の Windows の環境での試し）

#40 の試作です。PC を使わずに、どこまで自動で確かめられるかを調べます。

- Linux でビルドした exe が、Windows で動くか
- GitHub の Windows の環境（`windows-latest`）で、画面の要る確かめ（キーの登録と受け取り、ウィンドウを前に出す、UI Automation でボタンを押す）が動くか

ワークフローは [.github/workflows/spike-ci-check.yml](../../.github/workflows/spike-ci-check.yml) です。Linux でビルドし、その exe を Windows の環境で動かします。結果は、実行の画面の「Summary」に表で出ます。

## 結果

2026-11-29、[実行の記録](https://github.com/fukuda-yuki/macropad-companion/actions/runs/46233346362)。Linux でビルドした exe を、`windows-latest` で動かした。

| 確かめたこと | 結果 |
|---|---|
| Windows の版 | Windows Server 2025 Datacenter（10.0.26100） |
| .NET | 10.0.15（デスクトップ用ランタイムは最初から入っていた） |
| 画面のあるセッションか | はい（セッション 2。入力のデスクトップも開けた） |
| F13〜F24 を修飾キーなしで登録 | 12 / 12 個 |
| `SendInput` の F13 がホットキーとして届くか | 届いた（190 ミリ秒） |
| 窓を前に出せるか | 出せた |
| UI Automation でボタンを見つけて押せるか | 押せた |

わかったこと: Windows の部分のテストは、Actions の Windows で動かせる（D-025）。ただし、ここで前に出したのは自分の窓だけ。ほかのアプリを前に出せるかは、PC で確かめる（#35）。
