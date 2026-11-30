# 07 ビルド・配り方・更新・動作の確かめ方

- Issue: [#15](https://github.com/fukuda-yuki/macropad-companion/issues/15)
- 書いた日: 2026-11-29
- 状態: 決定（D-016。配るのは所有者だけ: D-022）。配る形と署名は、会社のルールを確かめてから所有者が決める（9 章）
- 前提: D-018（.NET 10 の exe 1 つ。D-007 を置き換えた。プルリクエスト #28）、D-008、[08 の技術スタック](../research/08-tech-stack.md)。[#5 の調査](../research/05-agent-status.md)（hooks の入れ方）も使う。要件 [02](02-config.md)（設定）、[03](03-profile-switching.md)（プロファイル）、[04](04-effort-stepping.md)（推論の強さ）、[06](06-non-functional.md)（非機能要件）も使う

## 結論

1. ビルドは GitHub Actions（GitHub の上でビルドやテストを自動で動かす仕組み）の Windows の環境で行い、できた exe を GitHub の Releases（配るファイルを置く場所）に置く。配るのは exe 1 つだけにする。署名は MVP ではしない（おすすめ。所有者が決める）。
2. 入れるときは、exe をフォルダに置いて起動するだけ。hooks とサインインのときの起動は、タスクトレイのメニューで本人が選んだときだけ入れ、外すメニューも持つ。更新は、手で exe を入れ替える。
3. 確かめる場所は 3 つ。クラウドの Linux（中の判断のテスト）、GitHub Actions の Windows（exe のビルドと Windows の部分のテスト）、所有者の PC（手順書）。クラウドの Linux で .NET 10 の exe 1 つ（約 200 KB）がビルドできることは、ここで確かめた（実機）。

## 1. MVP を PC に入れて試すまでの流れ

最初から最後までの流れを、次の表にまとめる。それぞれの詳しいことは、2 章から書く。

| 順 | すること | する人 |
|---|---|---|
| 1 | main に入った変更を、GitHub Actions がビルドしてテストする | 自動 |
| 2 | 版の印（タグ。例: `v0.1.0`）を付ける。Actions が exe を作り、Releases に置く。`v0.x.y` は試しの版（プレリリース）、`v1.0.0` からは正式版で、GitHub の「Latest」（いちばん新しい版）になる（#90）。説明には、マージしたプルリクエストの一覧が自動で付く。最初の版は、所有者に確かめてから作る | エージェント |
| 3 | Releases のページから exe を落とし、`%LOCALAPPDATA%\Programs\macropad-companion\` に置く | 所有者 |
| 4 | exe をダブルクリックする。SmartScreen の画面（「Windows によって PC が保護されました」）が出たら、「詳細情報」を押してから「実行」を押す（3.2） | 所有者 |
| 5 | タスクトレイのメニューで、hooks を入れる。サインインのときに起動したければ、それも選ぶ（4.2、4.3） | 所有者 |
| 6 | VIA で、今のパッドの割り当てをファイルに保存する。そのあと、常駐アプリが受け持つキーを F13〜F24 に変える（[要件 01 の 2 章と 3 章](01-use-cases.md#2-via-に残すものと常駐アプリに移すもの)） | 所有者（頼まれたら、エージェントが computer use で行う） |
| 7 | 手順書（6 章）に沿って確かめ、結果を Issue に書く | 所有者か、許されたエージェント |
| 8 | 問題がなければ、試しの版を正式な版にする | エージェント |

やめたいときは、メニューで hooks を外し、常駐アプリを終わらせる。そのあと、表の 6 で保存した割り当てを、VIA で読み込む（4.5）。

## 2. ビルド

### 2.1 ビルドする場所と時機

- GitHub Actions の Windows の環境（`windows-latest`）でビルドする。公開のリポジトリでは、無料で、使う量の上限もない（公式、[GitHub-hosted runners](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)）。
- `windows-latest` は、2025 年 9 月に Windows Server 2022 から 2025 に移る予定だった（公式、[移行の予告](https://github.blog/changelog/2025-07-31-github-actions-new-apis-and-windows-latest-migration-notice/)）。移ったかは確かめていない（推測では移った）。
- 時機:

| 時機 | すること |
|---|---|
| プルリクエストを出したとき、main に入ったとき | ビルドとテスト（5 章） |
| タグを付けたとき | ビルドとテストのあと、Releases に試しの版を置く |

- Actions の Windows の環境は、管理者として動き、ユーザーアカウント制御（UAC）が切ってある（公式、同）。このため、「管理者でなくても動くか」のような権限に関わることは、Actions では確かめられない。PC で確かめる（6 章）。

### 2.2 プロジェクトの形

- SDK 形式のプロジェクトで、.NET 10 の Windows 向け（`net10.0-windows`）にビルドする。WinForms の参照（`UseWindowsForms`）に加えて、UI Automation のクラスのために WPF の参照（`UseWPF`）も足す（[08](../research/08-tech-stack.md)、実機）。Linux でもビルドできるように、`EnableWindowsTargeting` を true にする（公式、[NETSDK1100](https://learn.microsoft.com/en-us/dotnet/core/tools/sdk-errors/netsdk1100)）。ビルドに要る Windows 向けの部品は、ビルドの道具が NuGet（.NET の部品の配布の場所）から自動で取ってくる（実機、7 章）。参照用の部品はビルドのときだけ使い、exe には入らない。
- exe に入れるもの:
  - アイコンと版の情報（[08 の約束](../research/08-tech-stack.md#誤検知を避けるための約束)）
  - マニフェスト（exe の動かし方の宣言）: 管理者の権限を求めない `asInvoker` と、Windows 10 以降で動くという宣言
- モニターごとの拡大率（`PerMonitorV2`）は、マニフェストではなく、プロジェクトの設定 `ApplicationHighDpiMode` で決める。起動したときにこの設定を使うコードが自動でできる（公式、[.NET Desktop SDK の設定](https://learn.microsoft.com/dotnet/core/project-sdk/msbuild-props-desktop)、実機、7 章）。マニフェストで決める方法は、今は勧められていない（公式、[Windows Forms の高 DPI 対応](https://learn.microsoft.com/dotnet/desktop/winforms/high-dpi-support-in-windows-forms)）。
- exe 1 つにするために、フレームワーク依存（PC に入っている .NET を使う形）の単一ファイルで出力する（`PublishSingleFile=true`、`SelfContained=false`、`RuntimeIdentifier=win-x64`）。動かし方の設定（`runtimeconfig.json`、`deps.json`）も exe の中に入る（公式、[単一ファイル](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)）。デバッグ情報も exe の中に入れる（`DebugType=embedded`）。こうすると、出力は exe だけになる（実機、7 章）。.NET Framework のときの設定ファイル（`.exe.config`）も作らない。
- exe は、PC に入っている .NET 10 のデスクトップ用ランタイムで動く（D-018）。PC にないと起動せず、足りない部品と、入れるためのリンクを出す（公式、[08](../research/08-tech-stack.md)）。
- 外の部品（ライブラリ）は exe に入れない（08、要件 02 の 9 章）。テストの部品（MSTest）は、テストのプロジェクトだけで使う。

フォルダの分け方:

| 場所 | 中身 | 動く場所 |
|---|---|---|
| `src/MacropadCompanion.Core/` | Windows に頼らない判断。設定の読み込みと検証、割り当ての選び方、プロファイルの選び方、推論の段、状態の判定、承認の決まり | どこでも（`net10.0`） |
| `src/MacropadCompanion/` | Windows の部分。タスクトレイ、`RegisterHotKey`、`SendInput`、UI Automation、hooks の受け口、照明。Core は別の DLL のまま参照し、単一ファイルにするときに exe の中へ入る | Windows（`net10.0-windows`） |
| `tests/MacropadCompanion.Core.Tests/` | Core のテスト | Linux と Windows |
| `tests/MacropadCompanion.Windows.Tests/` | Windows の部分のテストと、決まりの点検 | Windows |
| `tests/Fakes/` | 偽のエージェント（決まった hooks の要求を送るプログラム）と、偽の対象アプリ（決まった名前の部品を持つウィンドウ） | Windows |

- Core は別の DLL（`net10.0`）にして、ふつうに参照する。単一ファイルにすると Core の DLL も exe の中に入るので、exe 1 つのままになる（実機、7 章）。テストのプロジェクトも、Core をそのまま参照できる。

### 2.3 版の番号

- `0.1.0` から始め、MVP の間は `0.x.y` にする。
- タグ（`v0.1.0`）の番号を、Actions が exe の版の情報に入れる。exe と Releases で版がずれないようにするため。
- 常駐アプリは、タスクトレイのメニューと点検の画面（要件 06 の 3.4）に版を出す。

## 3. 配り方

### 3.1 配る形

| 形 | 中身 | 判断 |
|---|---|---|
| exe 1 つ | Releases に exe を置く。落として、フォルダに置くだけ | **おすすめ**。PC に入っている .NET 10 で動くので、ほかに入れるものがない（D-018） |
| zip | exe を zip に入れて置く | 使わない。開く手間が増えるだけで、守りは増えない（推測） |
| インストーラー | 入れる場所、スタートメニュー、アンインストールの登録を作る | MVP では作らない。作る量が増える。exe 1 つなら、インストーラーがなくても入れられる |
| winget | Windows のパッケージの仕組みで配る | MVP では使わない。公開の一覧に載せる手続きが要る |
| MSIX（Windows のアプリのパッケージ） | Microsoft Store から配ると、署名は無料（公式、[コード署名の選び方](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options)） | MVP では使わない。Store の審査が要る。パッケージのアプリは、`%APPDATA%` に書いたファイルが別の場所に移されることがあり、所有者が設定ファイルを直接開く形と合わない（推測） |

- 予備の手段: 所有者の PC には .NET SDK 10 が入っている（[08](../research/08-tech-stack.md)、実機）。会社のネットワークで exe を落とせないときは、PC でソースからビルドする道もある。ただし、PC でコマンドを動かすことになるので、使う前に所有者に確かめる。

### 3.2 署名と SmartScreen

SmartScreen は、ダウンロードしたプログラムを、評判（多くの PC で問題なく使われた実績）で調べる Windows の仕組み（公式、[SmartScreen の評判](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation)）。

- 署名のない exe では、「Windows によって PC が保護されました」が出る。本人が「実行」を選ぶと動く。会社の設定で、先に進めなくすることもできる（公式、同）。
- 署名がないと、評判は版ごとにゼロから始まる（公式、同）。つまり、更新のたびに同じ画面が出る見込み。
- Windows 11 のスマート アプリ コントロールが有効な PC では、評判のない、署名のない exe は止められる。これはダウンロードしたファイルかどうかに関係なく調べる（公式、同）。所有者の PC で有効かを確かめる（6 章）。

署名の選び方（費用と条件は、どれも公式、[コード署名の選び方](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options)、2026-11-10 更新の版）:

| 案 | 費用 | SmartScreen | 判断 |
|---|---|---|---|
| 署名しない | 無料 | 上のとおり、毎回「実行」を選ぶ | **MVP ではこれ（おすすめ）**。使うのは所有者だけなので |
| Azure Artifact Signing（旧 Trusted Signing） | 月 9.99 ドルほど | 署名しても、評判がたまるまでは警告が出る | 使えない。個人で申し込めるのは、アメリカとカナダの人だけ |
| OV 証明書 | 年 150〜300 ドルほど。鍵はハードウェアのトークンなどに入れる決まり | 評判がたまるまでは警告が出る | 会社のルールで署名が要るとわかったときの候補 |
| EV 証明書 | 年 400 ドル以上 | 2024 年から OV と同じ。すぐには警告が消えない | 使わない |
| 自分で作った証明書 | 無料 | 公式では、開発中の試しと、会社が管理する PC だけに向く | 使わない。PC に証明書を入れる（PC の設定を変える）ことにもなる |
| SignPath Foundation | 条件を満たすオープンソースのプロジェクトは無料（同じページで紹介） | 未確認 | 条件を調べてから。ライセンスは 2026-12-01 に MIT に決めた（D-049） |

- 署名にはお金がかかるので、所有者が決める（08）。会社のルールの確認（要件 06 の 4.2）のあとで決めるのがよい。

### 3.3 公開のリポジトリ

- 所有者は、このリポジトリを公開で作った。公開なら、Releases からサインインなしで落とせる。Actions も無料で使える（公式、2.1）。
- 公開なので、リポジトリに個人の情報（ユーザー名の入ったパス、アカウント名など）を書かない（[docs/README.md](../README.md) の決まり）。
- 非公開にするかは、所有者が決める。非公開にすると、Actions は無料の分を使い切ったあと有料になり（公式、2.1）、落とすときにサインインが要る。

## 4. 入れ方、外し方、更新

### 4.1 入れる

- exe を `%LOCALAPPDATA%\Programs\macropad-companion\` に置く（要件 06 の 4.1）。常駐アプリは、自分で自分をほかの場所へ写さない。自分を別の場所へ写して動き続けるプログラムは、ウイルスと同じ動きに見えやすい（推測）。
- 落としたら、Releases に書いた SHA-256 の値（ファイルの中身から計算する値。同じなら中身も同じ）と、PowerShell の `Get-FileHash` の値が同じかを見る。しなくても使える。
- 最初に起動したとき、常駐アプリは設定のフォルダとサンプルの設定を作る（要件 02 の 8 章）。
- PC に .NET 10 のデスクトップ用ランタイムが要る。.NET の SDK に含まれていて、会社の PC には SDK が入っている（所有者、公式、[08](../research/08-tech-stack.md)）。入っていない PC では、exe を起動すると、足りない部品と入れるためのリンクが出る（公式）。その PC で使うかは、所有者と決める（08 の「所有者の指定との違い」）。

### 4.2 サインインのときの起動

- タスクトレイのメニューで本人が選んだときだけ、`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` に入れる（08、D-008）。スタートアップのフォルダとタスク スケジューラは使わない。
- メニューの項目は「サインインのときに起動する」で、入っていると印が付く。外すのも、同じ項目で行う（作った。#87、D-050）。
- タスクマネージャーの「スタートアップ アプリ」で止めたときは、Windows がその印を別の場所（`...\Explorer\StartupApproved\Run`）に書く。常駐アプリは、その印があれば止まっているとみなす。メニューで選び直すと、その印も消して、起動するようにする。
- exe の場所を変えたら、メニューで入れ直す。古い場所を指したままになるため。

### 4.3 hooks を入れる、外す

入れる中身は #5 の調査の 4.3 のとおり。常駐アプリが、次の手順で入れる。

1. 本人が、タスクトレイのメニューで「Claude の hooks を入れる」を選ぶ。
2. 常駐アプリは、足すもの（イベントの一覧、URL、書き換えるファイル）を画面に出す。本人が「入れる」を押したときだけ進む。
3. 今の `%USERPROFILE%\.claude\settings.json` を、同じフォルダの `settings.json.macropad-companion.bak` に写す。写しは 1 つだけで、次に書き換えるときに上書きする。
4. 一時ファイルに書いてから、置き換える。ほかのツールの hooks は残す。`settings.json` が壊れていたら、触らずに知らせる。
5. 書いたあとに読み直して、入ったことを確かめる。

- 外すときは「Claude の hooks を外す」を選ぶ。自分の分（URL のパスが `/macropad-companion/` のもの）だけを消す。
- 起動したときに、hooks が入っているか、トークンが合っているか、古い版の中身でないかを確かめる。本人が入れた hooks のトークンかポートが合わなければ、自分の hooks だけを書き直す（D-036 で変えた。写しは残す）。hooks が入っていなければ足さない（#96 で、入っているかの見分け方を直した）。
- 写しには、元のファイルの中身がそのまま入る。元のファイルに秘密の値（環境変数の API キーなど）があれば、写しにも入る。そこで写しは、常駐アプリのフォルダではなく、元のファイルの隣に置く。常駐アプリのフォルダは、困ったときに人に見せることがあるため。これは D-015 の「保存するファイルに中身を書かない」の例外にする。中身を読んで、ほかの場所やログに書くことはしない。
- 手で書く方法は用意しない。人がトークンを写すと、クリップボードの履歴などに残るおそれがあるため（推測）。
- Copilot App: #37 で、`%USERPROFILE%\.copilot\hooks\` の hooks が App で動くとわかったら、そこに常駐アプリの分のファイルを 1 つ置く。外すときは、そのファイルを消す。

### 4.4 更新する

- MVP では、常駐アプリは更新を確かめない（D-015）。新しい版を出したら、エージェントが所有者に知らせる。
- 入れ替え方: タスクトレイのメニューで常駐アプリを終わらせる。同じ場所の exe を、新しいものに入れ替える。起動する。同じ場所なので、設定、hooks、サインインのときの起動は、そのまま使える。
- .NET 10 の修正（セキュリティの修正など）は、PC の .NET に入る。常駐アプリを作り直さなくても、その修正の上で動く（公式、[08](../research/08-tech-stack.md)）。.NET 10 のサポートは 2028-11-14 まで（公式）。それより前に、新しい版の .NET へ移す。
- hooks の中身が変わる版では、起動したときに「hooks を入れ直してください」と知らせる。Releases の説明にも書く。
- 戻すとき: 前の版の exe を Releases から落として、入れ替える。常駐アプリは所有者の設定ファイルを書き換えないので（要件 02 の 8 章）、前の版でも同じ設定を読める。ただし、新しい版で足した項目は、前の版では知らない項目として誤りになる（要件 02 の 8 章）。その項目を消す。
- 常駐アプリは、自分で自分を書き換えない。

### 4.5 外す（アンインストール）

タスクトレイのメニューの「アンインストールの準備」で、次を順に行う（作った。#87、D-050。Copilot の hooks は #37 で入れることになったときに足す）。

1. Claude と Copilot の hooks から、自分の分を消す（4.3）。
2. サインインのときの起動を消す（4.2）。
3. 設定とログも消すかを聞く。既定は残す。
4. 常駐アプリを終わらせ、exe のあるフォルダを開く。exe は本人が消す。常駐アプリは自分を消さない。自分を消すプログラムも、誤検知のもとになりやすい（推測）。

| 場所 | 中身 | アンインストールで |
|---|---|---|
| `%USERPROFILE%\.claude\settings.json` の中の自分の hooks | Claude の hooks | 消す |
| `%USERPROFILE%\.copilot\hooks\` の自分のファイル | Copilot の hooks（#37 で使うと決めたとき） | 消す |
| `HKCU\...\Run` の自分の値 | サインインのときの起動 | 消す |
| `%APPDATA%\macropad-companion\state.json`、`secret.json` | 推論の段の覚え、トークン | 消す。hooks を外せば、トークンは要らない |
| `%APPDATA%\macropad-companion\config.jsonc`、`app-settings.json`、`config.schema.json` | 設定と決まり文句 | 聞く。既定は残す |
| `%USERPROFILE%\.claude\settings.json.macropad-companion.bak` | `settings.json` の写し | 聞く。既定は残す |
| `%LOCALAPPDATA%\macropad-companion\logs\` | ログ | 聞く。既定は残す |
| `%LOCALAPPDATA%\Programs\macropad-companion\` | exe | 本人が消す |
| パッド | VIA の割り当て | 常駐アプリは触らない。戻すなら、1 章の 6 で保存した割り当てを VIA で読み込む |

### 4.6 PC を替える

設定は `%APPDATA%\macropad-companion\` の 1 つのフォルダにまとめてある（D-024）。新しい PC では、次の順に行う。

1. 古い PC のタスクトレイのメニューで「設定のフォルダを開く」を選び、フォルダごと写す（USB メモリ、OneDrive など）。VIA で保存したパッドの割り当ても、同じフォルダに入れておくとよい。
2. 新しい PC に .NET 10 のデスクトップ用ランタイムがあるかを確かめ、exe を置く（4.1）。
3. 写したフォルダを、新しい PC の `%APPDATA%\macropad-companion\` に置いてから、常駐アプリを起動する。
4. タスクトレイのメニューで、hooks を入れ直す（4.3）。hooks は PC ごとの Claude Code の設定に入るので、フォルダを写しても付いてこない。`secret.json` と `state.json` は写さない。新しい PC で、アプリが新しいトークンを作る（[入れ方](../install.md)の 3 章と同じ。#103）。
5. サインインのときに起動したければ、選び直す（4.2）。

- パッドの割り当ては、パッドの中に残る。パッドを新しい PC につなげば、そのまま使える。
- 記録（`%LOCALAPPDATA%\macropad-companion\logs\`）は写さなくてよい。

## 5. 自動で確かめる範囲

| 場所 | 動かすもの | 時機 |
|---|---|---|
| クラウドの Linux（エージェントが作業する場所） | exe のビルドが通るか。Core のテスト | 変えるたび |
| GitHub Actions の Windows | exe のビルド。Core と Windows の部分のテスト。決まりの点検 | プルリクエスト、main への変更、タグ |
| 所有者の PC | 6 章の手順書 | 版を作ったあと、正式な版にする前 |

テストの中身（ほかの要件から回ってきたもの）:

| テスト | 中身 | どこから |
|---|---|---|
| 設定 | 同じサンプルの設定を、中の検証と JSON Schema の両方に通し、結果が同じか | 要件 02 の 9 章 |
| 割り当て | 共通の割り当てとプロファイルごとの割り当ての選び方 | 要件 02 |
| プロファイル | 前面の判定と、場合ごとの動き。ウィンドウの情報は偽のものを渡す | 要件 03 |
| 推論の段 | 速く回したときの間引き、端の動き、読み直し | 要件 04 |
| 状態と承認 | 偽のエージェントで hooks の要求を送り、状態の判定と承認の決まりを確かめる | #5 の調査、要件 06 の 2.4 |
| hooks の受け口 | トークン、`Host`、`Content-Type` の違う要求と、`Origin` の付いた要求を捨てるか。ポートがふさがっているとき | 要件 06 の 2.2 |
| ログ | 目印の文字が、ログと保存するファイルのどこにも出ないか | 要件 06 の 2.3 |
| 決まりの点検 | 使ってはいけない関数と、外へつなぐ部品がないか。exe にアイコン、版の情報、マニフェストがあるか | 要件 06 の 2.1、2.5、4.2 |
| 画面の部品 | 偽の対象アプリで、部品が見つからないときに、キーを送らずに止まって知らせるか | 要件 06 の 3.3 |
| hooks を入れる・外す | 偽の `settings.json` で、ほかのツールの hooks が残るか。壊れたファイルに触らないか。外したあと元に戻るか | 4.3 |

- 画面が要るテスト（ウィンドウへのキーの送信、UI Automation、`RegisterHotKey`）が、GitHub の Windows の環境で動くかはわからない。GitHub の説明には、画面のあるセッションがあるかが書かれていない（公式、2.1）。ほかの CI で、自分で用意した PC に画面のセッションを作ってから、画面のテストを動かした報告はある（報告、[CI でデスクトップのテストを動かした例](https://sep.com/blog/executing-windows-desktop-app-system-tests-in-ci/)）。M2 で小さく試し（#40）、動かなければ PC での確認に回す。
- **2026-11-29 に試した結果（#40、[spikes/40-ci-check](../../spikes/40-ci-check/)）**: `windows-latest`（Windows Server 2025、版 10.0.26100）で、画面の要る 4 つの確かめがすべて通った。F13〜F24 の 12 個を修飾キーなしで登録できた。`SendInput` で送った F13 が、190 ミリ秒でホットキーとして届いた。自分の窓を前に出せた。UI Automation でボタンを見つけて押せた。実行は画面のあるセッション（セッション 2）だった（実機）。そのため、Windows の部分のテストは Actions の Windows で動かす（D-025）。ほかのアプリ（Claude、Copilot）が要る確かめは、Actions では行えないので PC で行う。
- Actions は管理者として動くので（2.1）、権限に関わることは PC で確かめる。たとえば、UAC の確認が出ないこと。管理者の権限で動くアプリには、常駐アプリからキーを送れない（#7 の調査の 4.1）。Actions ではすべてが管理者で動くので、この違いが見えない。

## 6. PC で確かめる

- 手順書は `docs/checks/pc-checklist.md` に置く（M2 で作る）。版ごとに、確かめた結果を Issue のコメントに残す。
- 確かめる人:
  - 所有者が手で行う。これが基本。
  - エージェントが computer use（画面を見て、マウスとキーを操作する仕組み）で行う。所有者が許したときだけ。始める前に 1 行で知らせ、終わったら画面と設定を元に戻す（AGENTS.md）。パッドの代わりに F13〜F24 を送って確かめられる見込み（推測）。
  - Remote Control（PC の上でエージェントを動かす仕組み）は、使う前提にしない。PC の上でコマンドを動かすことになり、会社の PC では許されないかもしれないため（推測）。

手順書の中身（要件 06 の「PC での確認」をまとめたもの）:

| 順 | 確かめること |
|---|---|
| 1 | 会社のネットワークで、Releases から exe を落とせるか |
| 2 | 起動できるか: SmartScreen の画面で先に進めるか、スマート アプリ コントロールが止めないか、Defender と SkySea が止めないか、UAC の確認が出ないか |
| 3 | パッドのキーが届くか（診断の画面で見る） |
| 4 | それぞれの機能: 推論の強さ、入力欄への移動、プロファイルの切り替え、状態の表示、承認（MVP に入れたとき） |
| 5 | 速さと軽さ（要件 06 の 1 章） |
| 6 | 常駐アプリを途中で終わらせたときに、押したままのキーが残らないか（要件 06 の 3.1） |
| 7 | 外せるか（4.5） |

- M2 の最初に作る小さな試しの exe（要件 06 の 4.2）も、この流れで作り、この表の 1 と 2 を確かめる。試作の exe は、タグ `spike-<フォルダ>-v<版>`（例: `spike-01-pc-check-v0.1.0`）を push すると、Actions が作って Releases に試しの版として置く（[.github/workflows/release.yml](../../.github/workflows/release.yml)。所有者の指示、2026-11-29）。

## 7. クラウドの Linux で作るとき

エージェントはクラウドの Linux で作業する。Windows の部分をどこまで Linux で扱えるかを、ここで試した。

試した環境: Ubuntu 24.04、.NET SDK 10.0.115（Ubuntu のパッケージ `dotnet-sdk-10.0`）、2026-11-29（実機）。2.2 の形の小さなプロジェクト（Core、Windows の部分、2 つのテスト）を作った。試したプロジェクトは、このリポジトリには入れていない。

| 試したこと | 結果 |
|---|---|
| `net10.0-windows` の WinForms の exe を、Linux でビルドする（`EnableWindowsTargeting=true`） | できた |
| UI Automation のクラス（`System.Windows.Automation`）を使う | WinForms の参照だけでは、コンパイルが通らなかった。WPF の参照（`UseWPF`）を足すと通った |
| Windows 向けの部品を、自分で入れずに使う | ビルドの道具が NuGet から自動で取ってきた（参照用の部品 `Microsoft.WindowsDesktop.App.Ref` と、exe のもとになる部品 `Microsoft.NETCore.App.Host.win-x64`） |
| exe 1 つにまとめる（フレームワーク依存の単一ファイル、`win-x64`） | 出力は exe 1 つだけ（200,846 バイト、約 200 KB） |
| exe の中身 | アプリの DLL、Core の DLL、`runtimeconfig.json`、`deps.json` の 4 つ。ネイティブの部品はなく、全部を展開する印も立っていない。起動時に展開するものはない |
| 動かすのに要るもの | `Microsoft.NETCore.App` と `Microsoft.WindowsDesktop.App` の 10.0（.NET 10 のデスクトップ用ランタイム） |
| exe にアイコン、版の情報、マニフェストを入れる | 3 つとも入った。exe の中を読んで確かめた。画面のアプリとして作られた（コンソールの窓は出ない作り） |
| モニターごとの拡大率 | `ApplicationHighDpiMode=PerMonitorV2` で、起動時に `SetHighDpiMode(PerMonitorV2)` を呼ぶコードが自動でできた |
| Core のテストを Linux で動かす（MSTest 4.0.1、`net10.0`） | 通った |
| Windows の部分のテストのプロジェクト（`net10.0-windows`） | Linux でビルドはできた。動かそうとすると、デスクトップ用ランタイムがないので止まった（予想どおり） |
| 比べるために、.NET を exe に詰めた形（セルフコンテイン）にする | exe が 164,818,929 バイト（約 165 MB）。WPF のネイティブの DLL が 5 つ、exe の隣に残った。この形は使わない（D-018） |
| Linux でビルドした exe が、Windows で動くか | 動いた。Linux でビルドした exe を、Actions の Windows で動かした（2026-11-29、#40）。Actions の Windows には、.NET 10 のデスクトップ用ランタイムが入っていた |

- .NET SDK は、Ubuntu のパッケージで入れた。Microsoft の配布の場所（`dot.net`）には、この環境のネットワークの決まりでつながらなかった（実機）。
- Windows でしか動かないテストは、Actions の Windows で動かす。エージェントは、その結果をプルリクエストの確認の欄（チェック）で見る。

## 8. GitHub の設定と、版の説明

- M2 で Actions を入れたら、「ビルドとテストが通らないと main に入れられない」設定（ブランチの保護）を、エージェントが入れる（AGENTS.md）。
- Releases の説明は日本語で書く。版ごとに次を書く。
  - できるようになったこと（手の動きで）
  - 変わったこと、直したこと
  - hooks を入れ直す必要があるか
  - 設定の書き方が変わったか
  - exe の SHA-256 の値

## 9. 決めたことと、決まっていないこと

決めたこと（中の作りの話なので、こちらで決めた。D-016）:

- ビルドとテストは、GitHub Actions の Windows の環境で行う。Windows に頼らない判断の部分は分けて、クラウドの Linux でもビルドとテストをする
- 配る exe は 1 つにする（.NET 10 のフレームワーク依存の単一ファイル。D-018）。アイコン、版の情報、マニフェストを入れ、デバッグ情報も exe に入れて、exe の隣にファイルを置かない
- 常駐アプリは、自分を写さない、消さない、書き換えない。hooks とサインインのときの起動は、メニューで本人が選んだときだけ入れ、外すメニューも持つ。hooks を手で書く方法は用意しない
- hooks を入れる前の `settings.json` の写しは、元のファイルの隣に 1 つだけ置く（D-015 の例外）
- 権限に関わることは、Actions ではなく PC で確かめる
- 使うのは所有者だけ（D-022）。説明と配り方は、所有者が使える最小にする。PC を替えるときは、設定のフォルダを写す（4.6、D-024）

仮に決めたこと:

- 版の番号は `0.1.0` から。タグで試しの版を作り、PC で確かめてから正式な版にする
- テストの部品は MSTest

決まっていないこと（所有者が決める）:

| こと | おすすめ | 決まる条件 |
|---|---|---|
| 配る形 | exe 1 つを Releases に置く | 会社のルールの確認（要件 06 の 4.2）のあとで、所有者が決める |
| 署名 | MVP ではしない | 会社のルールで署名が要るとわかったら、OV 証明書（年 150〜300 ドルほど）か、IT の許可かを所有者が決める |
| リポジトリを公開のままにするか | 公開のまま | 所有者 |
| ライセンスを付けるか | 未定 | 所有者。付けないと、ほかの人が使ってよいかわからない。SignPath の無料の署名にも要る見込み（推測） |

決まっていないこと（確かめて決める）:

| こと | 決まる条件 |
|---|---|
| （この表の 3 つは、#40 で確かめて 5 章と 7 章に書いた） | |

## 10. ほかの Issue に回すこと

- #34、#37: Desktop と Copilot App で hooks が動くか。Copilot の hooks のファイルを置く場所（#3、#4 から移した）
- #9: MVP の範囲。最初の版に入れる機能が決まる
- #13: 点検の画面に出す状態
- M2: `pc-checklist.md`、Actions の設定、試しの exe

## 出典

| 資料 | URL |
|---|---|
| GitHub-hosted runners（無料の範囲、管理者の権限） | https://docs.github.com/en/actions/reference/runners/github-hosted-runners |
| `windows-latest` の移行の予告 | https://github.blog/changelog/2025-07-31-github-actions-new-apis-and-windows-latest-migration-notice/ |
| SmartScreen の評判 | https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation |
| コード署名の選び方 | https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options |
| CI でデスクトップのテストを動かした例（報告） | https://sep.com/blog/executing-windows-desktop-app-system-tests-in-ci/ |
| 単一ファイルの出し方（.NET） | https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview |
| .NET Desktop SDK の設定（`ApplicationHighDpiMode` など） | https://learn.microsoft.com/dotnet/core/project-sdk/msbuild-props-desktop |
| Windows Forms の高 DPI 対応 | https://learn.microsoft.com/dotnet/desktop/winforms/high-dpi-support-in-windows-forms |
| NETSDK1100（Linux で Windows 向けにビルドする設定） | https://learn.microsoft.com/en-us/dotnet/core/tools/sdk-errors/netsdk1100 |
| .NET のサポート期間 | https://dotnet.microsoft.com/en-US/platform/support/policy/dotnet-core |
