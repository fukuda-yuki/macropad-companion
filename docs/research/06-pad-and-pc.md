# 06 パッドと PC のあいだでできること

- Issue: [#6](https://github.com/fukuda-yuki/macropad-companion/issues/6)
- 調べた日: 2026-11-29
- 調べ方: QMK（パッドのファームウェア）と VIA のソースコードと公式ドキュメント、Microsoft の公式ドキュメント、KB16 の改造ファームウェアの公開ページを読んだ。PC とパッドではまだ試していない
- 前提: D-008（キーボードのフックを使わず、F13〜F24 を `RegisterHotKey` で受ける）と D-009（VIA にできることは VIA に任せる）。[#7 の調査](07-windows-automation.md)も使う

## 結論

1. パッドから常駐アプリへは、修飾キーなしの F13〜F24 を送る。12 個あり、常駐アプリが受け持つキー（5 章の案では 7 個）には足りる。F23 は Windows の Copilot キーにも使われるので、最後に回す。
2. PC からは、VIA アプリと同じ命令で、パッド全体の照明の色・明るさ・光り方を変えられる見込み。保存の命令を送らなければ、パッドの記憶領域に書かないので、書き込みの回数は増えない。キーごとの色、OLED の表示、今のレイヤーは、今のファームウェアのままでは PC から変えられない。
3. キーごとの色や OLED に状態を出すには、パッドのファームウェアの書き換えが要る。KB16 でそうした公開例もある。ただし、元に戻す手段がはっきりせず、KB16 専用になるので、MVP ではやらないことをすすめる。

## 1. パッドの中身

| 項目 | 内容 | 根拠 |
|---|---|---|
| 製品 | DOIO KB16-01。QMK には rev1 と rev2 があり、どちらも名前は KB16-01 | 公式（QMK の readme の [rev1](https://cgit.ni.krebsco.de/qmk_firmware/plain/keyboards/doio/kb16/rev1/readme.md) と [rev2](https://cgit.krebsco.de/qmk_firmware/plain/keyboards/doio/kb16/rev2/readme.md)） |
| rev1 と rev2 の違い | チップ（MCU）が違う。rev1 は ATmega32U4、rev2 は APM32F103CBT6。チップの品不足で、DOIO が基板を変えた | 公式（readme）、報告（[QMK の PR #18699](https://github.com/qmk/qmk_firmware/pull/18699)） |
| USB の ID | VID `0xD010` / PID `0x1601`。QMK では rev1 と rev2 に共通の設定にあるので、この ID だけでは版を見分けられない。rev2 の設定には device_version `0.0.2` もある | 実機（[00 の 1 章](00-starting-point.md#1-パッドdoio-kb16-01)）、公式（QMK の [共通の設定](https://hacktivis.me/git/qmk_firmware/file/keyboards/doio/kb16/info.json.html)、[rev2 の設定](https://cgit.krebsco.de/qmk_firmware/tree/keyboards/doio/kb16/rev2/info.json)） |
| 手元のパッドの版 | rev2 の見込み。確かめ方は 7 章の 1 | 推測 |
| 照明 | キーごとの RGB の LED が 16 個（rgb_matrix、WS2812） | 公式（QMK の共通の設定） |
| ノブ | 3 つ | 公式（QMK の rev2 の設定、VIA の定義） |
| OLED | あり。SSD1306/SH1106 系。大きさと表示の中身は書かれていない | 公式（readme）、報告（PR #18699 のビルドの記録） |
| VIA の定義 | 名前は KB16-01、4 行 × 5 列。照明の画面は QMK 標準の RGB Matrix のもの（`"menus": ["qmk_rgb_matrix"]`）なので、VIA アプリに照明の画面が出る見込み | 公式（[VIA の定義ファイル](https://github.com/the-via/keyboards/blob/master/v3/doio/kb16/kb16-01.json)） |
| VIA のプロトコル（VIA アプリとパッドのやりとりの決まり）の版 | 未確認。上の定義（V3）は版 11 以上のためのもの | 公式（[VIA の v3_changes](https://caniusevia.com/docs/v3_changes)） |

## 2. パッドから PC へ（キーの形）

### 2.1 F13〜F24

- 修飾キーなしで 12 個ある。常駐アプリは `RegisterHotKey` で受ける（D-008）。
- 修飾キーなしで登録できるかは、公式の文書に書かれていない。修飾キーの引数は「次の値の組み合わせ」とだけある（公式、[RegisterHotKey](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey)）。PC で確かめる（7 章の 3）。
- 修飾キー（Shift、Ctrl、Alt）を付けると、組み合わせで数は増える。ただし、押されたままの修飾キーは、常駐アプリが送るキーに混ざる（#7 の調査の 4.1）。まずは修飾キーなしで足りるようにする。
- F23: Windows の Copilot キーは「左 Shift + Windows キー + F23」を送る（報告、[Windows Central、2024](https://www.windowscentral.com/software-apps/windows-11/the-secret-behind-the-windows-11-copilot-key-is-that-it-isnt-a-new-key-at-all)）。修飾キーなしの F23 とは別の組み合わせだが、念のため最後に回す。
- F12 はデバッガーのために予約されていて、ホットキーにしてはいけない（公式、RegisterHotKey）。F13〜F24 には、そうした決まりは書かれていない。
- ほかのアプリが同じキーをすでに登録していると、登録に失敗する（公式、同）。→ 失敗したキーを知らせ、設定で別のキーに変えられるようにする（#10）。
- 常駐アプリが止まっているとき、F13〜F24 は前面のアプリにそのまま届く。ふつうのアプリは反応しない見込み（推測）。PC で確かめる（7 章の 4）。

### 2.2 ノブ

- VIA のノブの割り当ては、QMK の encoder map という仕組みで動く。回すたびに、キーを押して離したことにして PC に送る（公式、[QMK の Encoders](https://docs.qmk.fm/features/encoders)）。
- 押してから離すまでの時間は `ENCODER_MAP_KEY_DELAY` で決まる。既定は `TAP_CODE_DELAY` と同じで、その既定は 0 ミリ秒（公式、同と [QMK の設定の一覧](https://docs.qmk.fm/config_options)）。
- → 常駐アプリには、1 クリックごとに 1 回届く見込み（推測）。速く回すと続けて届くので、常駐アプリの側で間引く（[02 の 3 章](02-similar-tools.md#3-取り入れるもの)）。
- 1 周で何回届くかは、ファームウェアの設定（`ENCODER_RESOLUTION`）で変わる（公式、Encoders）。KB16 rev2 用のある改造ファームウェアは「1 周で 20 回」と書いている（報告、[kb16_rev2_vial_fw](https://github.com/thompson-vii/kb16_rev2_vial_fw)）。手元のパッドでは PC で数える（7 章の 5）。

### 2.3 2 回押し、長押し、同時押し

- どれも常駐アプリの側で判定する（[02 の 3 章](02-similar-tools.md#3-取り入れるもの)）。
- **2 回押し**: 同じキーが 350 ミリ秒以内に 2 回来たら 2 回押しとする（[08](08-tech-stack.md#入力の受け取り)）。このとき、そのキーの 1 回押しの動作は、2 回目が来ないとわかるまで遅れる（推測）。→ 2 回押しを使うキーは少なくする。
- **長押し**: #7 の調査の 6 章のとおり、`MOD_NOREPEAT` を付けずに登録し、キーの繰り返しが届いている間を「押している」とみなす（推測）。繰り返しが始まるまでの時間より短い長押しは、見分けられない。PC で確かめる（7 章の 6）。
- **同時押し**: `RegisterHotKey` ではキーを離したことがわからないので、2 つのキーを同時に押しているかを確かめられない（推測）。→ 使わない。

### 2.4 どのキーボードから来たかを見分ける（Raw Input）

- Raw Input という Windows の仕組みを使うと、キーがどの機器から来たかを見分けられる（公式、[About Raw Input](https://learn.microsoft.com/windows/win32/inputdev/about-raw-input)）。見分けられれば、パッドからふつうのキーを送っても区別できる。
- ただし、常駐アプリが前面にないときも受けるには `RIDEV_INPUTSINK` を付ける（公式、[RAWINPUTDEVICE](https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-rawinputdevice)）。すると、すべてのキーボードのすべてのキーを受けることになる（推測）。これはキーを記録するソフトと同じ動きに見えるので、D-008 の考え方に合わない。
- また、そのキーがほかのアプリに届くのを止める方法は書かれていない。`RIDEV_NOLEGACY` は、自分のアプリに届く分を止めるだけ（公式、RAWINPUTDEVICE）。
- → 使わない。パッドからは、ふつうのキーボードにない F13〜F24 を送る（08 のとおり）。

## 3. PC からパッドへ

### 3.1 VIA の命令

- VIA アプリは、パッドの Raw HID（キーの入力とは別の、データをやりとりする USB の口）に命令を送って、設定を読み書きする。口の番号（usage page と usage）は、既定で `0xFF60` と `0x61`。命令も返事も 32 バイト（公式、[QMK の Raw HID](https://docs.qmk.fm/features/rawhid)）。
- Windows がほかのアプリに開かせない口は、キーボードやマウスなど（公式、[Windows が自分で開く口の一覧](https://learn.microsoft.com/windows-hardware/drivers/hid/top-level-collections-opened-by-windows-for-system-use)）。Raw HID の口は一覧にないので、常駐アプリも VIA アプリと同じように開ける見込み。管理者の権限も要らない見込み（推測）。
- おもな命令（公式、[QMK の via.h](https://github.com/qmk/qmk_firmware/blob/master/quantum/via.h)）:
  - 照明などの値を変える（`id_custom_set_value`）、読む（`id_custom_get_value`）、保存する（`id_custom_save`）
  - キー、ノブ、マクロの割り当てを読む・書く。レイヤーの数を読む
- 次の命令はない（公式、[QMK の via.c](https://github.com/qmk/qmk_firmware/blob/master/quantum/via.c)）:
  - 今のレイヤーを読む命令と、切り替える命令
  - キーごとの色を変える命令
  - OLED の表示を変える命令
- 命令の形は、VIA のプロトコルの版で違う。版 11 からは、照明の命令に「チャンネル」（どの機能の値か）の番号が付く。版 10 までは付かない（公式、[VIA の v3_changes](https://caniusevia.com/docs/v3_changes)）。→ 常駐アプリは最初に版を読み（`id_get_protocol_version`）、知っている版のときだけ照明を変える。

### 3.2 照明を変える

- 照明の値は 4 つ: 明るさ、光り方（エフェクト）、光り方の速さ、色（色相と彩度）。チャンネルの番号は 3（RGB Matrix）（公式、QMK の via.h）。
- 値を変える命令は、パッドの記憶領域（EEPROM）に書かない版の関数を呼ぶ。書くのは、保存の命令が来たときだけ（公式、QMK の via.c）。VIA アプリは、値を変えたあと、少し待ってから保存の命令を送る（公式、[VIA の custom_ui](https://caniusevia.com/docs/custom_ui)）。
- → 常駐アプリは、値を変える命令だけを送り、保存の命令は送らない。書き込みの回数は増えない。パッドを差し直したときや PC を再起動したときは、保存されている照明に戻る（推測）。
- 状態は、パッド全体の色で出す。たとえば「考え中は青」。色の決め方は #13。
- 光り方が虹色などのままだと、色を変えても見えにくい（推測）。→ 状態を出す間は光り方を単色にし、終わったら元の光り方と色に戻す。元の値は、最初に読んでおく（推測）。
- 注意:
  - これは QMK の今のソースでの動き。DOIO が工場で書き込んだファームウェアも同じかは、PC で確かめる（7 章の 2 と 7）。
  - 常駐アプリが止まると、最後の色のまま残る（推測）。差し直せば戻る。
  - 常駐アプリが色を変えている間に、所有者が VIA アプリで照明を変えると、常駐アプリの色もいっしょに保存されるおそれがある（推測）。

### 3.3 VIA アプリと同時に使えるか

- 2 つのアプリが同じ口を開いたとき、パッドの返事がどちらに届くかは、公式の文書に書かれていない（[Obtaining HID Reports](https://learn.microsoft.com/windows-hardware/drivers/hid/obtaining-hid-reports)）。両方に届くと、VIA アプリが、常駐アプリへの返事を自分への返事と取り違えるおそれがある（推測）。
- → VIA アプリが動いている間は、常駐アプリはパッドに命令を送らない。ブラウザで使う VIA は見分けにくいので、照明を止めるメニューも置く（推測）。PC で確かめる（7 章の 8）。

### 3.4 OLED

- VIA の命令には、OLED の命令がない（3.1）。今のファームウェアのままでは、PC から表示を変えられない。
- 今の表示の中身（レイヤーの番号、ロゴなど）は、パッドを見て確かめる（7 章の 9）。

### 3.5 パッドのレイヤーと、常駐アプリのプロファイルのずれ

- VIA の命令では、パッドの今のレイヤーを読めず、切り替えもできない（3.1）。VIA の `TO(n)` でレイヤーを変えても、PC には何も届かない（推測）。
- このため、[#9 のコメント](https://github.com/fukuda-yuki/macropad-companion/issues/9)にある自動切替の 2 つめ（パッド全体のレイヤーも切り替える）は、今のファームウェアのままではできない。1 つめ（常駐アプリが受け持つ数個のキーだけ切り替える）で作る。
- 扱い方は 3 つある。
  - **前面のアプリで決める（おすすめ）**: 常駐アプリが受け持つキーは、Claude と Copilot のレイヤーの同じ位置に、同じ F キーを置く。意味は、前面のアプリで決める（[02 の 3 章](02-similar-tools.md#3-取り入れるもの)）。パッドのレイヤーがずれていても、常駐アプリのキーは前面のアプリに合わせて動く。VIA のキーは、今と同じくレイヤーに従う。
  - **レイヤーごとに違う F キー**: 届いたキーから、パッドのレイヤーを知る。F キーをすぐに使い切る。
  - **ファームウェアで知らせる**: ファームウェアを書き換えて、レイヤーが変わったら PC に知らせる（4 章）。
- 5 章の割り当て案は、1 つめの「前面のアプリで決める」を前提にしている。#11 で決める。

## 4. ファームウェアを自分で書き込んだ場合（当面はやらない）

### 4.1 できること

- QMK の機能を使えば、次のことができる（公式、QMK の [RGB Matrix](https://docs.qmk.fm/features/rgb_matrix)、[OLED](https://docs.qmk.fm/features/oled_driver)、[レイヤー](https://docs.qmk.fm/feature_layers)、via.c）。
  - キーごとに色を変える（`rgb_matrix_set_color`）
  - OLED に文字を出す（`oled_task_user`）
  - レイヤーが変わったときに何かをする（`layer_state_set_user`）
  - Raw HID で独自の命令を受ける（`via_command_kb` など）。VIA と同じ口で使える
- → PC からレイヤーを切り替える、パッドのレイヤーを PC に知らせる、状態をキーごとの色や OLED で出す、がどれもできる見込み（推測）。

### 4.2 KB16 での公開例

- **doio-kb16-codex-micro**: KB16-01 rev2 用の、QMK をもとにしたファームウェア。VIA での割り当て、作業の状態のランプ、OLED の表示に対応する、とある。レイヤー 0 は Codex 用で、1〜3 はふつうの VIA のレイヤー（報告、[リリースのページ](https://github.com/Shinku-Chen/doio-kb16-codex-micro/releases/tag/v0.7.1-qmk)）。PC の側の作りは、GitHub のアクセスの制限で読めず、未確認。
- **kb16_rev2_vial_fw**: rev2 用の Vial（VIA に似た別の設定ツール）の版。12 レイヤーと、OLED のレイヤーの表示がある。原文: "Not compatible with via. Must use vial."（報告、[README](https://github.com/thompson-vii/kb16_rev2_vial_fw)）

### 4.3 書き込み方と、元に戻す方法

- 書き込みのモードに入る方法は 3 つある。左上のキーを押しながら USB を差す。基板の裏のリセットボタンを押す。`QK_BOOT` を割り当てたキーを押す（公式、QMK の readme）。rev2 のブートローダー（書き込みを受ける小さなプログラム）は stm32duino（公式、QMK の rev2 の設定）。
- doio-kb16-codex-micro は、ケースを開けて基板のリセットを押し、アプリの領域だけに書く手順にしている。ブートローダーと読み出しの保護は変えないように、と注意している。書く前に、VIA の割り当てを書き出し、元のファームウェアのファイルを用意するように、とある（報告、リリースのページ）。
- 元のファームウェアのファイル: DOIO の公式の配布場所は見つからなかった（未確認）。DOIO のサポートからもらったという報告はある（報告、[QMK の Issue #17726](https://github.com/qmk/qmk_firmware/issues/17726)）。QMK の via の割り当てを自分でビルドすれば、VIA で使える形には戻せる。ただし、工場の版と同じになるとは限らない（推測）。

### 4.4 MVP でやらない理由

- 元に戻す公式の手段が見つからない。
- 失敗すると、ケースを開けて戻すことになるかもしれない。
- KB16 の rev2 専用になり、ほかのパッドでも使える作り（[README](../../README.md)）に合わない。
- 会社の PC で書き込みの道具を使ってよいかわからない（推測）。
- パッドのファームウェアを変えるのは所有者の機器を変えることなので、やるかどうかは所有者が決める。

## 5. VIA の割り当て案（常駐アプリを使う前提）

前提: D-009（VIA にできることは VIA に任せる）、#6 の所有者のコメント（アプリが受け取るキーは数個で足りる）、#9 の MVP の候補（U3 推論の強さ、U4 入力欄へ移る、U8 状態の表示）。キー配置 v1.4 から変えるのは、Claude と Copilot とブラウザのレイヤーの数か所だけ。

| 場所 | 今（v1.4） | 案 | 常駐アプリがすること | 関係する Issue |
|---|---|---|---|---|
| ノブ C を左に回す | Claude は `/effort low` を打つ。Copilot は推論を下げるキー | F13 | 推論の強さを 1 段下げる | U3、#12 |
| ノブ C を右に回す | Claude は `/effort max` を打つ。Copilot は推論を上げるキー | F14 | 1 段上げる | U3、#12 |
| ノブ C を押す | Claude は `/effort high` を打つ | F15 | #12 で決める（たとえば、決まった段に戻す） | U3、#12 |
| 3 段目の 3 列目（入力欄へ） | 入力欄へ戻るマクロ | F16 | 入力欄へ移る（#7 の調査の 1 章） | U4 |
| 1 段目の、そのレイヤーのアプリのキー | Win+1（Claude）、Win+2（Copilot）、Win+3（ブラウザ） | F17、F18、F19 | そのアプリを前に出す（#7 の調査の 2 章） | #11 |
| 空き | | F20〜F22、F24 | 承認（U5）を MVP に入れたら、許可と拒否に使う | U5、#13 |

→ #9 で、F20〜F24 の使い道を決めました。F20 と F21 は許可と拒否、F22 は待っているところへ移る、F23 は Claude の音声入力、F24 は決まり文句です。12 個すべてを使います（[要件 01 の 3 章](../requirements/01-use-cases.md#3-パッドのキー)）。

- 状態の表示（U8）にはキーを使わない。照明で出す（3.2）。
- そのほかのキーは VIA のまま。Esc、Enter、承認、音声入力、サイドバー、使用量、モード、文字のマクロ、ノブ A（音量）、ノブ B（セッション）、ランチャーのレイヤーなど。これらは常駐アプリが止まっていても使える。
- 常駐アプリが止まっているときは、F13〜F19 のキーは何もしない（推測）。ノブ C、入力欄へ移るキー、アプリを前に出すキーが効かなくなる。
- 1 段目のほかのアプリのキーは、今と同じく `TO(n)` のまま。別のアプリに移るには、今と同じく 2 回押す。1 回目でパッドのレイヤーが変わり、2 回目でそのアプリが前に出る。

別の案として、Claude と Copilot のレイヤーを 1 つにまとめ、アプリごとに違うキーをすべて常駐アプリが受け持つ形もある。1 回押すだけで、アプリを前に出すのとキーの意味の切り替えが両方できる（[00 の 2 章](00-starting-point.md#2-via-だけでやってみてわかった限界)の 2 回押しが要らなくなる）。ただし、常駐アプリが止まると効かないキーが増え、12 個では足りないので修飾キー付きの F キーも要る。D-009 の「VIA にできることは VIA に任せる」から離れるので、#11 で比べる。

## 6. 誤検知と安全

- パッドと話すのは、VIA と同じ設定用の口（Raw HID）だけ。キーの入力は読まない。D-008 の約束（キーボードのフックを使わない、キー入力を記録しない）に反しない。
- 管理者の権限は要らない見込み（3.1）。
- 外部とは通信しない。USB の中だけのやりとり。
- パッドの記憶領域には書かない（3.2）。キーの割り当ても書き換えない。

## 7. PC で確かめること（M2 の候補）

1、2、9 は見るだけです。3〜6 はパッドの割り当てを一時的に変えるので、所有者の OK をもらってから行い、v1.4 のファイルで元に戻します。3 と 5〜8 は試しのプログラムが要るので、M2（設計と技術検証）で行います。

1. パッドの版: デバイス マネージャーで、パッドのハードウェア ID の `REV_` のあとの値を見る。rev2 の QMK の設定は device_version `0.0.2` なので、`REV_0002` と出る見込み。工場のファームウェアが同じ値とは限らないので、決め手にならないこともある（推測）
2. VIA アプリに照明の画面が出るか（値は変えない）
3. 修飾キーなしの F13〜F24 を `RegisterHotKey` で登録でき、パッドから届くか
4. 常駐アプリなしで F13〜F24 を押したとき、Claude Desktop、Copilot App、Chrome、VS Code、Teams、エクスプローラーで何も起きないか
5. ノブ C を 1 周回したときと、速く回したときに、何回届くか
6. 長押しで、キーの繰り返しが届くか。離したと判断できるまでの時間
7. 保存せずに照明を変えられるか。差し直すと元に戻るか。VIA のプロトコルの版
8. VIA アプリを開いたまま照明の命令を送ったとき、VIA アプリが正しく動くか
9. OLED に何が出ているか

## 8. ほかの Issue に回すこと

- #8: Raw HID を .NET 10 から使う方法。Windows の `hid.dll` と `setupapi.dll` を直接呼べば、外部のライブラリは要らない見込み（推測）
- #10: 入力の種類（押す、2 回押し、長押し、ノブ）と、F キーを設定に書く形。登録に失敗したときの知らせ方
- #11: 3.5 のずれの扱いと、5 章の 2 つの案
- #12: ノブ C を押したときの意味。速く回したときの間引き
- #13: 状態ごとの色。光り方を単色にして、元に戻す手順。常駐アプリが止まったときに色が残ること
- #14: VIA アプリが動いている間は照明を変えないこと。VIA のプロトコルの版の確かめ方。会社の PC で USB の機器を開けるか

## 出典

| 資料 | URL |
|---|---|
| QMK の KB16 rev2 の readme（ミラー） | https://cgit.krebsco.de/qmk_firmware/plain/keyboards/doio/kb16/rev2/readme.md |
| QMK の KB16 rev1 の readme（ミラー） | https://cgit.ni.krebsco.de/qmk_firmware/plain/keyboards/doio/kb16/rev1/readme.md |
| QMK の KB16 の共通の設定（ミラー） | https://hacktivis.me/git/qmk_firmware/file/keyboards/doio/kb16/info.json.html |
| QMK の KB16 rev2 の設定（ミラー） | https://cgit.krebsco.de/qmk_firmware/tree/keyboards/doio/kb16/rev2/info.json |
| QMK の PR #18699（KB16 rev2 の追加） | https://github.com/qmk/qmk_firmware/pull/18699 |
| QMK の Issue #17726（KB16 の新しい基板） | https://github.com/qmk/qmk_firmware/issues/17726 |
| QMK の via.h | https://github.com/qmk/qmk_firmware/blob/master/quantum/via.h |
| QMK の via.c | https://github.com/qmk/qmk_firmware/blob/master/quantum/via.c |
| QMK の Encoders | https://docs.qmk.fm/features/encoders |
| QMK の設定の一覧 | https://docs.qmk.fm/config_options |
| QMK の Raw HID | https://docs.qmk.fm/features/rawhid |
| QMK の RGB Matrix | https://docs.qmk.fm/features/rgb_matrix |
| QMK の OLED | https://docs.qmk.fm/features/oled_driver |
| QMK のレイヤー | https://docs.qmk.fm/feature_layers |
| VIA の KB16-01 の定義 | https://github.com/the-via/keyboards/blob/master/v3/doio/kb16/kb16-01.json |
| VIA の v3_changes | https://caniusevia.com/docs/v3_changes |
| VIA の custom_ui | https://caniusevia.com/docs/custom_ui |
| RegisterHotKey | https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey |
| About Raw Input | https://learn.microsoft.com/windows/win32/inputdev/about-raw-input |
| RAWINPUTDEVICE | https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-rawinputdevice |
| Windows が自分で開く口の一覧（Top-Level Collections Opened by Windows for System Use） | https://learn.microsoft.com/windows-hardware/drivers/hid/top-level-collections-opened-by-windows-for-system-use |
| Obtaining HID Reports | https://learn.microsoft.com/windows-hardware/drivers/hid/obtaining-hid-reports |
| Copilot キー（Windows Central、2024） | https://www.windowscentral.com/software-apps/windows-11/the-secret-behind-the-windows-11-copilot-key-is-that-it-isnt-a-new-key-at-all |
| doio-kb16-codex-micro のリリース | https://github.com/Shinku-Chen/doio-kb16-codex-micro/releases/tag/v0.7.1-qmk |
| kb16_rev2_vial_fw | https://github.com/thompson-vii/kb16_rev2_vial_fw |
