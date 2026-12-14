# 縮退マップの入出力範囲指定（`filter-map` 拡張）：調査報告および設計書

本ドキュメントは、`ShutenOishi/jis-degradation`（v0.1.1 で実装済みの `filter-map` 機能）に対して、**縮退マップの縮退元（入力側）と縮退先（出力側）のそれぞれに文字範囲（JIS X 0208 / JIS X 0213 / Windows-31J / Unicode）を指定して絞り込む機能** を追加するための調査結果と詳細設計をまとめたものである。

- 対象ベースコミット: `main` (`61e6ea2`, タグ `v0.1.1`)
- 前提ドキュメント・実装: `docs/MAP_FILTER_DESIGN.md`、`src/JisDegradation.Core/MapFilter.cs`、`src/JisDegradation.Core/CharacterData.cs`、`src/JisDegradation.CommandLine/Arguments.cs`、`src/JisDegradation.CommandLine/Runner.cs`、`src/JisDegradation.App/MainForm.cs`、`src/JisDegradation.App/Operations.cs`
- 文書配置方針: 既存の `docs/MAP_FILTER_DESIGN.md` は v0.1.1（PR #1/#2）の調査・設計記録として完結しており約 500 行に達するため、履歴の可読性と監査性を保つ目的で本書 `docs/MAP_FILTER_RANGE_DESIGN.md` として新規作成した。
- 非対象: 本ドキュメントでは機能実装を行わない。

## 1. 要望の解釈とスコープ

ユーザー要望:
> 「さらにこれに加えて、縮退マップを、JIS X 0208の範囲内の変換にも対応させて。入力及び出力それぞれで範囲指定できるようにして。」

### 1.1 推奨解釈（Muse 解釈の妥当性確認）

**Muse の解釈（`filter-map` の絞り込み条件を拡張し、縮退元＝入力側と縮退先＝出力側のそれぞれで残す文字範囲を指定できるようにする）は妥当であり、これを本設計の主スコープとする。**

具体的には、`filter-map` に縮退元範囲（入力側）と縮退先範囲（出力側）の指定を追加し、両方の条件を満たすエントリだけを残した縮退マップ CSV を生成する。これにより、次の代表的な運用がすべて統一的に扱える。

1. **JIS X 0208 範囲内の変換用マップ（元・先とも JIS X 0208）**: JIS X 0208 入力を JIS X 0208 内で変換（例: 第 1・第 2 水準内の異体字統一など）するためのエントリだけを抽出する。
2. **JIS X 0208 出力向けマップ（元は Unicode または CP932、先は JIS X 0208）**: 出力文字集合が `--charset jis0208` の変換で使うマップから、縮退先が JIS X 0213 追加文字（第 3・第 4 水準・追加非漢字）になっているエントリを除去する。
3. **SJIS（CP932）入出力向けマップ（元は CP932、先は CP932 または JIS X 0208）**: 現行 v0.1.1 の「CP932 入力で到達可能な縮退元のみ残す」機能は、この拡張の特殊ケース（`元 = cp932, 先 = jis0213`）として自然に包含される。

### 1.2 別解釈の検討と非採用理由

1. **`convert` / `convert-text` 側に入力文字集合の制限（例: `--input-charset jis0208`）を追加する解釈**:
   - `convert` は既に `--charset jis0208 | jis0213 | unicode`（出力文字集合）と `--input-encoding utf8 | utf8-bom | cp932`（入力バイト符号化）を独立指定できる。
   - 縮退処理の本来の役割は「出力文字集合外の入力文字をマップで出力文字集合内へ写すこと」であり、入力側を JIS X 0208 に制限して範囲外を拒否すると、`髙`・`﨑`・`𠮷` などの外字・拡張漢字を縮退できなくなる。
   - ユーザー要望も「縮退マップを〜対応させて」と明示しており、v0.1.1 の `filter-map` の延長線上にある。したがって **`convert` 側への入力範囲オプション追加は本タスクの対象外** とする（将来「入力ファイルが JIS X 0208 のみか検査する監査機能」が別途要望された場合に独立機能として検討する）。
2. **縮退先が JIS X 0208 範囲外のエントリを自動連鎖・自動書き換えする解釈**:
   - 例: マップに `A → B`（`B ∉ JIS X 0208`）と `B → C`（`C ∈ JIS X 0208`）があるとき、`A → C` へ自動書き換えする案。
   - これは本製品の不変条件「**一段階・非再帰・無断の正規化／置換禁止**」（`AGENTS.md` / `docs/DEGRADATION_ALGORITHM.md`）に反するため採用しない。`filter-map` はあくまで元マップの **抽出（残存／除去）** のみを行い、対応先を書き換えない。

## 2. 範囲の種類・実測件数・推奨定義

### 2.1 内蔵データ（`data/charsets/jis.bin`, `cp932.bin`, `ucd.bin`）の実測結果

v0.1.1 の内蔵バイナリ表を直接解析して実測した、各範囲候補のトークン件数と内訳は以下の通りである。

| 範囲名 | 総トークン数 | 共通許容 (`Common`) | 制御 (`Cc`) | 私用 (`Co`) | 複合文字 | ∩ `jis0208` | ∩ `jis0213` | ∩ `cp932` |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `unicode`（全有効トークン） | **1,112,089** | 161 | 65 | 137,468 | 25 | 6,879 | 11,233 | 9,402 |
| `jis0213`（厳密） | **11,233** | 0 | 0 | 0 | 25 | 6,879 | 11,233 | 7,234 |
| `jis0213` + 共通許容 | **11,394** | 161 | 3 | 0 | 25 | 6,879 | 11,233 | 7,395 |
| `jis0208`（厳密） | **6,879** | 0 | 0 | 0 | 0 | 6,879 | 6,879 | 6,870 |
| `jis0208` + 共通許容 | **7,040** | 161 | 3 | 0 | 0 | 6,879 | 6,879 | 7,031 |
| `cp932`（復号到達 = 厳密符号化可能） | **9,402** | 161 | 34 | 1,884 | 0 | 6,870 | 7,234 | 9,402 |
| `jis0213` ∩ `cp932`（参考） | **7,234** | 0 | 0 | 0 | 0 | 6,870 | 7,234 | 7,234 |
| `jis0208` ∩ `cp932`（参考） | **6,870** | 0 | 0 | 0 | 0 | 6,870 | 6,870 | 6,870 |

補足実測値:
- `unicode` の内訳は Unicode スカラー 1,112,064 個 + JIS X 0213 複合文字 25 トークン = 1,112,089 トークン（`CharacterSetValidator.IsToken` で受理される全集合）。
- `cp932` は登録 9,800 符号位置から復号される一意スカラー集合（9,402 件）と厳密符号化可能スカラー集合（9,402 件）が現行内蔵表で完全一致する（差集合 0 件）。ただし意味論としては、**縮退元（入力側）では復号到達可能性 (`CharacterData.CanDecode932`)**、**縮退先（出力側）では厳密符号化可能性 (`TextCodec.CanEncode932`)** として判定を分離する。
- `jis0208 \ cp932` は **9 文字**: `¢` (`U+00A2`), `£` (`U+00A3`), `¥` (`U+00A5`), `¬` (`U+00AC`), `—` (`U+2014`), `‖` (`U+2016`), `‾` (`U+203E`), `−` (`U+2212`), `〜` (`U+301C`)。
- `jis0213 \ jis0208` は **4,354 件**（第 3 水準 1,259、第 4 水準 2,436、追加非漢字 659、うち複合文字 25 件を含む）。
- `jis0213 \ cp932` は **3,999 件**（上記 9 文字、補助平面 303 件、複合文字 25 件等を含む）。
- 共通許容文字（`CharacterData.Common`、161 件 = ASCII 印字 `U+0020`–`U+007E` 95 件 + 半角カナ `U+FF61`–`U+FF9F` 63 件 + TAB/LF/CR 3 件）と `jis0208` / `jis0213` の積集合はいずれも **0 件**。一方、161 件すべてが `cp932` に包含される。

### 2.2 縮退元（入力側）と縮退先（出力側）の有効範囲と推奨 4 値

本設計では、入力側・出力側の両方で共通の 4 値（`unicode` / `jis0213` / `jis0208` / `cp932`）を基本範囲として推奨する。

| 範囲値 | 縮退元（入力側）での意味と件数 | 縮退先（出力側）での意味と実効件数 |
|---|---|---|
| `unicode` | 制限なし（全有効トークン **1,112,089** 件） | 制限なし（`Map.Validate` により元から JIS X 0213 厳密 **11,233** 件のみ有効のため `jis0213` と外延一致） |
| `jis0213` | JIS X 0213:2004 厳密所属（**11,233** 件） | JIS X 0213:2004 厳密所属（**11,233** 件、既定値・追加除去なし） |
| `jis0208` | JIS X 0208:1997 厳密所属（**6,879** 件） | JIS X 0208:1997 厳密所属（**6,879** 件、JIS X 0213 追加 4,354 件を除去） |
| `cp932` | Windows-31J 復号到達可能（**9,402** 件） | Windows-31J 厳密符号化可能（有効縮退先 11,233 件との積で実効 **7,234** 件、CP932 不可 3,999 件を除去） |

#### 交差集合（`jis0208` かつ `cp932` = 6,870 件）の扱い

実務では「出力文字集合 `--charset jis0208` かつ 出力符号化 `--output-encoding cp932`」で使うため、縮退先から上記 9 文字（`〜` `U+301C` 等）も同時に除外したい要求が想定される。これを実現する方式は次の 2 案がある。

- **案 A（推奨）**: 基本 4 値（`unicode` / `jis0213` / `jis0208` / `cp932`）に加え、交差範囲 `jis0208-cp932`（6,870 件）および `jis0213-cp932`（7,234 件）は初期版では導入せず、必要な場合は `filter-map` を 2 回適用するか、後述の未決事項 U3 で `jis0208-cp932` の要否を判断する。
- **案 B**: 範囲値として `jis0208-cp932`（6,870 件）も最初から許可する（あるいは `--output-encoding cp932` を別軸で併用可能にする）。

※ `builtin.csv`（`髙→高`, `﨑→崎`, `𠮷→吉`）での具体例:
- `--source-range cp932 --target-range jis0208`: `髙→高`, `﨑→崎` の **2 件残存**、`𠮷→吉` の **1 件除去**。
- `--source-range jis0208 --target-range jis0208`: `髙`・`﨑`・`𠮷` はいずれも JIS X 0208 外のため **0 件残存（終了コード 3）**。

### 2.3 共通許容文字・複合文字・私用領域・制御文字の扱い

1. **共通許容文字（161 件: ASCII 印字 95 + 半角カナ 63 + TAB/LF/CR 3）**:
   - **縮退先（出力側）**: `DegradationMap.Validate` が縮退先を厳密な JIS X 0213:2004（11,233 件）に限定しており、共通許容 161 件との重なりは **0 件** である。したがって縮退先側では共通許容を含めるか否かで結果が変わらない（現行検証仕様の緩和は行わない）。
   - **縮退元（入力側）**: `cp932` と `unicode` には共通許容 161 件が元からすべて含まれる。一方、`jis0208`（6,879 件）と `jis0213`（11,233 件）の厳密定義には共通許容が含まれない。半角カナ→全角カナ変換や ASCII 記号変換をマップに入れている利用者が `--source-range jis0208` を指定すると、それらが除去される点に注意が必要である。
   - **推奨**: 本製品の不変条件「厳密所属と共通許容の分離」に従い、**既定は厳密所属（共通許容を含めない）** とする。共通許容 161 件を縮退元に含めたい利用者向けに `--include-common` フラグを付けるか否かはユーザー判断事項（U2）とする。
2. **複合文字トークン（25 件）**:
   - `unicode` と `jis0213` にのみ含まれる。`jis0208` と `cp932` では 0 件であり、縮退元・縮退先いずれの指定でも除去対象となる。
3. **私用領域（`Co`）**:
   - `unicode` に 137,468 件、`cp932` に 1,884 件含まれる。`jis0208` / `jis0213` には 0 件。v0.1.1 確定方針（U3: 私用領域除外オプションは付けない）を踏襲し、各範囲の本来の定義にそのまま従う。
4. **制御文字（`Cc`）**:
   - `unicode` に 65 件、`cp932` に 34 件含まれる。`jis0208` / `jis0213` の厳密所属には 0 件（共通許容を含める場合のみ TAB/LF/CR の 3 件）。

## 3. CLI 設計と v0.1.1 後方互換性

### 3.1 オプション名の候補比較と推奨

| 候補 | オプション名 | 評価 |
|---|---|---|
| **案 1（推奨）** | `--source-range <range>` / `--target-range <range>` | 本製品の用語「縮退元 (`Source`)」「縮退先 (`Target`)」（`RemovedMapEntry.Source/Target`、`SourceLine`、`SourceCode`/`TargetCode`）と完全一致する。`convert` の `--input`/`--output`/`--input-encoding`/`--output-encoding` や `--charset` と概念が衝突しない。 |
| 案 2 | `--input-range <range>` / `--output-range <range>` | ユーザー要望の「入力及び出力」には近いが、CLI では `--input`/`--output` がファイルパス、`--input-encoding` がファイル符号化を指すため、「出力 CSV のエンコーディング範囲」と誤読されやすい。 |
| 案 3 | `--from-charset <range>` / `--to-charset <range>` | 本製品は「文字集合 (`charset`)」と「文字コード (`encoding`, `cp932`)」を厳密分離している。`charset` という名前に `cp932` を値として入れると不変条件の語彙が崩れる。 |

### 3.2 値・既定値・必須条件

- `--source-range`: `unicode` | `jis0213` | `jis0208` | `cp932`（省略時既定: `unicode`）
- `--target-range`: `unicode` | `jis0213` | `jis0208` | `cp932`（省略時既定: `jis0213`）
- 絞り込み条件の必須性: `--input-encoding`・`--source-range`・`--target-range` の **いずれも指定されていない場合は引数エラー（終了コード 2）** とし、無意図な無絞り込みコピーを防ぐ。いずれか 1 つ以上が指定されていれば実行可能とする。

### 3.3 既存 `--input-encoding` との関係（v0.1.1 完全互換）

v0.1.1 の既存コマンド（例: `filter-map --input-encoding cp932 --map ... --output ...`）は **破壊せずそのまま動作し続ける** ことを必須要件とする。

- `--input-encoding cp932` → 内部的に `SourceRange = MapTokenRange.Cp932` として扱う。
- `--input-encoding utf8` / `utf8-bom` → 内部的に `SourceRange = MapTokenRange.Unicode` として扱う。
- `--input-encoding` と `--target-range` の併用（例: `filter-map --input-encoding cp932 --target-range jis0208 --map ... --output ...`）: **許可する**（入力側＝`cp932`、出力側＝`jis0208` として自然に動作）。
- `--input-encoding` と `--source-range` の併用:
  - **推奨（U1 案 A）**: 競合エラー（終了コード 2、`--input-encoding と --source-range は同時に指定できません`）とする。`--map-header` / `--map-no-header` と同じく、同じ軸（縮退元）への二重指定を禁止して曖昧さを排除する。
  - 代替（U1 案 B）: 積集合（AND）として許可する（例: `--input-encoding cp932 --source-range jis0208` で 6,870 件）。ただし出力側に対称な積集合指定が存在しなくなるため、積集合が必要なら U3 で範囲値側を設計する方が一貫性が高い。
- `--input-encoding` の位置づけ: 削除・非推奨化は行わず、v0.1.1 互換かつ「入力ファイル符号化から縮退元範囲を決める短縮指定」として維持する。

### 3.4 コマンド使用例

```powershell
# 1. JIS X 0208 範囲内変換用の縮退マップ（縮退元・縮退先ともに JIS X 0208）
JisDegradation.Cli.exe filter-map --source-range jis0208 --target-range jis0208 --map full.csv --output map-0208-to-0208.csv --report removed.csv

# 2. UTF-8 入力から JIS X 0208 出力向け（縮退元は無制限、縮退先のみ JIS X 0208）
JisDegradation.Cli.exe filter-map --target-range jis0208 --map full.csv --output map-to-0208.csv

# 3. SJIS (CP932) 入力から JIS X 0208 出力向け
JisDegradation.Cli.exe filter-map --source-range cp932 --target-range jis0208 --map full.csv --output map-cp932-to-0208.csv

# 4. v0.1.1 既存コマンド（そのまま完全互換で動作）
JisDegradation.Cli.exe filter-map --input-encoding cp932 --map full.csv --output map-cp932.csv --report removed.csv
```

## 4. 組み合わせの意味論・除去レポート・統計

### 4.1 残存条件（AND）と除去区分（3 区分）

検証済み元マップの各エントリ `(source, target)` に対し、
- `sourceOk = MatchesSource(source)`
- `targetOk = MatchesTarget(target)`

を独立に評価し、`sourceOk && targetOk` の場合のみ残存させる。除去されたエントリは次の 3 区分に分類する。

| 除去区分 (`MapFilterRemovalSide`) | 条件 | `Reason` 文字列（標準） |
|---|---|---|
| `Source`（入力側範囲外） | `!sourceOk && targetOk` | `縮退元が範囲外(<sourceRange>)`（複合文字かつ `cp932` / `jis0208` 時は `(複合文字)` を付記可。例: `CP932到達不可` / `CP932到達不可(複合文字)` を `cp932` 時に維持すると v0.1.1 互換） |
| `Target`（出力側範囲外） | `sourceOk && !targetOk` | `縮退先が範囲外(<targetRange>)`（`cp932` 時は `縮退先がCP932符号化不可`） |
| `Both`（両方範囲外） | `!sourceOk && !targetOk` | `縮退元・縮退先ともに範囲外(元:<sourceRange>, 先:<targetRange>)` |

※ 理由文字列のフォーマットについて、v0.1.1 で `--input-encoding cp932` のみ指定時の既存テスト・利用者の期待（`CP932到達不可` / `CP932到達不可(複合文字)`）と整合させるか、全範囲で統一フォーマットにするかは実装判断事項（I1）として整理する（推奨: `Source` かつ `cp932` の場合は既存互換の `CP932到達不可` / `CP932到達不可(複合文字)` を維持し、それ以外は `縮退元が範囲外(jis0208)` 等とする）。

### 4.2 除去レポート CSV の列構成

現行 v0.1.1 の除去レポート CSV（`WriteRemovedReportCsv`）のヘッダーは 6 列である:
`SourceLine,Source,SourceCode,Target,TargetCode,Reason`

- **推奨**: 既存 6 列の構成は破壊せず維持し、必要なら末尾に 7 列目 `Side`（値: `source` / `target` / `both`）を追加するか、既存 6 列のまま `Reason` で判別可能にする（未決事項 I2: 既存 CSV パーサーとの互換性を重視するなら 6 列維持、機械集計を重視するなら末尾に `Side` 列追加。推奨は 7 列目 `Side` 追加だが、v0.1.1 直後の破壊を避けたい場合は 6 列維持でも可）。

### 4.3 統計と標準エラー出力（診断サマリー）

`DegradationMapFilterResult` に内訳統計を追加する。
- 既存: `SourceEntryCount`, `DuplicateCount`, `KeptCount`, `RemovedCount`
- 追加: `RemovedBySourceCount`（縮退元のみ）、`RemovedByTargetCount`（縮退先のみ）、`RemovedByBothCount`（両方）
- 不変式: `SourceEntryCount == KeptCount + RemovedCount` および `RemovedCount == RemovedBySourceCount + RemovedByTargetCount + RemovedByBothCount`

`stderr` の完了サマリー行（`--quiet` 以外）:
- 例: `絞り込み 元:cp932 先:jis0208 残存 2件 除去 1件 (元 1 / 先 0 / 両方 0) 出力 SHA-256 <64hex>`
- `--dry-run` 時は末尾に ` (Dry Run)` を付与（既存仕様維持）。
- `--verbose` 時は最大 500 件の除去エントリを `stderr` へ出力（既存仕様維持）。

## 5. 等価性分析と非等価ケースへの注意喚起

絞り込み前マップ $M$ と絞り込み後マップ $M'$ を用いて `convert` を実行した場合の等価性（出力バイト列・統計・イベント・終了コードの一致）を整理する。

### 5.1 組み合わせ別の等価性マトリクス

| `filter-map` 指定（元 × 先） | 等価性が成立する `convert` 条件 | 等価にならないケース・注意点 |
|---|---|---|
| `cp932` × `jis0213`（または `unicode`） | **任意の CP932 入力 × 全出力設定**（`jis0208`/`jis0213`/`unicode`、`utf8`/`utf8-bom`/`cp932`、`replace`/`remove`/`abort`）で **完全等価**（v0.1.1 証明済み） | UTF-8 入力に流用した場合 |
| `jis0208` × `jis0213`（または `unicode`） | **入力が JIS X 0208 厳密文字のみで構成される場合**に限り、全出力設定で完全等価 | 入力に JIS X 0208 外の文字（ASCII/半角カナ/外字/JIS 第 3・4 水準等）が 1 文字でも含まれ、それが $M$ に登録されていた場合 |
| `jis0213` × `jis0213`（または `unicode`） | **入力が JIS X 0213 厳密文字のみで構成される場合**に限り完全等価 | 入力に JIS X 0213 外の文字（外字・ASCII/半角カナ・絵文字等）が含まれる場合 |
| `unicode` × `jis0213` | 常に $M' = M$ のため **全条件で完全等価** | なし（重複集約による警告減少のみ） |
| **出力側を絞った場合**（例: `TargetRange = jis0208` または `cp932`） | **一般に完全等価にはならない**（下記 5.2 参照）。ただし「除去されたエントリの縮退元が入力に一切出現しない」場合のみ一致 | 縮退先が範囲外のため除去されたエントリの縮退元が入力に出現した場合、出力本文または統計・イベントが変化する |

### 5.2 出力側絞り込みで非等価になる具体的メカニズム（重要）

出力側を `--target-range jis0208`（または `cp932`）で絞った場合、元マップ $M$ にエントリ $A \to B$（$B \notin \text{JIS X 0208}$）が存在すると、$M'$ では $A \to B$ が除去される。このとき `convert --charset jis0208` を実行しても次の 2 パターンで挙動が変わる。

1. **$A \in \text{JIS X 0208}$ の場合（出力本文が変わる）**:
   - $M$ 使用時: `Decide` はマップ優先で $B$ を候補とし、$B \notin \text{JIS X 0208}$ のため「文字集合外」として置換（`〓`）／削除／中断になる。
   - $M'$ 使用時: $A$ がマップ未登録となり、$A$ 自身が JIS X 0208 所属のため **無変換でそのまま出力される**。
2. **$A \notin \text{JIS X 0208}$ の場合（出力本文は同じでも統計・イベントが変わる）**:
   - $M$ 使用時: `Mapped` が +1、`DegradationEvent.MappedTo = B` となり、その上で「文字集合外」で置換／削除／中断になる。
   - $M'$ 使用時: `Mapped` は +0、`DegradationEvent.MappedTo = null` となり、直接「文字集合外」で置換／削除／中断になる。
3. **`--charset jis0213` 出力に流用した場合（出力本文が変わる）**:
   - $M$ 使用時: $A \to B$ として正常縮退（`Converted`）される。
   - $M'$ 使用時: $A$ が未登録となり、$A \in \text{JIS X 0213}$ なら無変換で残り、$A \notin \text{JIS X 0213}$ なら置換／削除／中断になる。

### 5.3 非等価性に対する警告・案内方針

- **終了コードは変えない（0 のまま）**: 出力側絞り込みは利用者が意図的に縮退先を制限する操作であり、エラーや警告扱い（終了コード 1 等）にはしない。
- **`stderr` への情報通知（`--quiet` 以外）**: `RemovedByTargetCount + RemovedByBothCount > 0` の場合（縮退先範囲外で 1 件以上除去された場合）、`stderr` に 1 行の注意メッセージ（例: `注意: 縮退先の範囲指定により N 件を除去しました。除去された縮退元は変換時に未登録扱いとなります。`）を出力する。
- ドキュメント（`CLI_REFERENCE.md`, `MAPPING_FORMAT.md`, `GUI_MANUAL.md`）に上記の非等価条件を明記する。

## 6. 既存 `filter-map` 確定仕様（U1〜U4）および安全性との整合

v0.1.1 で確定した仕様をすべて踏襲する。

- **U1（空結果 0 件）**: 絞り込み後の残存エントリが 0 件の場合、終了コード `3` でエラーとし、出力 CSV を作成しない（`DegradationMap.Validate` の 0 件拒否を維持）。`--report` 指定時は除去レポート CSV を保存する。
- **U2（`--dry-run` と `--report` 併用）**: `--dry-run` 時も出力 CSV は作らず、`--report` CSV は保存する。
- **U3（私用領域除外オプション）**: 付けない。
- **U4（`validate-map` 拡張）**: 本タスクの対象外（別タスクのまま）。
- **安全性**: 既存ファイル上書き禁止（終了コード `6`）、入出力・レポート・引数ファイルの同一パス禁止（終了コード `2`、`BatchPlanner.ValidateOutputPaths`）、`AtomicFile` による原子的保存、`--output-header` / `--output-no-header` の継承ルール、元順序維持（`OrderedEntries`）、UTF-8 BOM 付き CRLF 出力をすべて維持する。

## 7. Core API 設計（`net48` / `netstandard2.0` / `net10.0` 共通）

UI / PDF 依存ゼロ、3 TFM 共通、XML ドキュメントコメント完備、両 CLI ホストで完全同一結果とする。

### 7.1 新規型と `CharacterData` 拡張

```csharp
namespace JisDegradation.Core;

/// <summary>縮退マップ絞り込みで指定するトークン範囲。</summary>
public enum MapTokenRange
{
    /// <summary>すべての有効トークン（1,112,064 スカラー + 複合文字 25 件）。</summary>
    Unicode,
    /// <summary>JIS X 0213:2004 厳密所属（11,233 トークン）。</summary>
    JisX0213,
    /// <summary>JIS X 0208:1997 厳密所属（6,879 トークン）。</summary>
    JisX0208,
    /// <summary>Windows-31J (CP932) 対応スカラー（9,402 スカラー）。</summary>
    Cp932
}

/// <summary>絞り込みにより除去された要因の区分。</summary>
public enum MapFilterRemovalSide
{
    /// <summary>縮退元（入力側）のみ範囲外。</summary>
    Source,
    /// <summary>縮退先（出力側）のみ範囲外。</summary>
    Target,
    /// <summary>縮退元・縮退先ともに範囲外。</summary>
    Both
}
```

`CharacterData` に以下の公開メソッドを追加する（既存の `CanDecode932` / `CanReachFrom` は維持）:

```csharp
/// <summary>1トークンが指定の縮退元（入力側）範囲に含まれるか判定する。</summary>
public static bool MatchesSourceRange(MapTokenRange range, string token, bool includeCommon = false)

/// <summary>1トークンが指定の縮退先（出力側）範囲に含まれるか判定する。</summary>
public static bool MatchesTargetRange(MapTokenRange range, string token)
```

- `MatchesSourceRange`:
  - `Unicode` → `CharacterSetValidator.IsToken(token)`
  - `JisX0213` → `Contains(CharacterSet.JisX0213, token) || (includeCommon && Common(token))`
  - `JisX0208` → `Contains(CharacterSet.JisX0208, token) || (includeCommon && Common(token))`
  - `Cp932` → `CanDecode932(token)`
- `MatchesTargetRange`:
  - `Unicode` → `CharacterSetValidator.IsToken(token)`
  - `JisX0213` → `Contains(CharacterSet.JisX0213, token)`
  - `JisX0208` → `Contains(CharacterSet.JisX0208, token)`
  - `Cp932` → `TextCodec.CanEncode932(token)`（`token.Length == 1 && !char.IsSurrogate(token[0]) && Encode932(token[0]) >= 0`）

### 7.2 `MapFilterOptions` / `RemovedMapEntry` / `DegradationMapFilterResult` の後方互換拡張

v0.1.1 の公開 API 呼び出し（`new MapFilterOptions { InputEncoding = TextEncoding.Cp932, IncludeHeader = true }`）を **ソース・バイナリ両面で 100% 互換維持** するため、`MapFilterOptions` を次のように拡張する。

```csharp
public sealed class MapFilterOptions
{
    /// <summary>想定する入力ファイルの符号化（SourceRange 未指定時の互換フォールバック）。</summary>
    public TextEncoding InputEncoding { get; set; } = TextEncoding.Cp932;

    /// <summary>縮退元（入力側）の許容範囲。null の場合は InputEncoding から決定する。</summary>
    public MapTokenRange? SourceRange { get; set; }

    /// <summary>縮退先（出力側）の許容範囲。既定は JIS X 0213:2004。</summary>
    public MapTokenRange TargetRange { get; set; } = MapTokenRange.JisX0213;

    /// <summary>縮退元範囲が JIS 系の場合に共通許容文字（161 文字）を含めるか（U2 採用時）。</summary>
    public bool IncludeCommonInSource { get; set; }

    /// <summary>出力 CSV にヘッダー行を含めるか。</summary>
    public bool IncludeHeader { get; set; } = true;

    /// <summary>実際に適用される縮退元範囲を解決する。</summary>
    public MapTokenRange EffectiveSourceRange =>
        SourceRange ?? (InputEncoding == TextEncoding.Cp932 ? MapTokenRange.Cp932 : MapTokenRange.Unicode);
}
```

- `RemovedMapEntry`: 既存 4 プロパティを維持し、`public MapFilterRemovalSide Side { get; internal set; }` を追加。
- `DegradationMapFilterResult`: 既存プロパティを維持し、`RemovedBySourceCount` / `RemovedByTargetCount` / `RemovedByBothCount`（いずれも `int`）を追加。
- `DegradationMap.Filter(byte[] data, bool hasHeader, MapFilterOptions options, CancellationToken cancel = default)`: 既存シグネチャをそのまま維持（破壊的変更なし）。enum 不正値は `ArgumentOutOfRangeException` で拒否。

## 8. GUI 設計（`JisDegradation.App`）

### 8.1 マップタブ（`MainForm.cs` / `UiText.resx`）

現行の「絞り込み対象符号化（`MapFilterEncoding`: `cp932`/`utf8`/`utf8-bom`）」を、入出力それぞれの範囲選択に拡張する。

- **縮退元範囲**（`MapFilterSourceRange` ComboBox）: `cp932` / `jis0208` / `jis0213` / `unicode`（既定: `cp932`）
- **縮退先範囲**（`MapFilterTargetRange` ComboBox）: `jis0213` / `jis0208` / `cp932` / `unicode`（既定: `jis0213`）
- （U2 で `--include-common` を採用する場合）チェックボックス「縮退元に共通許容（ASCII・半角カナ等）を含める（`MapFilterIncludeCommon`）」を追加（`jis0208` / `jis0213` 選択時のみ有効または常時操作可能）。
- **絞り込み出力 CSV**（`MapFilterOutput` TextBox + 参照ボタン）、**絞り込みプレビュー**（`FilterPreview`）、**絞り込み CSV を書き出す**（`FilterExport`）は現行配置を維持。
- 既定値が「元=`cp932`、先=`jis0213`」であるため、v0.1.1 と同じ操作でそのまま内蔵サンプル（`髙`/`﨑` 残存、`𠮷` 除去）のプレビュー・書き出しができる。

### 8.2 コマンド生成タブ（`Operations.cs`）

- 対象 ComboBox の第 4 項目 `マップ絞り込み`（`MapFilterTarget`）が生成する引数を `--source-range <元> --target-range <先>`（+ 必要に応じて `--include-common`）へ更新する。
- `MapFilterSourceRange` / `MapFilterTargetRange` 変更時に `UpdateCommand()` を即時反映し、PowerShell / `cmd.exe` 両形式および `.ps1`/`.bat`/`.txt` 保存に対応する。

## 9. テスト計画

実装時に追加・拡充する自動テストは次の通りである。

1. **xUnit（`tests/MapFilterTests.cs`、`net48` / `net10.0` 両ランタイム）**:
   - **範囲ごとの境界テスト**:
     - `jis0208` 境界: 第 1/2 水準・非漢字（残存）、JIS X 0213 第 3/4 水準・複合文字 25 件（除去）、CP932 専用文字 `髙`/`﨑`/外字 `U+E000`（除去）、共通許容 161 文字（厳密時は除去、U2 採用時は `--include-common` で残存）。
     - `cp932` 境界（出力側）: `jis0208 \ cp932` の 9 文字（`〜` `U+301C`, `−` `U+2212`, `—` `U+2014` 等）が縮退先 `cp932` 指定で除去されること、および `jis0208` 指定では残存すること。
     - `unicode` / `jis0213` 境界: 出力側 `unicode` と `jis0213` が同一結果になること。
   - **入出力組み合わせ・3 区分レポートテスト**:
     - `jis0208 × jis0208`、`cp932 × jis0208`、`unicode × jis0208`、`cp932 × cp932` について、`RemovedBySourceCount` / `RemovedByTargetCount` / `RemovedByBothCount` の合計一致と各 `Side` / `Reason` の検証。
   - **等価性差分検証テスト**:
     - 全 6,879 JIS X 0208 文字を入力とし、`source=jis0208, target=jis0213` で絞り込んだ前後で変換結果・統計・終了コードが完全一致すること。
     - 全 9,800 CP932 符号位置を入力とする既存等価性テストの回帰（`--input-encoding cp932` と `--source-range cp932` の両経路で一致）。
     - 非等価性の検証: `A ∈ JIS X 0208, B ∈ JIS X 0213 \ JIS X 0208` のエントリを `target=jis0208` で除去した前後で、`convert --charset jis0208` の結果が変化する（元マップは置換、除去後は無変換）ことを明示テストとして固定。
   - **後方互換・異常系テスト**:
     - v0.1.1 CLI（`--input-encoding cp932` / `utf8` / `utf8-bom`）と v0.1.1 Core API（`new MapFilterOptions { InputEncoding = ... }`）の完全回帰。
     - 競合指定（`--input-encoding` と `--source-range`、U1 案 A 時）、条件全省略（終了コード 2）、不正範囲名（終了コード 2）、空結果 0 件（終了コード 3・出力未作成・レポート作成）、既存出力上書き拒否（終了コード 6）。
2. **両 EXE バイト一致スモーク（`scripts/smoke.py`）**:
   - `JisDegradation.exe`（`net48`）と `JisDegradation.Cli.exe`（`net10.0`）の両方で `--source-range` / `--target-range` を実行し、出力 CSV・レポート CSV・標準エラー出力・終了コードのバイト完全一致を検証。
   - `Runner.Help` の全 `--[a-z-]+` フラグが `docs/CLI_REFERENCE.md` に網羅されていることも既存の自動検査で保証。
3. **GUI 往復テスト（`scripts/gui-test.ps1`）**:
   - マップタブで `MapFilterSourceRange` と `MapFilterTargetRange` を変更してプレビュー・書き出しを行い、コマンドタブ（`Target = 3`）で生成した PowerShell コマンドを両 EXE で実行した結果が GUI 書き出しとバイト一致することを検証。

## 10. ドキュメント更新箇所一覧（実装時）

- `docs/CLI_REFERENCE.md`: `filter-map` 節に `--source-range` / `--target-range`（および U2 採用時は `--include-common`）、既定値、`--input-encoding` との互換・併用規則、使用例、出力側絞り込み時の非等価注意を追記。
- `docs/MAPPING_FORMAT.md`: 入出力範囲指定によるマップ派生手順と JIS X 0208 向けマップ作成例を追記。
- `docs/GUI_MANUAL.md`: マップタブの「縮退元範囲」「縮退先範囲」およびコマンドタブ生成例を更新。
- `docs/API_REFERENCE.md`: `MapTokenRange`、`MapFilterRemovalSide`、`CharacterData.MatchesSourceRange` / `MatchesTargetRange`、`MapFilterOptions` / `RemovedMapEntry` / `DegradationMapFilterResult` の追加メンバーを追記。
- `docs/TESTING.md`: 範囲別・組み合わせ・等価性／非等価性テストの記述を更新。
- `README.md` / `README.en.md`: `filter-map` の紹介に JIS X 0208 等の入出力範囲指定を追記。
- `CHANGELOG.md`: Unreleased 節に新機能として記録。

## 11. 未決事項（ユーザー判断事項と実装判断事項）

### 11.1 ユーザー判断が必要な事項（U1〜U3）

| ID | 論点 | 選択肢 | 推奨 |
|---|---|---|---|
| **U1** | `--input-encoding` と `--source-range` を同時指定したときの扱い | **A**: 競合エラー（終了コード 2）として禁止する（`--input-encoding` と `--target-range` の併用は許可）<br>**B**: 両方の積集合（AND）として許可する（例: `cp932 ∩ jis0208` = 6,870 件） | **A**（同一軸の二重指定を避け、既存の `--map-header`/`--map-no-header` と一貫した厳格さを保つため。交差範囲が必要なら U3 で明示値として扱う方が入出力対称） |
| **U2** | `--source-range jis0208` / `jis0213` 指定時に共通許容文字（ASCII 印字・半角カナ・TAB/LF/CR の 161 件）を含めるオプションを設けるか | **A**: 初期版は厳密所属のみとし、オプションを付けない<br>**B**: 既定は厳密所属とし、`--include-common` フラグで縮退元に 161 件を追加可能にする<br>**C**: `jis0208` / `jis0213` 指定時は既定で共通許容 161 件を含める | **B**（厳密所属と共通許容の分離という不変条件を既定で守りつつ、半角カナ→全角カナ等の実務マップでも JIS X 0208 絞り込みが使えるため。シンプルさ優先なら A も有力） |
| **U3** | 交差範囲（`jis0208` かつ `cp932` = 6,870 件、`jis0213` かつ `cp932` = 7,234 件）を単一の範囲値として用意するか | **A**: 初期版は基本 4 値（`unicode` / `jis0213` / `jis0208` / `cp932`）のみとし、交差が必要な場合は 2 回適用で対応する<br>**B**: 範囲値に `jis0208-cp932`（6,870 件）を追加する（または `jis0213-cp932` も追加） | **A**（まず 4 値で CLI・GUI・API を簡潔に保ち、需要が確認された段階で追加する方が概念が明快） |

### 11.2 実装判断でよい事項（I1〜I3）

| ID | 論点 | 推奨方針 |
|---|---|---|
| **I1** | `RemovedMapEntry.Reason` の文言 | `Side == Source && EffectiveSourceRange == Cp932` は v0.1.1 互換の `CP932到達不可` / `CP932到達不可(複合文字)` を維持し、それ以外は `縮退元が範囲外(<range>)` / `縮退先が範囲外(<range>)` / `縮退元・縮退先ともに範囲外(元:<r1>, 先:<r2>)` とする。 |
| **I2** | 除去レポート CSV の列数（`Side` 列を追加するか） | 既存 6 列（`SourceLine,Source,SourceCode,Target,TargetCode,Reason`）の末尾に 7 列目 `Side`（`source`/`target`/`both`）を追加する（v0.1.1 リリース直後で外部消費者がまだ限定的かつ機械集計に有用なため）。 |
| **I3** | 既存 `MapFilter.cs` への追加配置 | `MapTokenRange` / `MapFilterRemovalSide` を含む絞り込み関連型は引き続き `src/JisDegradation.Core/MapFilter.cs` に集約し、`CharacterData.MatchesSourceRange` / `MatchesTargetRange` は `src/JisDegradation.Core/CharacterData.cs` に配置する。 |
