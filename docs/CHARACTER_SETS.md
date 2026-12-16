# 文字集合一覧の使い方

文字集合は出力してよいトークンの範囲、文字コードは実際のバイト表現を決める。JIS 指定で UTF-8 を使うこともできる。JIS X 0213 の第4水準「𠂉」(U+20089、2-01-01) は UTF-8 では表現でき、CP932 には対応しない。Windows-31J の私用領域は JIS の所属外になる。

## 対応表と判定

- JIS X 0208:1997 の 6,879 位置を JIS X 0213:2004 第1面中の既存区点として扱う。第1水準 2,965、第2水準 3,390、非漢字 524。
- JIS X 0213:2004 の 11,233 位置は第1面 8,797 と第2面 2,436。追加 4,354 位置の内訳は第3水準 1,259、第4水準 2,436、非漢字 659。JIS 全体で非漢字 1,183。採用表には補助平面 303 位置、2スカラーの複合文字 25 位置がある。例として「か゚」(U+304B U+309A) は 1-04-87。「か」と単独の U+309A に分けて判定すると結果が変わる。
- JIS モードでは出力時だけ ASCII U+0020–007E、U+FF61–FF9F、TAB、LF、CR の計 161 文字を加える。マップ読込・`validate-map` の JIS X 0213 範囲外警告はこれら共通許容 161 文字を許容した上で判定し、`filter-map` の範囲指定は既定で厳密所属のみ（`--include-common` 指定時のみ共通許容 161 文字を追加）となる。
- Unicode は U+0000–10FFFF から D800–DFFF を除く 1,112,064 スカラーすべてを許可する。未割当、制御、私用、非文字も含む。割当済み一覧は Unicode 17.0.0 の General_Category が Cn 以外のスカラー 297,334 個。制御 65 と私用 137,468 を含み、非文字 66 は Cn に属するため含めない。受け手のアプリがこれらを表示・受理するかは別途確認する。
- Windows-31J は復号 9,800 位置、厳密に符号化可能な 9,402 スカラー。複数の符号が同じ文字に復号されるため、再符号化で元バイトと異なることがある。「髙」は EEE0 と FBFC の両方から復号し、CP932 に直接符号化すると FBFC になる。内蔵 MJ マップで変換すると先に「高」へ縮退する。

| JIS X 0208 での対応 | Windows-31J の解釈 | JIS X 0213 上での後者 |
|---|---|---|
| 1-01-33 〜 U+301C | 8160 ～ U+FF5E | 1-02-18 |
| 1-01-61 − U+2212 | 817C － U+FF0D | 1-02-17 |
| 1-01-29 — U+2014 | 815C ― U+2015 | 規格外 |

同じように見えても自動的な互換変換はしない。上記の左列は CP932 へ厳密に符号化できない。JIS 表は Project X0213 の EUC-JIS-2004 表を採用した。ASCII と全角英数字は別に扱う。規格票の字体や包摂規準を用いて字形の同一性を判断する機能はない。

## CSV の読み方

全一覧は UTF-8 BOM 付き、CRLF、先頭行は列名。CSV パーサーを使い、表計算ソフトでは全列をテキストとして取り込む。16進表記や面区点の数値・日付への自動変換に注意する。全スカラーは Excel の1シートの上限を超える。真偽値は 1 / 0、該当する値がない場合は空欄。

| 列 | 意味 |
|---|---|
| character, escape, codepoints | 表示用文字、常にエスケープした表記、空白区切りの U+ 表記。C・Z カテゴリと式開始文字 (= + - @ と全角対応) は表示欄もエスケープ。復元には codepoints を使う |
| name, category, status | UCD Name（名なしは空欄、複合は縦線区切り）、General_Category、assigned / unassigned / private-use / noncharacter / control |
| utf8, utf16 | BOM を含めない UTF-8 バイトと UTF-16 コード単位の順序列。各要素は16進 |
| cp932_position, cp932_decode | cp932.csv の当該符号位置、復号して同じ文字となる全符号位置を / 区切りで列挙 |
| cp932_encodable, cp932_encode, cp932_roundtrip | 厳密な符号化可否、正準符号、往復可否。cp932.csv は当該バイト → Unicode → 当該バイト、それ以外は Unicode → 正準符号 → Unicode |
| jis0208, jis0213, plane_row_cell, level | 規格所属、面-区-点（0208 既存区点は第1面）、水準 1–4。非漢字 0 |
| common, cp932_only, jis0213_additional | 共通許容、CP932 対応かつ 0213 と共通許容の両方から外れる、0213 での追加位置 |

JIS 一覧は面区点順、cp932.csv は符号順、その他はスカラー順。charset-comparison.csv は JIS・CP932・共通許容の和集合（13,401 トークン）。charset-summary.csv は各一覧名・レコード数・異なる Unicode トークン数のみ。manifest.json に入力資料、生成版、列名、SHA-256 を格納した。データ利用時は同梱の NOTICES.md を維持する。

Python 復元例

```python
token = "".join(chr(int(s[2:], 16)) for s in row["codepoints"].split())
```

## 再現手順

[リポジトリ](https://github.com/ShutenOishi/jis-degradation) の対応タグで、Python 3.9 以降により `python tools/CharacterSetGenerator/generate.py --check` を実行すると同梱の入力と生成表を照合する。`--check` を外すと内蔵表を更新する。以後は DLL と両 EXE を再ビルドする。

個別一覧は `JisDegradation.Cli.exe export-charset --charset jis0213 --output jis.csv` のように出力する。jis0208、jis0213、unicode（全スカラー）のほか一覧名（拡張子なし）を指定できる。一括再生成には Core の `CharacterData.ExportAll("character-sets")` に新規または空のディレクトリを指定する。完了後に `python tools/CharacterSetGenerator/verify.py character-sets` で検証できる。
