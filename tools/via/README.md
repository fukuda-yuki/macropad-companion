# パッドの配置を、VIA の画面を使わずに読み書きする

DOIO KB16-01 のキーとノブの割り当てを、コマンドで読み出したり書き込んだりする道具です。VIA の画面を開かなくてよいので、作業中も PC をふつうに使えます。読み戻しと照合も自動です。

VIA がパッドに送っているのと同じ命令（USB の HID という通り道で送る、32 バイトの短い命令）を、PowerShell から送ります。追加のインストールは要りません。

## ファイル

- `via-pad.ps1`：PC で動かすスクリプトです（Windows PowerShell 5.1）。
  - `info`：VIA の命令の版、レイヤーの数、マクロの数を表示します。
  - `dump -Out <file>`：全部のキー、全部のノブ、マクロの中身を読み出して、JSON に書きます。キーは数字のままです。
  - `apply -Plan <plan> -Backup <file> -Out <file>`：まず今の中身を `-Backup` に控えます。次に、計画のうち今と違うキーとノブだけを書きます。最後に読み戻して `-Out` に書き、計画どおりになったかを確かめます。
- `via_layout.py`：VIA の保存ファイル（`.layout.json`、キーの名前で書いたもの）と、数字とを行き来させます。
  - `compare <layout> <dump>`：パッドの中身が保存ファイルと同じかを確かめます。
  - `names <dump>`：読み出した中身を、VIA の名前で表示します。
  - `plan <layout> <dump> -o <plan>`：保存ファイルから、`apply` に渡す計画を作ります。

- `layouts/`：パッドに入っている配置の保存ファイルです。いまは `kb16-01-v3.4.layout.json`（2026-12-01 にパッドへ書いて、読み戻しと一致するのを確かめたもの）。VIA の画面の［読み込み］でも使えます。

## 守っていること

- 送る命令は、読むための命令と、キーとノブを1つずつ書く命令だけです。初期化、ブートローダーへの切り替え、マクロや光り方の書き換えは、送れないようにしてあります。
- マクロは読むだけです。マクロを変えるときは、今までどおり VIA の画面を使います。
- 書く前に、必ず今の中身を控えます。控えを書けないときは、何も書きません。
- このスクリプトで書いたあと、VIA の画面は古い中身を表示したままです。VIA で見るときは、開き直してください。

## 使い方の例

```powershell
# 読み出す
powershell -NoProfile -ExecutionPolicy Bypass -File via-pad.ps1 dump -Out $HOME\Downloads\kb16-dump.json
```

```sh
# 保存ファイルと同じか確かめる、計画を作る
python3 tools/via/via_layout.py compare kb16-01-v2.3.layout.json kb16-dump.json
python3 tools/via/via_layout.py plan kb16-01-v2.4.layout.json kb16-dump.json -o plan.json
```

```powershell
# 書いて、読み戻して確かめる
powershell -NoProfile -ExecutionPolicy Bypass -File via-pad.ps1 apply -Plan plan.json -Backup before.json -Out after.json
```
