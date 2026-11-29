# 08 技術スタック

- Issue: [#8](https://github.com/fukuda-yuki/macropad-companion/issues/8)
- 調べた日: 2026-11-29（同じ日に、所有者の指定で .NET Framework 4.8 から .NET 10 に切り替えた。D-018）
- 調べ方: この PC の環境を読み取りで確認し、Microsoft の公式ドキュメントを読んだ。.NET 10 の exe の形は、クラウドの Linux で試しにビルドして確かめた

## 結論

1. 言語は C#（所有者の指定）。
2. .NET 10 の WinForms で作る。exe 1 つにまとめ、PC に入っている .NET 10 で動かす（フレームワーク依存の単一ファイル）。インストールと管理者権限は不要。起動時に何も展開しない。
3. .NET Framework 4.8 は使わない（所有者の指定）。.NET 10 をまるごと exe に詰める形（セルフコンテイン）も使わない。exe が 165 MB ほどになり、1 つにまとめると起動時に `%TEMP%\.net` へ展開するため（実機、公式）。無署名の exe が一時フォルダにファイルを落とす形は、誤検知の原因になりやすいと考える。
4. 入力はグローバルのキーボードフックを使わない。VIA から F13〜F24 を送り、RegisterHotKey で受ける。
5. 待ち受けは TcpListener で 127.0.0.1 だけにする。外部と通信しない。
6. 自動起動は HKCU の Run に、本人がトレイメニューで選んだときだけ入れる。
7. 署名はまだしない。証明書は有料なので、必要になったら相談する。

## なぜ .NET 10 か

所有者は .NET Framework 4.8 をやめ、.NET 10 にすると決めた（2026-11-29）。会社の PC にも、.NET 10 の SDK とランタイムが入っているため（所有者）。

| 方式 | 配布物 | 起動時の展開 | PC に要るもの | 判断 |
|---|---|---|---|---|
| .NET 10 + WinForms、フレームワーク依存の単一 exe | exe 1 つ（試しのビルドで約 200 KB、実機） | なし | .NET 10 のデスクトップ用ランタイム | **採用** |
| .NET 10、フレームワーク依存のフォルダ | exe、DLL、設定のファイルが数個 | なし | 同上 | 使わない。ファイルが分かれるだけで、得がない |
| .NET 10 セルフコンテイン単一 exe | exe（約 165 MB）と、WPF のネイティブの DLL 5 つ（実機） | 1 つにまとめると `%TEMP%\.net` に展開 | なし | 使わない |
| .NET Framework 4.8 + WinForms | exe 1 つ（数百 KB の見込み） | なし | Windows に入っている | 使わない（所有者の指定。D-007 は取り消し） |

- 「フレームワーク依存」は、PC に入っている .NET を使う形。「セルフコンテイン」は、.NET をまるごと exe に詰める形。
- .NET 10 は長期サポート（LTS）の版。2025-11-11 に出て、サポートは 2028-11-14 まで（[公式](https://dotnet.microsoft.com/en-US/platform/support/policy/dotnet-core)）。
- WinForms のアプリには、.NET のデスクトップ用ランタイム（.NET Desktop Runtime）が要る（[公式](https://learn.microsoft.com/en-us/dotnet/core/runtime-discovery/troubleshoot-app-launch)）。.NET の SDK には、このランタイムも含まれる（[公式](https://learn.microsoft.com/dotnet/core/install/windows)）。この PC には SDK 10.0.401 が入っている（実機）ので、動く見込み（推測）。
- 要るランタイムが PC にないと、exe は起動しない。足りない部品の名前と、入れるためのリンクを出す（公式、上のアプリ起動のページ）。
- フレームワーク依存の exe は、PC に入っている 10.0 の中で、いちばん新しい修正の上で動く（[公式](https://learn.microsoft.com/dotnet/core/versions/selection)）。.NET の修正は Microsoft Update でも届く（[公式](https://learn.microsoft.com/dotnet/core/install/windows)）。exe を作り直さなくても、.NET の修正が効く。
- 単一 exe には、アプリの DLL と、動かし方の設定（`runtimeconfig.json`、`deps.json`）が入る。DLL は、フォルダに展開せずにメモリーに読み込む。展開が起きるのは、ネイティブの部品を exe に入れたときだけ（[公式](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)）。試しのビルドでは、exe の中は DLL 2 つと設定 2 つだけで、ネイティブの部品はなかった（実機）。
- セルフコンテインの数字は、同じ試しのプロジェクトで測った（実機）。UI Automation のために WPF の参照を足すので、WPF のネイティブの DLL が exe の隣に残る。これも exe に入れると、起動時に `%TEMP%\.net` に展開する（公式、単一ファイルのページ）。
- WinForms と UI Automation は .NET 10 でも使える。UI Automation のクラス（`System.Windows.Automation`）は WPF の部品にあるので、プロジェクトに WPF の参照（`UseWPF`）も足す。WinForms の参照だけでは、コンパイルが通らなかった（実機）。部品は PC の .NET に入っているので、exe の隣に DLL を置かなくてよい。
- JSON は、.NET に入っている `System.Text.Json` で読む。コメントと、最後の要素のあとのカンマを読み飛ばす設定がある（[公式](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/invalid-json)）。外部のライブラリは要らない。
- C# の言語版は、.NET 10 の既定（C# 14）のまま使う（実機）。
- 試しのビルドの手順と結果は、[要件 07 の 7 章](../requirements/07-build-and-release.md#7-クラウドの-linux-で作るとき)に書く。

## 所有者の指定との違い

所有者の最初の指定は「何かが必要ならセルフコンテイン、依存なし」だった。2026-11-29 に、所有者は「.NET 10 でよい。会社の PC にも .NET 10 の SDK とランタイムが入っている」と決めた。そこで、.NET は PC に入っているものを使い、exe には詰めない。PC に .NET 10 があることが、動くための条件になる。

.NET 10 が入っていない PC で使うことになったら、次のどちらかにする。どちらにするかは、そのときに所有者と決める。

- その PC に .NET 10 のデスクトップ用ランタイムを入れる。PC の設定を変えることになるので、先に所有者に確かめる（AGENTS.md）
- セルフコンテインのフォルダ配布に切り替える。exe と DLL 群を置く形で、起動時の展開はない

## 入力の受け取り

- パッドのキーの大半は VIA に残す。アプリが受け持つキーだけを、VIA で F13〜F24 に割り当てる。
- 受け取りは `RegisterHotKey`（user32）にする。グローバルのキーボードフック（`WH_KEYBOARD_LL`）は使わない。フックはキーロガーと同じ仕組みに見えるため、誤検知と社内の審査で不利になる。
- 2 回押しは、同じキーの押下が 350 ミリ秒以内に 2 回来たかで判定する。長押しは、押下から一定時間で判定する案にする。ただし `RegisterHotKey` ではキーを離したことが取れないので、押している間だけの動作（音声入力など）に向くかは設計で決める。
- どのパッドから来たかは区別しない。F13〜F24 は通常のキーボードにないので、ほかのキーボードとぶつかる心配は小さい。

## 待ち受けと通知

- hooks の受け口は `TcpListener` で `127.0.0.1` のポートだけを待つ。1024 より大きいポートを使うので、待ち受けに管理者権限は要らない。
- 受け取るリクエストには、hooks を入れるときに作るトークンを付ける。ほかのプログラムやブラウザのページから、勝手に状態を変えられないようにする。トークンは起動ごとには変えない。変えると、そのたびに hooks の設定を書き換えることになるため（[05 の 4.2](05-agent-status.md#42-守り方)、D-010）。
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
- → #14 で、それぞれの約束の確かめ方（自動テスト、コードの点検、PC での確認）を決めた（[要件 06](../requirements/06-non-functional.md)）。

## まだ確かめていないこと

- 実際の exe の大きさ（M2 でビルドして測る）
- → #15 で、クラウドの Linux でもこの形の exe（.NET 10 の WinForms、exe 1 つ）をビルドできることを確かめた。試しの exe は約 200 KB だった（実機、[要件 07 の 7 章](../requirements/07-build-and-release.md#7-クラウドの-linux-で作るとき)）。Windows で動くかは M2 で確かめる
- Defender と SkySea がこの exe をどう扱うか。このセッションでは `Get-MpComputerStatus` と WMI がアクセス拒否で読めなかった（実機）
- SkySea のアプリ制御の有無と、未署名の exe を実行してよいかの社内ルール
- `RegisterHotKey` で F13〜F24 がパッドから届くか（[#6](https://github.com/fukuda-yuki/macropad-companion/issues/6)）
- 長押しを判定できるか（`RegisterHotKey` ではキーを離したことが取れない）
- 会社の PC に .NET 10 のデスクトップ用ランタイムが入っているか。PowerShell の `dotnet --list-runtimes` に `Microsoft.WindowsDesktop.App 10.0.` で始まる行があればよい。M2 の最初の試しの exe で、動くかと一緒に確かめる
