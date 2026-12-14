# 縮退マップの SJIS（Windows-31J / CP932）向け整理：調査報告および設計書

本ドキュメントは、`ShutenOishi/jis-degradation` において、UTF-8 用の縮退マップ CSV から **SJIS（本製品では Windows-31J / CP932）入力時に出現し得ない縮退元エントリを除去し、SJIS 入力向け縮退マップを生成する機能** を追加するための事前調査結果と詳細設計をまとめたものである。

- 対象ベースコミット: `main` (`9533206`)
- スコープ: 現行実装の調査、SJIS 範囲の定義と実測検証、等価性証明方針、最適化余地の棚卸し、CLI / CSV / Core API / GUI / 安全性 / テスト / 文書更新の設計
- 非対象: 本ドキュメントでは機能実装を行わない

---

## 1. 現行実装の調査結果（事前確認の裏取り）

結論から述べると、**現行実装には入力符号化（CP932 等）に応じた縮退元の到達可能性による絞り込み・最適化処理は存在しない**。事前確認の各項目をソースコードと突き合わせた結果はすべて事実と一致した。

| 確認項目 | 裏取り結果 | 根拠（ファイル・行） |
|---|---|---|
| `DegradationMap.Validate` の検証範囲 | **一致**。厳密 UTF-8 BOM 読込、ヘッダー `縮退元,縮退先`、2 列構成、両列の 1 トークン判定（1 スカラーまたは JIS X 0213 複合文字）、縮退先の JIS X 0213:2004 厳密所属、重複（同一対応は警告して先出 1 件に集約、競合はエラー）、有効行 0 件エラー、自己参照・連鎖・循環の警告を行う。入力符号化に応じた縮退元の到達可能性検査や除去は一切行わない。 | `src/JisDegradation.Core/Map.cs` L93–158 |
| `export-map` の機能 | **一致**。`--output` のみを受け取り（共通の `--quiet`/`--verbose` 除く）、`DegradationMap.BuiltinBytes()` をそのまま `AtomicFile` で書き出すだけ。外部マップの入力・変換・絞り込み機能はない。 | `src/JisDegradation.CommandLine/Arguments.cs` L34, `src/JisDegradation.CommandLine/Runner.cs` L53–75 |
| `validate-map` の機能 | **一致**。`--map` / `--map-header` / `--map-no-header` / `--search` のみを受け取り、検証結果と `map.Entries` の全件（または `--search` 部分一致）を列挙するだけ。入力符号化別の到達可能性診断はない。 | `src/JisDegradation.CommandLine/Arguments.cs` L31, `src/JisDegradation.CommandLine/Runner.cs` L77–103 |
| 変換エンジンのマップ保持 | **一致**。`DegradationEngine(DegradationMap map)` は入力符号化に依存せず構築され、`map.Entries` の全エントリを保持したまま `Convert(Stream, ..., TextEncoding encoding, ...)` で使用する。 | `src/JisDegradation.Core/Engine.cs` L15–17, L53–63, L75–128 |

### 補足確認事項

- 内蔵サンプルマップ `data/mappings/builtin.csv`（SHA-256 `b9832ca059abd873ebdfb0af86cdef4a8224e15fbbb452e992b017b03e5a6db9`）は 3 件を収録する：`髙` (`U+9AD9`) → `高`、`﨑` (`U+FA11`) → `崎`、`𠮷` (`U+20BB7`) → `吉`。このうち `𠮷` は CP932 で表現できず、CP932 入力では到達不能である。
- `DegradationMap.Entries` は内部的に `Dictionary<string, string>(StringComparer.Ordinal)` を `ReadOnlyDictionary` でラップしている。同一重複は `Validate` 時に先出 1 件へ集約される。
- `CharacterData`（`src/JisDegradation.Core/CharacterData.cs`）は内蔵表 `data/charsets/cp932.bin` から `Decode[65536]`（CP932 符号 → Unicode スカラー）、`Encode[65536]`（Unicode スカラー → 正準 CP932 符号）、`DecodeCodes`（Unicode スカラー → 復号元 CP932 符号一覧）を構築しているが、現在外部公開されている CP932 判定は `Decode932(int code)` と `Encode932(int scalar)` のみであり、トークン単位の「CP932 入力から復号到達可能か」を直接判定する公開メソッドはまだない。

---

## 2. 「SJIS 範囲」の定義候補・実測件数・推奨

### 2.1 内蔵データ（`data/charsets/cp932.bin`, `jis.bin`, `ucd.bin`）の実測結果

`data/charsets/` のバイナリ表（`data/charsets/manifest.json` 固定版、`tools/CharacterSetGenerator/generate.py` 生成）を直接解析して実測した件数は以下の通りである。

| 集合・指標 | 実測件数 | 備考 |
|---|---:|---|
| CP932 登録符号位置数（`cp932.bin` 全レコード） | **9,800** 位置 | 単バイト 196 位置 + 2 バイト 9,604 位置 |
| **(a) CP932 復号で到達可能な異なる Unicode トークン数 ($R_{\mathrm{CP932}}$)** | **9,402** 件 | すべて BMP (`U+0000`–`U+FFFF`) の 1 スカラー。2 スカラー複合文字は **0 件** |
| **(b) CP932 へ厳密に符号化可能なスカラー数 ($E_{\mathrm{CP932}}$)** | **9,402** 件 | `CharacterData.Encode932(s) >= 0` |
| 差集合 $(R_{\mathrm{CP932}} \setminus E_{\mathrm{CP932}})$ および $(E_{\mathrm{CP932}} \setminus R_{\mathrm{CP932}})$ | **0** 件 | 現行内蔵表では (a) と (b) が外延的に完全一致（`generate.py` L98 でも `assert set(decode.values()) == set(encode)` を検証） |
| 重複符号位置を持つ Unicode スカラー数 | **396** 件 | うち 2 重重複 394 件、3 重重複 2 件（`∵` U+2235: `81E6`/`879A`/`FA5B`、`￢` U+FFE2: `81CA`/`EEF9`/`FA54`）。余剰（非正準）符号位置は計 **398** 位置（9,402 + 398 = 9,800） |
| CP932 内の私用領域（UCD `Co`） | **1,884** 件 | 外字領域 `F040`–`F9FC` の **1,880** 件 (`U+E000`–`U+E757`) + 単バイト特殊 4 件（`A0`→`U+F8F0`, `FD`→`U+F8F1`, `FE`→`U+F8F2`, `FF`→`U+F8F3`）。全件符号化可能 |
| CP932 内の私用領域 (`Co`) を除いたスカラー数 | **7,518** 件 | 9,402 − 1,884 |
| CP932 内の制御文字（UCD `Cc`） | **34** 件 | `U+0000`–`U+001F` (32 件) + `U+007F` + `80`→`U+0080` |
| 共通許容文字（`CharacterData.Common`） | **161** 件 | ASCII 印字 95 + 半角カナ 63 + TAB/LF/CR 3。**161 件すべて** $R_{\mathrm{CP932}}$ に包含 |
| JIS X 0213 複合文字トークン | **25** 件 | CP932 入力から形成可能なものは **0 件**（後述） |
| **(c) JIS X 0208:1997 所属 ($J_{0208}$)** | **6,879** 件 | すべて 1 スカラー |
| $J_{0208} \cap R_{\mathrm{CP932}}$ | **6,870** 件 | — |
| $J_{0208} \setminus R_{\mathrm{CP932}}$（0208 にあるが CP932 で出現しない） | **9** 件 | `¢` U+00A2, `£` U+00A3, `¥` U+00A5, `¬` U+00AC, `—` U+2014, `‖` U+2016, `‾` U+203E, `−` U+2212, `〜` U+301C |
| $R_{\mathrm{CP932}} \setminus J_{0208}$（CP932 で出現するが 0208 外） | **2,532** 件 | 共通許容 161 件を除くと **2,371** 件、さらに `Co` 1,884 件を除くと **487** 件（NEC 特殊文字・IBM 拡張文字・制御文字等） |
| JIS X 0213:2004 所属 ($J_{0213}$) | **11,233** 件 | 1 スカラー 11,208 件 + 複合文字 25 件。うち $R_{\mathrm{CP932}}$ に含まれるのは **7,234** 件 |

### 2.2 候補の比較と論証

#### 推奨: 候補 (a)「CP932 復号で到達可能な Unicode トークン集合 ($R_{\mathrm{CP932}}$, 9,402 件)」

入力バイト列が `TextEncoding.Cp932` で与えられる場合、変換エンジン (`ScalarReader` + `DegradationEngine`) が縮退マップのキーとして照会し得るトークン集合は、**定義上「CP932 の復号およびその後のトークン化で生成され得る Unicode トークンの集合」＝候補 (a)** である。

具体例による検証は以下の通りである。

1. **重複符号位置の文字（396 スカラー / 398 非正準符号位置）**
   - 例: `髙` (`U+9AD9`) は CP932 の `EEE0` と `FBFC` の 2 位置から復号され、`﨑` (`U+FA11`) は `ED95` と `FAB1` の 2 位置から復号される。`∵` (`U+2235`) は `81E6`・`879A`・`FA5B` の 3 位置から復号される。
   - 縮退マップのキーは CP932 バイト列ではなく **復号後の Unicode トークン** である。`EEE0` が入力されても `ScalarReader` が `U+9AD9` へ復号し、`map.Entries["髙"]` に一致する。したがって重複符号位置を持つ 396 スカラーはすべて残す必要がある（候補 (a) に含まれる）。
2. **復号できるが正準再符号化できない文字**
   - **Unicode スカラー単位**: 現行の `cp932.bin` には **0 件** である（`generate.py` L98 により、復号可能な全 9,402 スカラーが正準符号を持つ）。そのため現行データにおいては候補 (a) と候補 (b) の集合は完全に一致する（9,402 件）。
   - **CP932 符号位置単位**: 398 位置が「復号後に正準再符号化すると元バイトに戻らない（例: `EEE0` → `U+9AD9` → `FBFC`）」が、Unicode スカラー `U+9AD9` 自体は正準符号を持つ。
   - **それでも定義として (a) を選ぶ理由**: 絞り込みが問うているのは「出力として CP932 に書けるか（符号化可能性）」ではなく「入力として CP932 から現れ得るか（復号到達可能性）」である。概念・API・実装を復号表基準 (`DecodeCodes`) で定義しておけば、将来的に表仕様が変わったり他符号化へ一般化したりした場合にも意味論が破綻しない。
3. **私用領域（`Co` 1,884 件: 外字 `F040`–`F9FC` 1,880 件 + 単バイト `A0`/`FD`–`FF` 4 件）**
   - `docs/CHARACTER_SETS.md` に明記の通り、Windows-31J の私用領域は JIS X 0213 の所属外である。業務の CP932 ファイルに含まれる外字（`F040`–`F9FC` → `U+E000`–`U+E757`）を JIS 漢字へ縮退させることは縮退マップの主要用途の一つであり、**既定で必ず残すべき**である（候補 (a) に包含）。
4. **JIS X 0213 複合文字トークン（25 件）**
   - `DegradationEngine.Process`（`Engine.cs` L111–126）は、1 スカラー目が `CharacterData.Prefix` に該当する場合に次の 1 スカラーを先読みし、2 スカラーの連結が `CharacterData.Composite`（25 件）に該当すれば複合トークンとしてマップを引く。
   - しかし 25 件すべてを実測したところ、`か゚` (`U+304B` + `U+309A`) 等 13 件は 1 スカラー目が CP932 に含まれるものの、**2 スカラー目（`U+309A`, `U+0300`, `U+0301`, `U+02E5`, `U+02E9`）が 1 件も CP932 復号集合に含まれない**。
   - したがって、CP932 入力から 2 スカラー複合トークンが形成されることは **0 件（絶対に発生しない）** であり、複合文字を縮退元とするエントリは安全に除去できる。
5. **制御文字（`Cc` 34 件）および共通許容文字（161 件）**
   - これらはすべて $R_{\mathrm{CP932}}$ に含まれる。
   - 本製品は「制御文字そのものに対応を明記した場合はマップが優先する」（`docs/ENCODING.md` L13）、「登録による変換を Unicode 出力でも省かない」（`docs/DEGRADATION_ALGORITHM.md` L3）という不変条件を持つ。これらを除去すると CP932 入力時の変換結果が変わるため、**除外してはならない**。
6. **候補 (c) JIS X 0208:1997（6,879 件）が不適切な理由**
   - CP932 で実際に出現し縮退対象となる **2,532 文字**（IBM 拡張文字の `髙` `U+9AD9`・`﨑` `U+FA11`、NEC 特殊文字、`～` `U+FF5E`、`－` `U+FF0D`、`―` `U+2015`、外字 1,880 件、半角カナ・ASCII 等）を誤って除外してしまう。
   - 逆に CP932 からは絶対に出現しない **9 文字**（`〜` `U+301C`、`−` `U+2212`、`—` `U+2014`、`¥` `U+00A5` 等）を残してしまう。
   - したがって (c) は SJIS 範囲の定義として不採用とする。

---

## 3. 等価性の証明方針と等価でなくなる条件

### 3.1 CP932 入力に対する等価性の証明方針

元マップ $M$（`DegradationMap.Validate` 通過済み）に対し、絞り込み後マップを
$$M' = \{\, (k, v) \in M \mid k \in R_{\mathrm{CP932}} \,\}$$
とする（ただし $M'$ が空でない場合）。任意の CP932 バイト列 $B$ と任意の有効な `DegradationOptions` $O$ に対して、以下が成立する。

1. **不正入力の等価性**: $B$ が CP932 として不正なバイト列を含む場合、`ScalarReader.Next()` がマップ参照前に `ConversionException(code: 4)` を送出する（`TextCodec.cs` L135–146）。この経路はマップに依存しないため、例外・位置・終了コード (4) が完全一致する。
2. **トークン列の到達域**: $B$ が有効な CP932 バイト列であるとき、`ScalarReader` が返す全スカラーは `CharacterData.Decode932(code)` の像（9,402 スカラー）に属する。また 2.2 節で実測した通り、JIS X 0213 複合文字 25 件の第 2 スカラーはいずれもこの像に含まれないため、`DegradationEngine.Process` が生成する全トークン $t$ は 1 スカラーであり $t \in R_{\mathrm{CP932}}$ を満たす。
3. **決定関数の不変性**: `Decide(v, t, O, stringOutput)`（`Engine.cs` L53–63）はマップに対して `map.Entries.TryGetValue(t, out var mapped)` のみを参照する。任意の $t \in R_{\mathrm{CP932}}$ について $M'(t) = M(t)$ であるため、返却される `Decision`（`Source`, `Target`, `Actual`, `Reason`, `Prefix`, `Bytes`）はすべて同一となる。
4. **出力・統計・イベント・終了コードの一致**: 全トークンの `Decision` が一致するため、以下がすべて完全一致する。
   - 出力バイト列（出力符号化 `utf8` / `utf8-bom` / `cp932` および出力文字集合 `jis0208` / `jis0213` / `unicode` の全組合せ）
   - `DegradationStatistics` 全項目（`Tokens`, `Scalars`, `Unchanged`, `Mapped`, `Converted`, `Replaced`, `Removed`, `Errors`）
   - `DegradationEvent` 全件（位置・種別・理由・出力）
   - CLI 終了コード（0 / 1 / 4 / 5 等）

### 3.2 等価でなくなる条件（注意点）

以下の条件では、元マップ $M$ と絞り込み後マップ $M'$ で結果または付随出力が変化する。

1. **UTF-8 / UTF-8 BOM 入力への流用**: CP932 以外の入力符号化（`utf8` / `utf8-bom` や `convert-text` の文字列入力）に $M'$ を使用すると、除去された文字（例: `𠮷` `U+20BB7`、波ダッシュ `〜` `U+301C`、複合文字 `か゚`、JIS 第 3/4 水準の一部等）がマップ未登録扱いとなり、変換結果・統計・終了コードが変化する。
2. **ログ・レポート・診断のメタデータ**:
   - `ConversionLog`（TXT / CSV）および `PdfReport` の `Map` 列（内蔵マップを絞り込んだ場合は `builtin サンプル 1` から外部ファイル `external` に変わる）および `Hash` 列（SHA-256）が変化する。
   - `stderr` や `validate-map` に表示されるエントリ件数および SHA-256 が変化する。
3. **マップ検証時の警告**:
   - 除去されたエントリに起因する警告（重複・自己参照・連鎖・循環）は消滅する。
   - 残存エントリ $a \to b$ の縮退先 $b$ が CP932 外のエントリ $b \to c$ の縮退元だった場合、$b \to c$ の除去により $a \to b$ の「連鎖」警告は消滅する（実行時は一段階適用のみのため変換動作自体は不変）。
4. **絞り込み後に 0 件となった場合**:
   - 現行の `DegradationMap.Validate` は有効行 0 件をエラー（終了コード 3）とするため、そのままでは変換を実行できない（4.4 節で設計方針を定義）。

---

## 4. 既存の最適化余地の棚卸し（安全な操作と意味が変わる操作の区別）

本製品の中核不変条件（`AGENTS.md` / `docs/DEGRADATION_ALGORITHM.md`）である「**最長一致・元入力に対し一度だけマップ優先・無断で正規化/置換/再帰/上書きしない**」に照らし、マップ整理の候補を分類した。

### 4.1 安全に実施できる操作（CP932 入力に対する変換結果・統計・終了コードが不変）

| 操作 | 挙動への影響 | 採用方針 |
|---|---|---|
| **入力符号化に対する到達不能エントリの除去**（$k \notin R_{\mathrm{CP932}}$） | CP932 入力に対し出力・統計・イベント・終了コードすべて完全等価。 | **本機能の主処理として採用** |
| **同一重複行（`a→b` の重複記載）の集約** | `DegradationMap.Validate` が既に読込時に先出 1 件へ集約しているため、出力 CSV で 1 行に整理しても変換挙動は完全等価。再検証時の「重複」警告のみ解消される。 | **本機能に自然に含まれる（`Validate` 経由で自動集約し、集約件数をレポート）** |
| **到達不能エントリの警告・レポート表示**（読み取り専用） | マップを変更せず事前把握が可能。 | **除去レポートおよび `validate-map` 拡張案として設計** |

### 4.2 意味が変わるため自動除去してはならない操作

| 操作 | 意味が変わる理由（コード根拠） | 方針 |
|---|---|---|
| **自己参照エントリ（`a→a`）の自動除去** | 出力バイト列は同じだが、`Engine.cs` L128–138 では `d.Target != null` のため `Mapped++` かつ `Converted++`（`Unchanged` ではない）となり、`DegradationEvent`（`Type=Converted, Reason="マップ"`）が発行される。さらに `a` が `TargetCharacterSet` 外または `OutputEncoding` 不可の場合も `Mapped++` と `MappedTo=a` が記録される。除去すると統計・詳細ログ・PDF 明細が変化する。 | **自動除去しない**（維持し、再検証時の自己参照警告も残す） |
| **縮退元が出力文字集合・出力符号化に含まれるエントリの除去** | 「元入力に対し一度だけマップ優先」が仕様。例: `﨑` (`U+FA11`) は JIS X 0213 所属かつ CP932 符号化可能だが、`﨑→崎` の登録により縮退する。Unicode 出力でも省略しない。 | **絶対に行わない** |
| **縮退先が CP932 出力不可（または JIS X 0208 外）のエントリの除去** | 出力符号化が UTF-8 なら出力可能。CP932 出力であっても、マップ適用後に `CP932不可` として `Mapped` 計上および `on-unmappable`（代替/削除/中断）が発動するため、除去すると元文字が通過してしまったり挙動・統計が変わる。 | **絶対に行わない** |
| **連鎖（`a→b`, `b→c`）の自動展開（`a→c`）** | 本製品は一段階適用のみ（再帰禁止）。変換結果が変わる。 | **絶対に行わない** |
| **Unicode 正規化（NFC/NFKC）・前後空白除去** | `AGENTS.md` および `MAPPING_FORMAT.md` で明示禁止。 | **絶対に行わない** |

---

## 5. 詳細設計

### 5.1 CLI 設計

#### サブコマンド名の比較と推奨

| 候補 | 評価 | 判定 |
|---|---|---|
| **`filter-map`** | 既存の `validate-map` / `export-map` と `<動詞>-map` で命名が一貫。処理内容（「条件に合う縮退元だけを残す絞り込み」）を過不足なく正確に表し、意味論的書き換えの誤解がない。 | **推奨** |
| `convert-map` | CSV の文字コード変換や別フォーマット変換と誤認されやすく、既存の `convert` / `convert-text` とも紛らわしい。 | 非推奨 |
| `optimize-map` | 自己参照除去や連鎖短縮など意味を変える最適化まで行う印象を与え、本製品の厳格方針（無断変換禁止）と齟齬が生じる。 | 非推奨 |

#### コマンド構文とオプション

```text
filter-map --input-encoding cp932|utf8|utf8-bom
  [--map builtin|CSV] [--map-header|--map-no-header]
  [--output FILE] [--output-header|--output-no-header]
  [--report CSV] [--excel-safe]
  [--dry-run] [--quiet|--verbose]
```

| オプション | 必須/任意 | 値・既定値 | 仕様 |
|---|---|---|---|
| `--input-encoding` | **必須** | `cp932` \| `utf8` \| `utf8-bom` | 絞り込み基準となる想定入力符号化。`convert` と同一オプション名・値体系を採用する。`cp932` では $R_{\mathrm{CP932}}$（9,402 件）に属する縮退元のみ残す。`utf8` / `utf8-bom` はすべての有効トークンが到達可能なため除去 0 件（同一重複集約・形式正規化のみ）となるが、将来の入力符号化拡張に備え一貫して受理する。 |
| `--map` | 任意 | `builtin` \| CSV パス（既定: `builtin`） | `validate-map` と統一。外部ファイル指定時は `BatchPlanner.Safe` で検証し、`DegradationMap.Validate` で厳密検証する。 |
| `--map-header` / `--map-no-header` | 任意 | 外部マップ時は `--map-header` が既定 | `validate-map` / `convert` と完全同一。両指定は引数エラー（終了コード 2）。`--map builtin` と `--map-no-header` の併用は既存同様（内蔵は常にヘッダーあり固定、または競合エラーとするかは既存 `Runner.cs` L79 に合わせ無視かエラーを統一）。 |
| `--output` | 条件付必須 | 新規ファイルパス | `--dry-run` 未指定時は必須。`--dry-run` 指定時は省略可（指定しても書き込まないが、パス安全性・競合検査は事前実行する）。既存ファイルの上書きは禁止（5.5 節）。 |
| `--output-header` / `--output-no-header` | 任意 | 省略時は入力のヘッダー有無に追従（`builtin` はヘッダーあり） | 両指定は引数エラー（終了コード 2）。既定を入力追従にすることで `no-header.csv` からの往復が自然になる（常にヘッダーありを既定とする案との比較は 8 節「未決事項」参照）。 |
| `--report` | 任意 | 新規 CSV パス | 除去されたエントリ全件を記録する CSV（5.3 節）。`--dry-run` 時も `convert` の `--csv-log` と同様に保存するか、あるいは `--dry-run` では一切ファイルを作らないかは 8 節で整理（推奨: `convert --dry-run` と一貫させるか、または `filter-map --dry-run` は副作用ゼロを徹底）。 |
| `--excel-safe` | 任意 | フラグ | `--report` CSV の先頭式文字（`=`, `+`, `-`, `@` 等）エスケープ。`ConversionLog` と同仕様。`--report` 未指定時に指定した場合は無視または引数エラー（既存 `convert` は無視）。 |
| `--dry-run` | 任意 | フラグ | 出力マップ CSV を書き出さずに検証・絞り込み・件数集計と診断表示のみ実行する。 |
| `--quiet` / `--verbose` | 任意 | 共通フラグ | 既存全コマンド共通。両指定は引数エラー（終了コード 2）。 |

#### 既存コマンドとの関係

- **`export-map`**: 内蔵サンプル CSV の原本バイト列（SHA-256 固定）をそのまま出力する専用コマンドとして変更しない。
- **`validate-map`**: 現行の検証・検索コマンドとして維持する。将来または同時拡張として、`validate-map` に任意の `--input-encoding cp932|utf8|utf8-bom` を追加し、「指定入力符号化で到達不能なエントリ件数・警告」を読み取り専用で表示できるようにする拡張余地を残す（5.3 節・8 節参照）。

#### 将来の一般化余地

- 今回は `--input-encoding` による絞り込みに絞るが、Core 側を `MapFilterOptions` クラスで受ける構造にしておけば、将来 `--exclude-private-use`（私用領域 `Co` の除外）や `--source-charset` 等の追加条件を破壊的変更なしで拡張できる。

#### 終了コードと stdout / stderr の使い分け

既存の終了コード体系（`docs/CLI_REFERENCE.md`）をそのまま踏襲する。

| 終了コード | 意味（`filter-map` における条件） |
|---:|---|
| **0** | 正常終了（出力作成完了、または `--dry-run` 正常完了。入力マップの検証警告があっても 0） |
| **2** | 引数・設定不正（必須オプション不足、未知の値、競合オプション、入出力・レポートのパス重複、リンク/特殊パス） |
| **3** | マップ異常（入力マップ読込失敗、UTF-8/CSV/JIS X 0213/競合重複エラー、**絞り込み後 0 件エラー**） |
| **6** | 出力・保存失敗（出力先・レポート先が既存ファイル、ディレクトリ指定、書込権限なし・I/O 失敗） |
| **9** | キャンセル（`OperationCanceledException`） |
| **99** | 予期しないエラー |

- **標準出力 (stdout)**: `export-map` / `export-charset` と同じく、ファイル出力コマンドであるため **何も出力しない**（将来 `--output -` に対応する場合の衝突を防ぐ）。
- **標準エラー (stderr)**:
  - 入力マップの検証警告（`--quiet` 時は抑制）
  - 絞り込み結果サマリ（元件数・重複集約数・残存件数・除去件数・出力 SHA-256、`--quiet` 時は抑制）
  - `--verbose` 指定時: 除去されたエントリ一覧（最大 500 件、`Conversion.cs` の `--verbose` 上限と統一。超過時は省略件数を付記）
  - エラーメッセージ（`--quiet` 時も出力）

---

### 5.2 出力 CSV の仕様

出力 CSV は `docs/MAPPING_FORMAT.md` および `DegradationMap.Validate` の要件を厳密に満たし、再読込でエラー 0・警告 0（元マップに自己参照/連鎖/循環が残存する場合の警告を除く）で往復できること。

| 項目 | 仕様 | 根拠・理由 |
|---|---|---|
| 文字コード | **UTF-8 BOM 付き** (`EF BB BF`, `new UTF8Encoding(true, true)`) | `DegradationMap.Validate` が `TextEncoding.Utf8Bom` を必須としているため。 |
| ヘッダー | ヘッダーあり時: `縮退元,縮退先`（ヘッダーなし時: 出力しない） | `Map.cs` L108 の厳密一致条件に適合。 |
| 改行コード | **CRLF (`\r\n`)**、最終行にも終端改行あり | `data/mappings/builtin.csv`、`CharacterExport.cs`、`ConversionLog.cs` と統一。 |
| 引用符 | RFC 4180 最小引用：フィールドに `,`、`"`、`\r`、`\n` のいずれかを含む場合のみ `"` で囲み、内部の `"` は `""` に二重化する。空白は引用不要かつトリムしない。 | `Map.cs` L160–197 の `Rows()` パーサーと完全往復可能。制御文字や空白の値が変質しない。 |
| 並び順 | **元マップの出現順序を維持**（先出順） | 差分レビュー（`diff`）が容易であり、`validate-map` の表示順とも一致する。実装では `Dictionary` の列挙順に依存せず、検証時に構築した順序付き配列で保持することで `net48` / `netstandard2.0` / `net10.0` 間のバイト完全一致を保証する。 |
| 重複の扱い | 同一重複（`a→b` が複数回）は先出 1 件に集約して出力。競合重複（`a→b` と `a→c`）は入力検証段階でエラー（終了コード 3）として拒否。 | `DegradationMap.Validate` の仕様と一致。 |

---

### 5.3 除去レポート設計

除去されたエントリの確認手段を用途別に 3 層で提供する。

1. **標準エラーのサマリ（既定、`--quiet` で抑制）**:
   ```text
   入力 external 1200件 (重複集約 2件) SHA-256 <source_sha256>
   絞り込み cp932 残存 850件 除去 350件 出力 SHA-256 <output_sha256>
   ```
   （`--dry-run` 時は末尾に ` (Dry Run)` を付与。出力 SHA-256 はメモリ上またはストリーム計算で算出して表示する。）
2. **標準エラーの除去明細（`--verbose` 指定時、最大 500 件）**:
   ```text
   除去 𠮷 U+20BB7 → 吉 U+5409 CP932到達不可
   除去 か゚ U+304B U+309A → 画 U+753B CP932到達不可(複合文字)
   ```
   制御文字は既存の `Runner.Display(token)` を使い `[U+0000]` 形式で安全に表示する。500 件超の場合は `... 他 N 件省略（全件は --report を指定）` を出力する。
3. **除去レポート CSV（`--report FILE` 指定時、全件出力）**:
   - UTF-8 BOM 付き、CRLF、ヘッダーあり。
   - 列定義: `SourceLine,Source,SourceCode,Target,TargetCode,Reason`
     - `SourceLine`: 元マップ CSV での 1 起点行番号（先出位置）
     - `Source` / `Target`: 元文字・先文字（`--excel-safe` 指定時は `ConversionLog` と同じく式開始文字・制御文字を安全化。制御文字・改行は CSV 引用符で保持、復元は `SourceCode`/`TargetCode` を正とする）
     - `SourceCode` / `TargetCode`: `CharacterSetValidator.Points(...)` の `U+XXXX` 表記
     - `Reason`: `CP932到達不可`（複合文字の場合は `CP932到達不可(複合文字)` など）
   - 除去件数が 0 件でも `--report` が指定された場合はヘッダー行のみの CSV を出力する（監査証跡として「除去 0 件」を記録可能にする）。
4. **（任意拡張）`validate-map --input-encoding cp932`**:
   - 出力ファイルを作らずに「指定入力符号化に対して到達不能なエントリ」を警告として確認したいユースケース向け。`filter-map --input-encoding cp932 --dry-run --verbose` でも同等の確認ができるため、`validate-map` 拡張は必須ではなくフェーズ 2 候補として整理する（8 節参照）。

---

### 5.4 空結果（絞り込み後 0 件）の扱い

現行の `DegradationMap.Validate`（`Map.cs` L126）は、有効なデータ行が 0 件の CSV をエラー（`"有効なデータ行がありません"`、終了コード 3）として拒否する。

#### 選択肢の比較

| 案 | 内容 | 長所 | 短所 |
|---|---|---|---|
| **案 A（推奨）**: 0 件はエラー（終了コード 3）とし、出力 CSV を生成しない | `KeptCount == 0` の場合、エラーメッセージ（例: `"絞り込み後の有効なデータ行がありません"`）を stderr に出して終了コード 3 で終了。出力 CSV は作成しない（`--dry-run` 時も終了コード 3、除去サマリ・`--verbose` 明細はエラー前に出力して原因確認可能にする）。`DegradationMap.Validate` の 0 件エラー仕様は変更しない。 | 生成されたマップは **必ず `validate-map` / `convert` で読み込み可能** という不変条件が保たれる。設定ミス（全件 CP932 外のマップを誤指定等）を即座に検知できる。既存テスト・仕様を壊さない。 | 「結果的に縮退対象が 0 件だったケースもパイプライン上で空マップとして後続へ渡したい」用途にはそのまま使えない。 |
| 案 B: `Validate` を緩和し 0 件マップを許可する | ヘッダーのみ（または BOM のみ）の CSV を有効なマップとして `convert` で使えるようにする。 | 0 件でも後続パイプラインを止めずに済む。 | 既存仕様（`MAPPING_FORMAT.md`, `CoreConversionTests` / `HostRunnerTests` の 0 件エラーテスト）への破壊的変更。空ファイルを誤ってマップ指定した業務事故を見逃すリスクが高い。 |
| 案 C: 既定は案 A、`--allow-empty` 指定時のみ空 CSV を出力（ただし変換には使えない旨を明記） | 明示フラグ時のみヘッダーのみ CSV を出力し、終了コード 0。 | 監査用に空ファイルを出力したい特殊な自動化に対応可能。 | 生成した CSV をそのまま `convert --map` に渡すと終了コード 3 になる不整合が残る。 |

**推奨**: **案 A** を採用する。`DegradationMap.Validate` の 0 件拒否は安全装置として維持し、`filter-map` の出力は常に有効な縮退マップであることを保証する。もし運用上「絞り込み後 0 件ならマップなし（無変換）で続行したい」場合は、呼び出し側スクリプトで終了コードや `--dry-run` 結果を見て判断する設計が安全である。

---

### 5.5 安全性設計

本製品のファイル安全性原則（`docs/SECURITY.md`、`src/JisDegradation.Core/Files.cs`）に完全準拠する。

1. **既存ファイルの上書き禁止**:
   - 出力マップ CSV (`--output`) および除去レポート CSV (`--report`) は、どちらも `new AtomicFile(path, replace: false)` で書き込む。
   - 出力先が既に存在する場合やディレクトリの場合は、`AtomicFile` / 事前検査により **終了コード 6** で失敗し、既存ファイルを一切変更しない（`export-map` / `export-charset` と同一方針）。
   - 一時ファイル（`*.jis-tmp`）へ全量書き込み・`Flush(true)` 後に `Commit` で原子的に移動し、途中失敗・キャンセル時は一時ファイルを削除する。
2. **パス検証と入出力同一パス禁止**:
   - `--map`（外部ファイル）、`--output`、`--report`、`--args-file` のすべてに `BatchPlanner.Safe(path)` を適用し、シンボリックリンク／ジャンクション（既存祖先含む）および Windows 特殊パス（`CON`, `NUL`, `\\?\`, 末尾空白・ドット等）を拒否する（終了コード 2）。
   - `BatchPlanner.ValidateOutputPaths(outputs, reserved)` により、`--map` と `--output` が同一パス、`--map` と `--report` が同一パス、`--output` と `--report` が同一パス、またはいずれかが他方の親ディレクトリと競合するケースを事前エラー（終了コード 2）で拒否する。
3. **Dry Run (`--dry-run`)**:
   - 出力 CSV を作成せずに検証・絞り込み・件数・除去内容を確認できる `--dry-run` を提供する。
   - `--dry-run` 時も `--output` が指定されていればパス安全性・競合チェックは実行する（実行本番時の失敗を事前に防ぐ）。

---

### 5.6 GUI 設計（`JisDegradation.App`）

`AGENTS.md` の方針「CLI 仕様変更は GUI と docs とテストにも反映」および `docs/ARCHITECTURE.md`（ADR 1: GUI と両 CLI は共通の引数列を `Runner.Run` に渡す）に従い、Windows Forms 画面（`MainForm.cs` / `Operations.cs` / `UiText.resx`）へ組み込む。

#### マップ管理タブ（`MapTab`）への組み込み

現行の `MapTab`（`MainForm.cs` L67–71）:
```text
[Label: Sample]
[CheckBox: external]
[Field: mapFile + Browse]
[CheckBox: header]
[Field: find]
[Row: Validate | Export]
[Label: MapInfo]
[TextBox: mapInfo (Multiline, ReadOnly)]
```

追加案:
- 入力符号化選択コンボボックス `mapFilterEncoding`（`cp932` を既定、`utf8` / `utf8-bom` も選択可）を `Field("MapFilterEncoding", mapFilterEncoding)` として追加。
- 操作ボタン行に 2 ボタンを追加（または独立行 `Row(...)` として配置し小画面・大フォント 28pt でも折り返しやすくする）:
  - **「絞り込みプレビュー(&P)」** (`FilterPreview`): `filter-map --input-encoding <選択値> --map ... --dry-run --verbose` を `Run(args, mapInfo)` で実行し、件数サマリと除去候補（最大 500 件）を `mapInfo` に表示する。
  - **「絞り込み CSV を書き出す(&F)」** (`FilterExport`): 既存の `SaveAs(".csv")`（既存ファイル拒否・拡張子 `.csv` チェック済み）で新規保存先を選択し、`filter-map --input-encoding <選択値> --map ... --output <path> --verbose` を `Run(args, mapInfo)` で実行して結果を `mapInfo` に表示する。
- 実行はすべて既存の `Run(args, mapInfo)`（バックグラウンド `Work(...)` + `CancellationToken` + `Diagnostics` + `Runner.Run`）を通すため、キャンセル（Esc / キャンセルボタン）、プログレス表示、512 KiB 切り詰め保護がそのまま機能する。

#### CLI コマンド生成タブ（`CommandTab`）への反映

現行の `CommandTab`（`MainForm.cs` L76–80, `Operations.cs` L230–297）では `mode` コンボボックスが `テキスト` / `ファイル` / `フォルダー` の 3 択で、`ConversionArgs(mode.SelectedIndex, dry.Checked)` が引数列を生成している。

- **推奨案**: `mode` コンボボックスに 4 番目の選択肢 **「マップ絞り込み」** (`MapFilterTarget`) を追加する。
  - `tabs.SelectedIndex == 4`（`MapTab`）から `CommandTab` へ切り替えたときも自然に選択できるようにするか、ユーザー選択に委ねる。
  - `mode.SelectedIndex == 3` のとき、新規ヘルパー `FilterMapArgs(bool dryRun)` が `filter-map --input-encoding <mapFilterEncoding> --map ... [--output <mapFilterOutput>] [--dry-run] [--verbose|--quiet]` を返す（出力先テキストボックス `mapFilterOutput` を `MapTab` に設けるか、`--dry-run` 時以外は未入力なら `RequiredPath` で必須ガイドを表示）。
  - これにより、既存の `ShellCommand.Format`（PowerShell / cmd.exe、`--packed` / `--args-file` 7,800 文字超過対応、TXT / BAT / PS1 保存、コピー）が 100% 共通利用でき、GUI 生成コマンドの往復テストも既存枠組みで検証できる。

#### `UiText.resx` 追加キー候補

- `MapFilterEncoding`（「絞り込み対象符号化」）
- `MapFilterOutput`（「絞り込み出力 CSV」）
- `FilterPreview`（「絞り込みプレビュー(&P)」）
- `FilterExport`（「絞り込み CSV を書き出す(&F)」）
- `MapFilterTarget`（「マップ絞り込み」）

---

### 5.7 Core API 設計（`JisDegradation.Core`）

制約: `net48` / `netstandard2.0` / `net10.0` 共通（標準ライブラリのみ、UI・PDF 非依存）。両 CLI ホスト（`JisDegradation.exe` / `JisDegradation.Cli.exe`）で同一入力に対し完全に同一の結果・バイト列・SHA-256 になること。

#### 1. `CharacterData` への到達可能性判定追加（`CharacterData.cs`）

```csharp
/// <summary>1トークンが Windows-31J (CP932) の復号で到達可能か。</summary>
public static bool CanDecode932(string token)
{
    if (string.IsNullOrEmpty(token) || token.Length != 1) return false;
    char c = token[0];
    return !char.IsSurrogate(c) && DecodeCodes.ContainsKey(c);
}

/// <summary>1トークンが指定の入力符号化の復号・トークン化で到達可能か。</summary>
public static bool CanReachFrom(TextEncoding inputEncoding, string token)
{
    if (!Enum.IsDefined(typeof(TextEncoding), inputEncoding))
        throw new ArgumentOutOfRangeException(nameof(inputEncoding));
    if (!CharacterSetValidator.IsToken(token)) return false;
    return inputEncoding == TextEncoding.Cp932 ? CanDecode932(token) : true;
}
```

- すべて BMP 1 スカラーかつ `DecodeCodes` は静的初期化後は読み取り専用辞書のため、スレッドセーフかつ O(1) で判定できる。
- 補助平面スカラー（サロゲートペア、Length == 2）や JIS X 0213 複合文字（Length >= 2）は `token.Length != 1` で即座に `false` を返す。

#### 2. 順序保持と CSV 書出し（`Map.cs`）

- `DegradationMap` 内部に、検証時の先出順を保持する `internal KeyValuePair<string, string>[] OrderedEntries { get; }`（または `public IReadOnlyList<KeyValuePair<string, string>> OrderedEntries`）を追加する。
  - `.NET Framework 4.8` と `.NET 10` で `Dictionary` の列挙順序契約に依存せず、出力 CSV の行順・SHA-256 が 100% 決定論的に一致する。
- CSV 1 行フォーマット用の内部／公開メソッド `DegradationMap.WriteCsv(Stream output, bool includeHeader)` を用意する（UTF-8 BOM 付き、CRLF、RFC 4180 最小引用、ストリームは閉じない）。

#### 3. 絞り込みオプション・結果型（`Map.cs` または新規 `MapFilter.cs`）

```csharp
/// <summary>縮退マップの絞り込み条件。</summary>
public sealed class MapFilterOptions
{
    /// <summary>想定する入力ファイルの符号化。</summary>
    public TextEncoding InputEncoding { get; set; } = TextEncoding.Cp932;

    /// <summary>出力 CSV にヘッダー行を含めるか。</summary>
    public bool IncludeHeader { get; set; } = true;
}

/// <summary>絞り込みにより除去された 1 エントリ。</summary>
public sealed class RemovedMapEntry
{
    /// <summary>元 CSV での 1 起点行番号（先出位置）。</summary>
    public int SourceLine { get; internal set; }
    /// <summary>縮退元トークン。</summary>
    public string Source { get; internal set; }
    /// <summary>縮退先トークン。</summary>
    public string Target { get; internal set; }
    /// <summary>除去理由。</summary>
    public string Reason { get; internal set; }
}

/// <summary>縮退マップ絞り込みの結果と統計。</summary>
public sealed class DegradationMapFilterResult
{
    /// <summary>検証済み元マップ（入力エラー時は null）。</summary>
    public DegradationMap SourceMap { get; internal set; }
    /// <summary>絞り込み後マップ（入力エラーまたは残存 0 件時は null）。</summary>
    public DegradationMap FilteredMap { get; internal set; }
    /// <summary>絞り込み後の UTF-8 BOM 付き CSV バイト列（エラーまたは 0 件時は null）。</summary>
    public byte[] OutputBytes { get; internal set; }
    /// <summary>入力マップの有効エントリ数（同一重複集約後）。</summary>
    public int SourceEntryCount { get; internal set; }
    /// <summary>同一重複により集約された行数。</summary>
    public int DuplicateCount { get; internal set; }
    /// <summary>残存エントリ数。</summary>
    public int KeptCount { get; internal set; }
    /// <summary>除去されたエントリ数。</summary>
    public int RemovedCount { get; internal set; }
    /// <summary>除去されたエントリ一覧（元順序）。</summary>
    public IReadOnlyList<RemovedMapEntry> RemovedEntries { get; internal set; }
    /// <summary>検証エラーおよび空結果エラー。</summary>
    public List<string> Errors { get; } = new List<string>();
    /// <summary>入力マップの検証警告。</summary>
    public List<string> Warnings { get; } = new List<string>();
}
```

#### 4. エントリポイント

```csharp
// DegradationMap に追加
public static DegradationMapFilterResult Filter(
    byte[] data, bool hasHeader, MapFilterOptions options, CancellationToken cancel = default);
```

- `data` に対して `Validate(data, hasHeader)` と同じ厳密検証を行い、エラーがあれば即座に返す（`FilteredMap == null`）。
- 残存エントリが 0 件の場合、`Errors.Add("絞り込み後の有効なデータ行がありません")` を記録し `FilteredMap = null`, `OutputBytes = null` とする（ただし `SourceMap`, `SourceEntryCount`, `DuplicateCount`, `RemovedCount`, `RemovedEntries`, `Warnings` は埋めて返すため、CLI の `--verbose` や `--report` で原因診断が可能）。
- 残存エントリが 1 件以上の場合、元順序のまま `OutputBytes` を生成し、`DegradationMap.Validate(outputBytes, options.IncludeHeader)` で構築した `FilteredMap` を返す（これにより `FilteredMap.Sha256` は出力ファイルの BOM 込み SHA-256 と厳密に一致する）。

---

## 6. テスト計画

### 6.1 xUnit 単体・統合テスト（`tests/`、net48 / net10.0 両実行）

1. **文字集合・到達可能性テスト（`CharacterDataTests.cs`）**:
   - `CanDecode932` が `cp932.bin` の全 9,800 符号位置の復号結果（9,402 スカラー）すべてで `true` を返すこと。
   - 全 Unicode スカラー 1,112,064 件中、`CanDecode932` が `true` の件数が厳密に 9,402 件であり、`Encode932(s) >= 0` の集合と完全一致すること。
   - JIS X 0213 複合文字 25 件すべてで `CanDecode932` が `false`、`CanReachFrom(TextEncoding.Utf8, token)` が `true` であること。
   - 私用領域（`U+E000`, `U+E757`, `U+F8F0`–`U+F8F3`）、制御文字（`U+0000`, `U+001F`, `U+007F`, `U+0080`）、共通許容（161 件）、重複符号位置（`髙`, `﨑`, `∵`, `￢`）が `true` であり、`𠮷` (`U+20BB7`) や JIS X 0208 の非 CP932 9 文字（`〜` `U+301C`, `−` `U+2212`, `—` `U+2014` 等）が `false` であること。
2. **全 CP932 符号位置網羅の等価性テスト（新規 `MapFilterTests.cs`）**:
   - 以下の全カテゴリを混在させた合成テストマップを作成:
     - CP932 到達可能: 重複符号位置（`髙→高`, `﨑→崎`, `∵→・`, `￢→－`）、外字私用領域（`U+E000→亜`, `U+F8F0→い`）、制御文字（`U+0000→␣`, `U+0080→？`）、共通許容（`A→Ａ`）、自己参照（`漢→漢`）、連鎖（`亜→唖`, `唖→阿`）
     - CP932 到達不能: 補助平面（`𠮷→吉`）、JIS X 0213 複合文字（`か゚→か`）、JIS X 0208 の非 CP932 文字（`〜→～`, `−→－`）、JIS 第 3/4 水準の非 CP932 漢字（`𠂉→人`）
     - 同一重複行（`髙→高` を 2 回記載）
   - 全 9,800 CP932 符号位置を順に並べた CP932 バイトストリームを生成し、元マップと絞り込み後マップのそれぞれで全組合せ（`TargetCharacterSet`: `JisX0208`/`JisX0213`/`Unicode` × `OutputEncoding`: `Utf8`/`Utf8Bom`/`Cp932` × `UnmappableAction`: `Replace`/`Remove`、および `Abort`）を変換。
   - 出力バイト列、`DegradationStatistics` 全 8 項目、`DegradationEvent` 全件、CLI 終了コードが **完全一致** することを検証。
3. **非等価性テスト**:
   - 上記の絞り込み後マップを UTF-8 入力（`𠮷`, `か゚`, `〜` を含む）に適用し、元マップと結果が異なること（想定通りの差分）を確認。
4. **境界ケース・異常系テスト（`MapFilterTests.cs`, `HostRunnerTests.cs`）**:
   - 絞り込み後 0 件（例: `𠮷→吉` のみのマップを `cp932` で絞り込み）→ 終了コード 3、出力ファイル未作成、`RemovedCount == 1`。
   - 全件残存（除去 0 件）→ 終了コード 0、`--report` 指定時はヘッダーのみ CSV 出力。
   - 競合重複・不正 UTF-8・BOM なし・縮退先 JIS X 0213 外 → 終了コード 3、出力ファイル未作成。
   - ヘッダーあり / なし（`--map-header` / `--map-no-header`、`--output-header` / `--output-no-header`）および CSV 特殊文字（`,`、`"`、`\r`、`\n`、前後空白）の往復検証。
   - 自己参照エントリ（`漢→漢`）が除去されずに保持され、変換時の `Mapped` / `Converted` 統計が不変であること。
   - 安全性: 既存 `--output` / `--report` ファイル拒否（終了コード 6）、`--map` と `--output` / `--report` 同一パス拒否（終了コード 2）、リンク・特殊パス拒否、`--dry-run` で出力 CSV 未作成、キャンセル時（終了コード 9）に一時ファイル残存なし。

### 6.2 両ランタイム同等性テスト（`scripts/smoke.py`）

- `JisDegradation.exe` (.NET Framework 4.8) と `JisDegradation.Cli.exe` (.NET 10) の両方で、同一の外部マップに対して `filter-map --input-encoding cp932 --output ... --report ... --verbose` を実行し、出力マップ CSV バイト列（SHA-256）、除去レポート CSV バイト列、stderr 診断、終了コードが完全一致することを検証。
- 生成されたマップをそのまま両 EXE の `validate-map` および `convert --input-encoding cp932` に渡し、元マップ実行時と出力バイト列・終了コードが一致することを検証。

### 6.3 GUI およびコマンド往復テスト（`scripts/gui-test.ps1`）

- STA 上で `MainForm` を起動し、`MapTab` での外部マップ選択 → 絞り込みプレビュー → 絞り込み CSV 書き出しを実行し、UI 状態・`mapInfo` 表示・生成ファイルの妥当性を検証。
- `CommandTab` で対象「マップ絞り込み」を選択し、生成された PowerShell / cmd.exe コマンド（通常コマンドおよび `--packed` / `--args-file` 経由）を Windows PowerShell 5.1・PowerShell 7・cmd.exe で実行し、両 EXE の出力 CSV が一致することを検証。

---

## 7. ドキュメント更新箇所一覧（実装時）

| ファイル | 更新内容 |
|---|---|
| `docs/CLI_REFERENCE.md` | `filter-map` の構文、オプション、使用例、終了コード表の補足、`validate-map`/`export-map` との役割分担を追記。 |
| `docs/MAPPING_FORMAT.md` | UTF-8 用マップから SJIS (CP932) 用マップを生成する手順と、UTF-8 入力への流用禁止の注意書きを追記。 |
| `docs/GUI_MANUAL.md` | 「マップ」タブの絞り込みプレビュー・書き出し手順と、「CLI コマンド」タブの対象「マップ絞り込み」を追記。 |
| `docs/API_REFERENCE.md` | `CharacterData.CanDecode932` / `CanReachFrom`、`DegradationMap.Filter` / `WriteCsv`、`MapFilterOptions` / `DegradationMapFilterResult` / `RemovedMapEntry` の利用例と仕様を追記。 |
| `docs/TESTING.md` | 全 CP932 符号位置の等価性テスト、両 EXE での `filter-map` バイト一致検証、GUI マップ絞り込み往復テストの範囲を追記。 |
| `docs/CHARACTER_SETS.md` | 必要に応じて CP932 復号到達可能集合（9,402 件）と `filter-map` の参照リンクを追記。 |
| `README.md` / `README.en.md` | 主要機能一覧に SJIS 向けマップ絞り込み機能を簡潔に追記。 |
| `CHANGELOG.md` / `docs/RELEASE_NOTES.md` | リリース時の新機能項目として追記。 |
| `PROGRESS.md` | 実装・検証の進捗を記録。 |

---

## 8. 未決事項（判断区分の整理）

### 8.1 ユーザー判断が必要な事項

| # | 項目 | 選択肢 | 推奨 |
|---|---|---|---|
| **U1** | **絞り込み後 0 件（空結果）の扱い** | (A) 終了コード 3 でエラーにし出力 CSV を作らない（`Validate` の 0 件拒否を維持）<br>(B) `--allow-empty` 指定時のみヘッダーのみ CSV を出力（変換不可の注記付き）<br>(C) `Validate` を緩和し 0 件マップを変換に使えるようにする | **(A)**。生成したマップが必ず `validate-map`/`convert` で使える不変条件を守り、設定ミスによる無変換事故を防げる。 |
| **U2** | **`--dry-run` と `--report` 併用時の挙動** | (A) `convert --dry-run` と同じく、`--output` は作らないが `--report` CSV は保存する<br>(B) `filter-map --dry-run` では `--output` も `--report` も一切ファイルを作らない（完全無副作用） | **(A)**。既存 `convert --dry-run`（`docs/CLI_REFERENCE.md` L24:「データ・バックアップを作らない。指定したログと PDF は保存する」）と仕様が一貫し、事前に全件の除去一覧を CSV で確認してから本番出力する運用に便利。 |
| **U3** | **私用領域（外字 `Co` 1,884 件）の除外オプションの要否** | (A) 初期版は CP932 復号到達集合（9,402 件、私用領域含む）固定とし、除外オプションは設けない<br>(B) 任意フラグ `--exclude-private-use` を同時に追加する | **(A)**。業務の CP932 外字縮退が主用途であり、不用意に外字を落とす誤用を避けられる。需要が確認できてから `MapFilterOptions` に追加可能。 |
| **U4** | **`validate-map --input-encoding` 拡張を同時実装するか** | (A) 初期版は `filter-map`（`--dry-run --verbose` 含む）に集中し、`validate-map` 拡張は別タスクとする<br>(B) `validate-map` に `--input-encoding` による到達不能警告も同時実装する | **(A)**。責務を小さく保ち、`filter-map --dry-run --verbose` で同等の事前確認が可能。 |

### 8.2 実装判断でよい事項

| # | 項目 | 選択肢 | 推奨 |
|---|---|---|---|
| **I1** | **`--output-header` / `--output-no-header` 省略時の既定** | (A) 入力マップのヘッダー有無に追従（`builtin` はヘッダーあり）<br>(B) 常にヘッダーあり（`MAPPING_FORMAT.md` 標準） | **(A)**。`no-header.csv` を入力にした際に明示指定なしで形式を維持でき、明示切替も `--output-header` / `--output-no-header` で可能。 |
| **I2** | **出力 CSV の並び順** | (A) 元マップの出現順（先出順）を維持<br>(B) Unicode スカラー順に整列 | **(A)**。元マップとの `diff` が見やすく、`validate-map` の表示順とも一致する。`OrderedEntries` 配列で両ランタイムの決定性を保証する。 |
| **I3** | **GUI の「CLI コマンド」タブ統合方式** | (A) `mode` コンボボックスに「マップ絞り込み」を追加し `ShellCommand` を共有<br>(B) `MapTab` 内に専用のコマンドコピーボタンを追加 | **(A)**。既存の PowerShell/cmd.exe 切替、TXT/BAT/PS1 保存、`--packed`/`--args-file` 仕組みを重複なく再利用できる。 |
| **I4** | **Core API のファイル配置** | (A) `src/JisDegradation.Core/Map.cs` に追記<br>(B) `src/JisDegradation.Core/MapFilter.cs` として分離 | **(B)**。`Map.cs`（現在 199 行）の肥大化を防ぎ、検証と絞り込みの責務を見通しよく分離できる。 |
