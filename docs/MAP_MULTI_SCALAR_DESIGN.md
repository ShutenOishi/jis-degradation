# 複数スカラー縮退元・縮退先および変換順ソート設計書

## 1. 背景と目的

従来の縮退マップ CSV は、縮退元・縮退先ともに「1 文字（1 Unicode スカラー、または JIS X 0213 の 2 スカラー結合文字 25 種）」に制限されていた。そのため、実務で頻出する次のような縮退ルールを記述できなかった。

- 半角カタカナの濁点・半濁点結合（例: `ｶﾞ → ガ`, `ﾊﾟ → パ`）や、基底文字＋結合濁点・半濁点（例: `カ + U+3099 → ガ`）
- 1 文字から複数文字への展開（例: `㈱ → (株)`, `№ → No.`, `㎝ → cm`）
- 空白文字同士の縮退（例: 全角空白 `　` → 半角空白 ` `、連続空白 `  ` → ` `、タブ `\t` → ` `）
- 複数スカラー縮退元を優先適用順（変換順）に並べ替えて人間が視認・保守しやすくする出力

本設計では、1 パス・マップ優先・非再帰変換、文字集合と符号化方式の分離、暗黙の正規化禁止といった既存不変条件を維持したまま、縮退元・縮退先の複数スカラー対応、空白同士の縮退、および `filter-map --sort` を導入する。

## 2. 確定した仕様判断

| 項目 | 決定内容 |
|---|---|
| 縮退先の複数スカラー対応（U1） | 縮退先にも 1〜8 Unicode スカラーを許可する（空文字列は引き続きエラー）。縮退先の文字種を JIS X 0213 厳密集合に限定せず、一般スカラー列を受理し、構成トークンに JIS X 0213 厳密・共通許容のどちらにも属さない文字がある場合は警告を出力する。 |
| `filter-map --sort` 既定値（U2） | 既定は `preserve`（入力順保持）。`--sort conversion` で変換順ソート（スカラー数降順 → Unicode スカラー昇順）。`--sort` 単独指定も受理する。 |
| 最大スカラー数（U3） | 縮退元・縮退先ともに最大 8 Unicode スカラー（`CharacterSetValidator.MaxSourceScalars = 8`, `CharacterSetValidator.MaxTargetScalars = 8`）。 |
| 空白の扱い（U4） | 2〜8 スカラーの混在列における先頭・末尾空白はエラーとする。例外として、空白文字のみで構成される 1〜8 スカラー列は縮退元・縮退先のいずれでも許可する。 |
| CP932 除去理由・タイブレーク・PDF・一覧順・レポート順（I1〜I5） | JIS 複合 25 種は引き続き `CP932到達不可(複合文字)`、同長タイブレークは Unicode スカラー昇順、PDF は空白のみを `[U+....]`・印字可能複数スカラーを文字列＋符号位置で表示、`validate-map` は `OrderedEntries` を使用、`--report` は `SourceLine` 昇順を維持する。 |

## 3. 縮退マップ仕様と検証（`DegradationMap`）

### 3.1 スカラー数と空白文字の定義

- 縮退元・縮退先ともに 1〜8 Unicode スカラーを受理する。サロゲートペアは 1 スカラーとして数える。空文字列（0 スカラー）および 9 スカラー以上はエラー。
- マップ検証における空白文字（`CharacterSetValidator.IsMapWhitespace(int scalar)`）は次の 16 スカラーで決定的に定義する。
  - `U+0009`（TAB）, `U+0020`（SPACE）, `U+00A0`（NO-BREAK SPACE）, `U+1680`（OGHAM SPACE MARK）, `U+2000`–`U+200A`（EN QUAD〜HAIR SPACE）, `U+202F`（NARROW NO-BREAK SPACE）, `U+205F`（MEDIUM MATHEMATICAL SPACE）, `U+3000`（IDEOGRAPHIC SPACE）
- 2〜8 スカラー列では制御文字（`U+0009` を除く C0/C1 制御文字、`U+000D`/`U+000A` の CR/LF を含む）をエラーとする。1 スカラー単独の `\t`, `\r`, `\n`, `\0` 等は従来どおり許可する。
- 2〜8 スカラー列で空白以外の文字を含む場合、先頭または末尾が空白文字であればエラーとする（CSV 編集時の意図しない前後スペース混入を防止するため）。空白文字のみで構成される 1〜8 スカラー列は例外として許可する。

### 3.2 縮退先の文字種検査（U1=B）

- 縮退先は構成トークン列（JIS X 0213 の 2 スカラー結合文字 25 種は 1 トークン、それ以外は 1 スカラー = 1 トークン）に分解して検証する。
- 各構成トークンが `CharacterData.Common` でも `CharacterData.Contains(CharacterSet.JisX0213)` でもない場合、エラーにはせず警告（`縮退先に JIS X 0213・共通許容外の文字を含む`）を記録する。これにより、ASCII・半角カナ・空白（共通許容）や将来の独自縮退先（Unicode 出力向け等）を警告なし／警告付きで柔軟に扱える。
- 出力時の安全性は `DegradationEngine` 側の出力文字集合チェックおよび CP932 厳密符号化チェックで保証する。

### 3.3 優先順・ヘッダー判定・トライ構造

- `DegradationMap.CompareConversionOrder(string left, string right)` により、変換優先順（スカラー数降順、同長時はスカラー値昇順）を定義する。
- 複数スカラー縮退元の検索用に、イミュータブルな前置トライ（`TrieNode`）を構築する。単一スカラーのみで構成されるマップでは従来と同等の高速パスを維持する。
- `hasHeader == false` の場合、1 行目が既知のヘッダー（`縮退元,縮退先` または `from,to` 等）であればヘッダー行誤読としてエラーとする（複数スカラー許可に伴いヘッダー行が誤ってエントリとして通るのを防ぐため）。

## 4. 変換エンジン（`DegradationEngine`）

### 4.1 先読みリングバッファと最長一致

- ストリーミング入力のトークナイザは `maxLookahead = Math.Max(2, map.MaxSourceScalars)` のリングバッファでスカラーを先読みする。
- 変換位置の先頭スカラーがトライの根に存在する場合、最長一致探索を行う。
  - JIS X 0213 の 2 スカラー結合文字（例: `か゚` = `U+304B U+309A`）が入力先頭にある場合、1 スカラーだけの縮退元（例: `か`）で結合文字を分断してはならない。結合文字全体（2 スカラー以上）に一致する縮退元がある場合のみ採用し、なければ結合文字全体を 1 トークンとして非マップ経路へ渡す。
- 縮退元が一致した場合、1 パス・非再帰で縮退先をそのまま出力検査へ渡す（縮退先を再入力して連鎖変換しない）。

### 4.2 複数スカラー縮退先の出力検査

- マップ変換後の縮退先（複数スカラーを含む）は、構成トークン単位で `CommonAllowed || Contains(TargetCharacterSet)` をすべて満たし、さらに出力符号化が CP932 の場合は全スカラーが CP932 で厳密符号化可能であることを確認する。
- いずれか 1 トークンでも出力条件を満たさない場合、変換不能（unmappable）として `--on-unmappable`（`replace` / `abort` / `remove`）を適用する。これにより、マップ検証を緩めても出力文字集合・符号化保証は一切損なわれない。

## 5. マップ絞り込みと変換順ソート（`MapFilter`）

### 5.1 入出力範囲の複数スカラー判定

- `CharacterData.MatchesSourceRange(MapTokenRange range, string token, bool includeCommon)` および `CharacterData.MatchesTargetRange(MapTokenRange range, string token, bool includeCommon)` は、対象文字列を構成トークン列（JIS 複合 25 種考慮）に分解し、**全構成トークンが条件を満たす場合（AND）**に一致と判定する。
- `cp932` 範囲は「全スカラーが CP932 復号到達可能（かつ 2 スカラー結合文字そのものは CP932 単一文字としては到達不可のため `CP932到達不可(複合文字)` を維持）」で判定する。
- `MapFilterOptions` の拡張:
  - `TargetRange` の既定値を `MapTokenRange.Unicode` に変更（U1=B により共通許容文字や一般スカラー列の縮退先が `--input-encoding cp932` や `--sort conversion` 単独実行で意図せず除外されないようにするため）。
  - `IncludeCommonInTarget`（既定 `false`、`--include-common` 指定時は入出力両方の JIS 範囲に適用）。
  - `SortOrder`（`MapSortOrder.Preserve` / `MapSortOrder.Conversion`、既定 `Preserve`）。

### 5.2 変換順ソート

- `SortOrder == MapSortOrder.Conversion` の場合、残存エントリ（`KeptEntries`）を `DegradationMap.CompareConversionOrder` でソートして出力 CSV に書き出す。
- 除去エントリ（`RemovedEntries`）および `--report` CSV は元ファイルとの照合を容易にするため `SourceLine` 昇順を維持する。

## 6. レポート・CLI・GUI への統合

- **PDF レポート（`PdfReport`）**:
  - 空白のみの文字列は視認性のため符号位置表記 `[U+....]`（複数スカラー時はスペース区切り）で表示する。
  - 印字可能な複数スカラー列は、全グリフがフォールバックなしで描画可能な場合に文字列と改行＋符号位置を併記し、描画できないグリフを含む場合は `[U+....]` 表記にフォールバックする。
- **CLI（`Arguments` / `Runner`）**:
  - `filter-map` に `--sort preserve|conversion` を追加。範囲オプションなしでの `--sort` 単独指定を受理する。
  - `--include-common` は `--source-range` / `--target-range` のうち `jis0208` / `jis0213` が指定された側へ対称に適用する。
  - `validate-map` の一覧出力は `OrderedEntries`（定義順）を使用する。
- **GUI（`MainForm` / `Operations` / `UiText.resx`）**:
  - マップタブに「出力並び順（`MapFilterSort`: `preserve` / `conversion`）」を追加し、`MapFilterTargetRange` の既定選択を `unicode` に変更。
  - コマンド生成タブ（`FilterMapArgs`）へ `--sort` を反映し、GUI 実行と生成コマンド実行のバイト一致を維持する。

## 7. 互換性と非目標

- v0.1.2 までの既存コマンド（`convert`, `convert-text`, `validate-map`, `filter-map --input-encoding cp932` 等）および公開 API はソース・バイナリ両面で後方互換を維持する（`MatchesTargetRange` は従来の 2 引数オーバーロードを維持）。
- 9 スカラー以上の任意長文字列置換、正規表現置換、Unicode 正規化（NFC/NFD/NFKC）の自動適用は本機能の非目標とする。
