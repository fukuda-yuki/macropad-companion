# 08 技術スタック

- Issue: [#8](https://github.com/fukuda-yuki/macropad-companion/issues/8)
- 調べた日: 2026-11-29
- 調べ方: この PC の環境を読み取りで確認し、Microsoft の公式ドキュメントを読んだ

## 結論

1. 言語は C#（所有者の指定）。
2. .NET Framework 4.8 の WinForms で、単一の exe を作る。インストールと管理者権限は不要。
3. .NET 10 のセルフコンテイン単一 exe は使わない。起動時にランタイムを `%TEMP%\.net` に展開する必要がある（公式）。無署名の exe が一時フォルダにファイルを落とす形は、誤検知の原因になりやすいと考える。
4. 入力はグローバルのキーボードフックを使わない。VIA から F13〜F24 を送り、RegisterHotKey で受ける。
5. 待ち受けは TcpListener で 127.0.0.1 だけにする。外部と通信しない。
6. 自動起動は HKCU の Run に、本人がトレイメニューで選んだときだけ入れる。
7. 署名はまだしない。証明書は有料なので、必要になったら相談する。

## なぜ .NET Framework 4.8 か

| 方式 | 配布物 | 起動時の展開 | 誤検知の心配 | この PC で使えるか |
|---|---|---|---|---|
| .NET Framework 4.8 + WinForms | exe 1 つ（数百 KB の見込み） | なし | 低い | 入っている（実機） |
| .NET 10 セルフコンテイン単一 exe | exe 1 つ（100 MB 級、未計測） | `%TEMP%\.net` に展開 | 高い | SDK 10.0.401 がある（実機） |
| .NET 10 セルフコンテインのフォルダ | exe と DLL 群 | なし | 中くらい | 同上 |

- .NET Framework 4.8 は、Windows 10 の 2019 年 5 月の更新（May 2019 Update）と、それ以降の Windows 10 に含まれる（[公式](https://learn.microsoft.com/en-us/dotnet/framework/deployment/deployment-guide-for-developers)）。
- この PC の `Release` は 534296 で、公式の 4.8.1 の値（533325）より新しい。4.8.1 以降が入っていると読める（実機、[公式の値の表](https://learn.microsoft.com/en-us/dotnet/framework/deployment/deployment-guide-for-developers)）。
- .NET 10 の単一 exe は、ネイティブのランタイムを同梱するために `IncludeNativeLibrariesForSelfExtract` を true にする。このとき、起動時に `%TEMP%\.net` の下へ展開する（[公式](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)）。
- WinForms と UI Automation は .NET Framework 4.8 でも使える。UI Automation のクライアントは `UIAutomationClient.dll` と `UIAutomationTypes.dll` にある（[公式](https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/ui-automation-overview)）。GAC から参照するので、exe の隣に DLL を置かなくてよい（ビルド設定で CopyLocal を false にする）。
- C# の言語版は `latest` を指定する。4.8 にない API（`System.Text.Json` など）は使わない。JSON は `DataContractJsonSerializer` か、小さな自前の読み取りで扱う。

## 所有者の指定との違い

所有者は「何かが必要ならセルフコンテイン、依存なし」と指定した。ここでは、.NET 10 を exe に固める代わりに、Windows に最初から入っている .NET Framework 4.8 を使う。追加で入れるものがないという目的は満たす。

厳密なセルフコンテイン（OS の部品にも頼らない）が必要になったら、.NET 10 のフォルダ配布に切り替える。単一 exe にこだわると、起動時の展開が付くため。

## 入力の受け取り

- パッドのキーの大半は VIA に残す。アプリが受け持つキーだけを、VIA で F13〜F24 に割り当てる。
- 受け取りは `RegisterHotKey`（user32）にする。グローバルのキーボードフック（`WH_KEYBOARD_LL`）は使わない。フックはキーロガーと同じ仕組みに見えるため、誤検知と社内の審査で不利になる。
- 2 回押しは、同じキーの押下が 350 ミリ秒以内に 2 回来たかで判定する。長押しは、押下から一定時間で判定する案にする。ただし `RegisterHotKey` ではキーを離したことが取れないので、押している間だけの動作（音声入力など）に向くかは設計で決める。
- どのパッドから来たかは区別しない。F13〜F24 は通常のキーボードにないので、ほかのキーボードとぶつかる心配は小さい。

## 待ち受けと通知

- hooks の受け口は `TcpListener` で `127.0.0.1` のポートだけを待つ。1024 より大きいポートを使うので、待ち受けに管理者権限は要らない。
- 受け取るリクエストには、起動ごとに作るトークンを付ける。ほかのプロセスから勝手に状態を変えられないようにする。
- 通知は WinForms の `NotifyIcon` のバルーンにする。トースト通知はまず使わない。

## 誤検知を避けるための約束

- グローバルのキーボードフック（`WH_KEYBOARD_LL`）を使わない。使うのは `RegisterHotKey` だけ。
- キー入力を記録しない。設定したキーの押下だけを見て、文字は保存しない。送る文字は設定ファイルにあるものだけにする。
- キー送信は、対象アプリが前面にあるときだけ行う。画面の文字を読んで保存しない。UI Automation で読むのは、対象アプリのボタンや入力欄の名前だけにする。
- hooks で届くプロンプトの中身は保存しない。状態の判定に必要な項目だけを使う。
- 管理者権限を要求しない（`asInvoker`）。サービス、ドライバー、タスクスケジューラを使わない。
- 隠れた常駐をしない。自動起動はトレイメニューで本人が選んだときだけ。
- 外部と通信しない。待ち受けは 127.0.0.1 だけで、トークンで確認する。
- 単一 exe。パッカーや難読化を使わない。バージョン情報とアイコンを入れる。
- 配布前に Windows Defender のスキャンと、会社の PC での実行を確かめる。止められたら Microsoft に誤検知の報告を出す。署名が要るなら相談する。

## まだ確かめていないこと

- 実際の exe の大きさ（M2 でビルドして測る）
- → #15 で、クラウドの Linux でもこの形の exe（.NET 10 の WinForms、exe 1 つ）をビルドできることを確かめた。試しの exe は約 200 KB だった（実機、[要件 07 の 7 章](../requirements/07-build-and-release.md#7-クラウドの-linux-で作るとき)）。Windows で動くかは M2 で確かめる
- Defender と SkySea がこの exe をどう扱うか。このセッションでは `Get-MpComputerStatus` と WMI がアクセス拒否で読めなかった（実機）
- SkySea のアプリ制御の有無と、未署名の exe を実行してよいかの社内ルール
- `RegisterHotKey` で F13〜F24 がパッドから届くか（[#6](https://github.com/fukuda-yuki/macropad-companion/issues/6)）
- 長押しを判定できるか（`RegisterHotKey` ではキーを離したことが取れない）
