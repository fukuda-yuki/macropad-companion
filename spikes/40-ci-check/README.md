# 40-ci-check（GitHub の Windows の環境での試し）

#40 の試作です。PC を使わずに、どこまで自動で確かめられるかを調べます。

- Linux でビルドした exe が、Windows で動くか
- GitHub の Windows の環境（`windows-latest`）で、画面の要る確かめ（キーの登録と受け取り、ウィンドウを前に出す、UI Automation でボタンを押す）が動くか

ワークフローは [.github/workflows/spike-ci-check.yml](../../.github/workflows/spike-ci-check.yml) です。Linux でビルドし、その exe を Windows の環境で動かします。結果は、実行の画面の「Summary」に表で出ます。

## 結果

（ワークフローが動いたら書く）
