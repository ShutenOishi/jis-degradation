# 変更履歴

## 0.6.2 (2026-12-16)

- **GUI ラベル垂直位置ずれの修正（PR #52）**:
  - `MainForm.cs`: 単一行 `TextBox`（`Box`）を `Dock = DockStyle.None`・`Anchor = AnchorStyles.Left | AnchorStyles.Right` へ変更し、`Field` 行の `NumericUpDown`・単一 `Button`・`FlowLayoutPanel`（`Row`、`Dock = DockStyle.None`・`Anchor = AnchorStyles.Left`・`AutoSizeMode = AutoSizeMode.GrowAndShrink`・`WrapContents = false`）とあわせてラベルおよび右側コントロールを垂直中央揃えへ統一（「入力フォルダー」「出力フォルダー」「マップCSV」等の下方ズレを解消、PR #30 の `ComboBox` 見切れ対策は維持）。
  - `scripts/gui-test.ps1`: 全タブの `Field` 行（31 箇所）について `11pt` / `20pt` / `14pt` でラベル・右側コントロール・`browse` ボタンの垂直中心一致および折り返しなしを検証する `Assert-FieldLabelsAligned` を追加。

## 0.6.1 (2026-12-16)

- **不具合修正（agy レビュー・再レビュー P0）**:
  - `scan --output-encoding` 指定を `ScanOptions.Target`・`Conditions`・GUI `ScanArgs`・スモーク試験へ一貫反映。
  - `scan --suggest-map-csv` の書式を UTF-8 BOM 付き・CRLF・ヘッダー `縮退元,縮退先`・`CsvFormatting` 経由へ統一。
  - `merge-map` 検証後の `OrderedEntries` から最終 CSV を生成し、`MergedMap.Sha256`・`ResultEntryCount`・`validate-map --strict` との整合を保証。
  - VS（異体字セレクタ）開始の複数スカラーキー時に `multiOnlyVs = false` とし、高速経路と通常経路の乖離を解消。
  - `--rerun-failed` / `BatchConversionOptions.ExplicitRelativePaths` で `.`・`..`・空セグメント・ルート・`:` を拒否し、`OutputDirectory` 配下への出力境界検証を追加。あわせて `--overwrite` 由来サマリー（`path == destination`）の衝突を解消し共通親ディレクトリ計算へフォールバック。
  - `ResultsLineFilter` で既定 `summary` モード集計行（`入力 ... 適用 N 縮退 N 代替 N 削除 N`）をパースし、無変更行の誤包含および代替/削除行の見逃しを修正。
- **ビルド・セキュリティ・品質改善（agy レビュー・再レビュー P1/P2）**:
  - PDF 埋め込みフォント（`BIZ UDGothic`）を `FlateDecode` で圧縮し出力サイズを削減（約 3 MiB）。
  - GUI 既定値を `diagnostics = summary`・`mapFilterSource = unicode` へ統一し、「失敗分を再試行」で一時サマリー JSON 保持による `--rerun-failed` サブフォルダー階層維持に対応。
  - `ConversionProfile` / `SummaryJson` / `GuiUiState` の JSON パーサーを共通 `JsonMini` へ統合し、空白判定を RFC 8259 準拠（SP / HTAB / CR / LF）に厳格化。
  - `WriteSideOutputs` で `--summary-json` を最後（`--suggest-map-csv` 後）に書き出すよう変更し、`exitCode` 記録と終了コードを一致させた。
  - `sbom.cdx.json` の複合配布物ライセンスを SPDX expression（`MIT AND CC-BY-SA-2.1-JP` / `MIT AND OFL-1.1` 等）および CycloneDX 1.5 `metadata.tools.components` 形式へ更新。
  - Release ジョブへ `actions/attest-build-provenance` を追加し、`docs/RELEASE.md` に `gh attestation verify` 検証手順を追記。
  - `docs/ci/jis-degradation-scan.yml` へ最小権限 `permissions: { contents: read }` を追加し、同梱 ZIP へ `scripts/verify-checksums.ps1` と CI テンプレートを収録。
  - `HowToUse` 日英・`GUI_MANUAL.md`・`PDF.md`・`CLI_REFERENCE.md`・`Runner.Help`・`README` 日英の仕様整合と体裁を修正。

## 0.6.0 (2026-12-16)

- **【破壊的変更】`convert` 出力先の必須化（P5）**:
  - `--input FILE` または `--input-dir DIR` 指定時は `--output` / `--output-dir` / `--overwrite` の明示を必須化（未指定は終了コード `2`）。標準入力（`--input` 省略または `--input -`）時のみ出力先省略で `stdout` を維持。
- **【破壊的変更】`convert-text` オプションの厳格化**:
  - 単一文字列変換に無関係な `--stream` / `--no-stream` / `--collision` / `--backup` / `--no-backup` を終了コード `2` で拒否。
- **`scan --text-base64` 追加・ShellCommand 退避対応**:
  - `scan` でも `--text-base64` を受理し、`ShellCommand.Format` の安全退避対象に `scan --text` を追加。
- **失敗ファイルのみ再実行 `--rerun-failed` と GUI 再試行導線（P1）**:
  - `convert` / `scan` に `--rerun-failed JSON` を追加し、`--summary-json` の失敗ファイル一覧のみを再実行可能に（0 件時は正常終了し `--log` / `--csv-log` の空ヘッダーや `--pdf` / `--summary-json` / `--suggest-map-csv` も出力、存在しない JSON 指定は終了コード `4`、匿名化サマリーは拒否）。GUI「処理結果」タブにも「失敗分を再試行」ボタンを追加。
- **`scan --fail-on-changes` 向け GitHub Actions テンプレート同梱（P2）**:
  - `docs/ci/jis-degradation-scan.yml` を追加し、ドキュメントへ使い方を追記。
- **シェル補完スクリプト生成 `completion powershell|bash|zsh`（P3）**:
  - `Arguments` 定義から PowerShell / bash / zsh 向け補完スクリプトを生成する `completion` コマンドを追加（`--output FILE` 対応、両 CLI 同一仕様）。
- **未登録文字の最小追加マップ雛形出力 `scan --suggest-map-csv`（P4）**:
  - `scan` で検出された未登録の代替・削除・中断対象文字を `source,target` 形式の CSV 雛形として決定論的に出力（`--excel-safe` 対応、`merge-map` への橋渡し）。

## 0.5.0 (2026-12-16)

- **GUI / CLI 統一プロファイル（`version: 2`、破壊的変更）と `--profile` / 既定プロファイル自動読込**:
  - **破壊的変更**: `ConversionProfile` JSON を `version: 2` へ最適化。従来の `useExternalMap` + `mapFile` の 2 項目を CLI と同じ単一 `map` 項目（`"builtin"` または CSV パス、相対パスはプロファイル配置ディレクトリ基準で解決）へ統合し、省略キーは組み込み既定値を継承（部分記述可）。既定 `diagnosticsLevel` を `"summary"`、`mapFilterSourceRange` を `"unicode"` に統一し、`replacement` の 1 文字トークン検証を厳格化。旧 `version: 1` JSON は黙って無視せず移行案内付きでエラー終了します。
  - **CLI `--profile <path>` / `--no-profile` と既定プロファイル**: `convert` / `convert-text` / `validate-map` / `filter-map` / `inspect-char` / `scan` / `merge-map` / `diff-map` / `profile show` で JSON 設定ファイルを利用可能に。EXE と同階層の `JisDegradation.profile.json` を自動読込（カレントディレクトリは探索しない）。優先順位は **組み込み既定値 < EXE 同階層 `JisDegradation.profile.json` < `--profile <path>` < コマンドライン明示指定**。壊れた既定プロファイルは CLI では終了コード 2（`--no-profile` 回避案内付き）、GUI では起動を妨げずステータスと処理結果欄に警告表示。
  - **真偽値の両方向上書き**: `--no-overwrite` / `--no-continue-on-error` / `--no-details` / `--no-anonymous` / `--no-excel-safe` / `--no-warnings-as-success` / `--no-strict` / `--no-include-common` / `--summary` を追加し、プロファイルで ON にした設定を CLI で OFF へ上書き可能に。
  - **GUI 短いコマンド生成**: 「CLI コマンド」タブに「プロファイル指定で短いコマンドを生成 (`--profile`)」・プロファイルパス欄・上書き差分表示を追加し、プロファイルと異なる項目のみを出力。
- **プロファイル CLI 補助・最小差分保存・読込プレビュー改善（U2 / U3 / U6）**:
  - **CLI `profile` サブコマンド（U2）**: `profile init [--output FILE] [--minimal] [--overwrite]`（雛形生成）、`profile validate FILE`（JSON・項目値・バージョン検証）、`profile show [--profile JSON | --no-profile] [--minimal]`（適用結果の有効設定表示）を追加。
  - **最小差分プロファイル保存（U3）**: CLI の `--minimal` 指定に加え、GUI「変換設定」タブへ「既定値との差分のみ保存」チェックボックスを追加し、`version` と既定値から変更した項目のみを保存可能に。
  - **GUI プロファイル読込プレビュー改善（U6）**: `ConversionProfile.FormatGroupedChanges` により、プロファイル読込時の確認ダイアログと処理結果欄で変更件数／維持件数および「[変換設定]」「[マップ設定]」のグループ別差分を表示。
- **事前チェック専用コマンド `scan` と機械可読サマリー `--summary-json`（A1 / A4）**:
  - **事前チェック `scan`（A1）**: 出力ファイルを一切作成せず、テキスト・ファイル・フォルダー・標準入力の縮退対象・代替対象・エラー件数を走査・集計する `scan` サブコマンドを追加（`--fail-on-changes` 指定時は 1 件以上の縮退・代替検出で終了コード `1`）。GUI「CLI コマンド」タブの対象選択にも「事前チェック (scan)」を追加。
  - **JSON サマリー `--summary-json`（A4）**: `convert` / `convert-text` / `scan` に `--summary-json JSON` を追加し、総計・ファイル別集計・マップハッシュ・終了コードを UTF-8 JSON（`version: 1`、既存ファイル上書き禁止・予約パス重複検査・`--anonymous` 対応）で出力可能に。
- **標準入力・標準出力の真のストリーミング対応と `--packed` 廃止（A3 / U7）**:
  - **ストリーミング出力（A3）**: `convert` / `convert-text` の標準出力出力（`--output -` または省略時）に `--stream` / `--no-stream` を追加。既定では不正入力・`abort` 時の部分出力抑止（一時スプール）を維持し、`--stream` 指定時は一時ファイルを介さず直接 `stdout` へ逐次ストリーミング出力。
  - **【破壊的変更】`--packed` 廃止と `--args-file` 整理（U7）**: `--packed` を廃止（指定時は移行案内付きで終了コード `2`）。GUI「CLI コマンド」タブでは特殊文字を含む引数のみを PowerShell `FromBase64String`（`convert-text` では `--text-base64`）で安全に退避し、可読なコマンドを生成。7,800 文字超過時の `--args-file` は維持。
- **カスタムマップの統合・差分比較コマンド追加（A5）**:
  - `merge-map`: ベースマップ（既定 `builtin`、または `--base CSV`）へ 1 つ以上の `--override CSV` を統合して検証済み CSV を出力（`--on-conflict override|error`、`--sort preserve|conversion`、`--dry-run`、自己参照除外・非循環連鎖解決に対応）。
  - `diff-map`: 2 つのマップ（`--old builtin|CSV` と `--new builtin|CSV`）を比較し、追加・削除・変更エントリをテキスト（`--format txt`）または CSV（`--format csv`、`--excel-safe` 対応）で出力。
  - Core API に `DegradationMap.Merge` / `DegradationMap.Diff`（`MapMergeOptions`、`DegradationMapMergeResult`、`DegradationMapDiffResult` 等）を追加。
- **MJ 縮退マップ専用配布 ZIP の同梱**:
  - MJ 縮退マップのみを再利用したい利用者向けに `jis-degradation-0.5.0-mj-map.zip` をリリース配布物へ追加。最小限 CSV（21,623 件）・生 CSV（自己参照含む 31,677 件）・全件メタデータ CSV（64,200 行 / 58,862 MJ 文字図形）・検証／重複ペア追跡レポート・CC BY-SA 2.1 JP ライセンス文書を同梱（`tools/generate-mj-map` で決定論的生成）。
- **GUI 使い勝手向上・レイアウト修正（A2 / U1 / U4 / タブ順 / コンボボックス修正）**:
  - **処理結果タブ表示フィルタ・件数サマリー（A2）**: 「すべて表示／変更・注意のみ／警告・エラーのみ」フィルタと件数サマリーを追加（`ResultsLineFilter`）。
  - **ドラッグ＆ドロップ全面対応・UI 状態／履歴記憶（U1 / U4）**: テキスト・複数ファイル・入出力フォルダー・マップ・プロファイル JSON・フォーム全体への D&D に対応。フォント・ウィンドウサイズと最近使ったパス履歴（最大 8 件）を `%LOCALAPPDATA%\JisDegradation\ui-state.json` へ保存し「履歴」ボタンから再選択可能に。
  - **タブ順整理・コンボボックス見切れ修正**: GUI タブを利用頻度に合わせた順序へ整理し、Windows 11 / 高 DPI・フォント変更時にコンボボックス下端が見切れるレイアウト不具合を修正。
- **配布物 SHA-256 検証補助・v0.4.0 不具合修正（U5）**:
  - `scripts/verify-checksums.ps1` および `README.md` / `README.en.md` / `HowToUse.ja.txt` / `HowToUse.en.txt` へ SHA-256 検証ワンライナーを追記。
  - v0.4.0 時点の不具合修正（並列処理・診断・CLI/GUI 整合性の修正）を反映。

## 0.4.0 (2026-12-15)

- **内蔵マップの MJ 縮退マップ 1.2.0（21,623 件）組み込み**:
  - 標準内蔵マップ（`builtin`）を自作サンプル 3 件から、公式の MJ 縮退マップ 一意な変換表 Ver.1.2.0（`MJSU.1.2.0.json`）および MJ 文字情報一覧表 Ver.006.02（`mji.00602.xlsx`）から生成した `data/mappings/mj-degradation-1.2.0.csv`（21,623 件、単一スカラー 12,561 + IVS 8,973 + SVS 89、全縮退先 JIS X 0213 内、診断 0 件、CC BY-SA 2.1 JP）へ置き換え、`Deflate` 圧縮埋め込みリソースとして同梱（`export-map` で原本バイト一致 CSV を取り出し可能、`licenses/CC-BY-SA-2.1-JP.txt` を各配布物・NuGet パッケージに同梱）。旧 `data/mappings/builtin.csv`（サンプル 3 件）は廃止。
  - 未登録の IVS / SVS（`U+E0100..U+E01EF` / `U+FE00..U+FE0F`）が入力された際に基底文字だけを単独消費して異体字セレクタを取り残さないようトークン化を改善し、あわせて 2 スカラー縮退元が IVS / SVS のみで構成されるマップ向けの高速パス最適化を追加。

- **GUI「マップ」タブの診断種別フィルタ・検証オプション拡張**:
  - 「診断一覧を出力」で診断種別（`all` または `error` / `self-ref` / `chain` / `cycle` / `cycle-entry` / `duplicate` / `outside-0213` のカンマ区切り、CLI `--diagnostics-kind` と同一仕様）を選べるようにし、診断一覧 CSV の保存先指定と合わせて「CLI コマンド」タブに「マップ検証（`validate-map`）」対象を追加。
- **`validate-map --strict` の追加**:
  - 検証警告が 1 件以上ある場合に終了コード `1` を返すオプトインオプション `--strict` を追加（既定の終了コード `0`・エラー優先の終了コード `3` は維持。`--diagnostics-csv` 保存および `--quiet` 時の終了コード判定も一貫動作）。GUI「マップ」タブの「警告もエラー扱い（`--strict`）」および CLI コマンド生成にも対応。
- **GUI 変換設定プロファイル（JSON）の保存・読込**:
  - 「変換設定」タブに「設定プロファイルを保存」「設定プロファイルを読み込む」を追加。変換設定・マップ設定の 28 項目をバージョン付き JSON（`version: 1`）としてオフライン保存・読込でき、既存ファイル上書き前の明示確認、厳格なスキーマ検証（破損 JSON・未知キー・重複キー・範囲外値・矛盾組合せを拒否）、および読込前の変更差分一覧確認に対応。
- **複数ファイル並列変換 `--jobs N` の追加**:
  - `convert` に `--jobs N`（`1..64`、既定 `1`）を追加。複数ファイル変換を最大 `N` 並列で実行しつつ、出力ファイル・TXT/CSV/詳細ログ・PDF レポート・`--verbose` 出力・サマリー・終了コードを `--jobs 1` と決定論的に一致させる（単一ファイル内チャンク並列は行わない）。GUI「変換設定」タブの「並列数」および CLI コマンド生成にも対応。
- **確認事項 2 件の対応**:
  - `validate-map --diagnostics-kind` を `--diagnostics-csv` なしで単独指定した場合は引数エラー（終了コード `2`）を返すよう厳格化。
  - 自己参照除外 ON 時の除外済み自己参照行に対する診断・警告（`自己参照（除外）` およびその行の `TargetOutsideJis0213`）を抑止できる `--hide-excluded-self-ref`（既定は従来どおり表示する `--show-excluded-self-ref`。`--keep-self-ref` との同時指定はエラー）を CLI・GUI・Core API（`MapLoadOptions.SuppressExcludedSelfReferenceDiagnostics` / `MapFilterOptions.SuppressExcludedSelfReferenceDiagnostics`）へ追加。抑止時でもマップ概要および診断サマリーの除外件数表示（`自己参照除外 N件`）は維持。

## 0.3.0 (2026-12-15)

- **文字検索の不具合修正・拡張（`docs/SEARCH_AND_MAP_DESIGN.md`）**:
  - `inspect-char` および GUI「文字検索」タブで 1〜8 Unicode スカラー（JIS 複合文字・IVS 異体字・絵文字+VS16・NFD 結合文字・複数スカラー縮退元等）を受理し、構成スカラーごとの詳細と全体のマップ照合・連鎖解決経路を表示するよう拡張（不具合 1 / B-01・U5=A）。
  - GUI「文字検索」欄にマップ検証の警告・概要行が混入し「処理結果」タブも上書きされる不具合を修正（不具合 2 / B-02）。
  - 複数スカラー縮退先（例: `㈱→(株)`）が `候補出力可 False` と誤判定される不具合を修正（B-03）。
  - 外部マップにエラーや未指定がある場合でも文字属性自体は常に表示し、マップ欄に読込エラーを明示するよう改善（B-04 / U6=A）。
  - `--codepoint` の範囲外・サロゲート入力に対する日本語エラー化（B-05）、`validate-map --search` の `--` 始まり引数対応（B-06）・コードポイント検索および一致件数表示（B-07）を追加。
- **マップ診断一覧の CSV 出力（U4=A / B-08）**:
  - Core に構造化診断モデル `MapDiagnostic` と 3 色 DFS による分類（エラー・自己参照・連鎖・循環・循環合流・重複・JIS0213範囲外）を導入し、`validate-map --diagnostics-csv`（`--diagnostics-kind` 種別フィルタ・`--excel-safe` 対応・上書き禁止）および GUI マップタブの「診断一覧を出力」ボタンを追加。
- **自己参照除外（既定 ON・U1=B）および非循環連鎖の読込時静的平坦化（既定 ON・U2=B・U3=A）**:
  - マップ読込時の既定動作として、先に自己参照（`a→a`）を除外し、続いて非循環連鎖（完全一致の `a→b`, `b→c` ⇒ `a→c`）を静的に平坦化（循環・循環合流がある場合は検証エラー・終了コード 3）。変換エンジン本体の 1 パス・非再帰不変条件および高速パスは維持。
  - 従来挙動に戻す無効化オプション `--keep-self-ref` / `--no-resolve-chains`（および対称の `--exclude-self-ref` / `--resolve-chains`）を CLI（`convert` / `convert-text` / `validate-map` / `filter-map` / `inspect-char`）と GUI マップタブ・CLI コマンド生成へ追加。除外・解決件数は診断行・サマリーに明示。

## 0.2.3 (2026-12-15)

- 単体 EXE 利用者向けのオフライン使い方ガイド `HowToUse.ja.txt`（日本語版）・`HowToUse.en.txt`（英語版、いずれも UTF-8 BOM 付き・CRLF）を追加し、GitHub Releases 添付物（計 13 点、`SHA256SUMS.txt` 対象 12 点）および配布 ZIP（`windows.zip` / `cli-win-x64.zip` / `sdk.zip`）に収録。あわせて `scripts/package.py --check-howtouse` および CI・スモーク検証を追加。

## 0.2.2 (2026-12-15)

- CLI の Native AOT 化（`docs/SPEED2_DESIGN.md` S1）: `JisDegradation.Cli` に `PublishAot=true`・`StripSymbols=true` を適用し、AOT / トリム警告 0 件のまま起動時間を大幅に短縮するとともに、単一ネイティブ EXE のファイルサイズをさらに削減（`%TEMP%` への単一ファイル展開も不要化）。PDF 生成を含む全コマンド互換を維持。
- 変換ホットパスおよび詳細 CSV の高速化（`docs/SPEED2_DESIGN.md` C1・C2）: `DegradationEngine` にバッファ直接ファストパス（ASCII バルク通過、UTF-8 2/3/4 バイト・CP932 1/2 バイト直接処理、ローカル統計積算）を、`ConversionLog` にゼロ割当数値展開と CSV 明細テールキャッシュ（上限 4,096 件）を実装。`net48`（GUI 版）と `net10.0` の共通実装として両ランタイムの完全一致を維持。

## 0.2.1 (2026-12-14)

- 無劣化軽量化（`docs/SIZE_AND_SPEED_DESIGN.md` 第 1 段階）: CLI の `PublishTrimmed=true` 有効化、文字集合バイナリ（`jis.bin` / `cp932.bin` / `ucd.bin`）および PDF 用フォント（`Report.ttf`）のビルド時決定的 Deflate 圧縮、未使用 BCL 依存（`CodePagesEncodingProvider`・`Regex`）の整理により、全機能（PDF 含む）を維持したまま両 EXE のファイルサイズを大幅に削減。
- 変換・起動の高速化: CP932 2 バイト入出力経路の最適化、`ConversionLog` の詳細 CSV 生成時割当削減、`CharacterData` の照会専用メタデータ（面区点文字列・復号位置辞書）の遅延初期化、単一スカラーマップ用ファストパスおよび `Decision` 出力バイトのインライン化を実装。

## 0.2.0 (2026-12-14)

- 縮退マップの縮退元・縮退先ともに 1〜8 Unicode スカラー列（例: `ｶﾞ→ガ`、`カ+U+3099→ガ`、`㈱→(株)`）および空白文字同士の縮退（例: `　→ `、`  → `、`\t→ `）に対応。縮退先は JIS X 0213 厳密集合に限定せず一般スカラー列を受理し（JIS X 0213・共通許容外の文字を含む場合は警告）、変換時の出力文字集合・CP932 厳密符号化検査で安全性を保証。変換エンジンはリングバッファ先読みと前置トライ最長一致（JIS X 0213 複合文字 25 種の分断防止・1 パス非再帰を維持）へ拡張。
- `filter-map` に `--sort preserve|conversion`（既定 `preserve`、`conversion` でスカラー数降順 → Unicode スカラー昇順へソート、`--sort` 単独指定も受理）を追加し、複数スカラー列に対する全構成トークン AND 判定、`--target-range` 既定値の `unicode` 化、`--include-common` の入出力対称適用、GUI マップタブの「出力並び順」と CLI コマンド生成への反映、PDF レポートの空白・複数スカラーセル表示対応を実施。

## 0.1.2 (2026-12-14)

- `filter-map` に縮退元（`--source-range`）・縮退先（`--target-range`）それぞれの範囲指定（`unicode` / `jis0213` / `jis0208` / `cp932`）と `--include-common`（JIS 系縮退元への共通許容 161 文字追加）、3 区分除去統計（元／先／両方）および 7 列目 `Side` を含む除去レポート CSV、出力側絞り込み時の `stderr` 注意通知を追加。Core API（`MapTokenRange`、`MapFilterRemovalSide`、`CharacterData.MatchesSourceRange` / `MatchesTargetRange`、`MapFilterOptions` 拡張）は v0.1.1 と完全互換。GUI マップタブの 2 軸範囲セレクタと CLI コマンド生成にも反映。

## 0.1.1

- `filter-map` サブコマンド、Core API（`CharacterData.CanDecode932` / `CanReachFrom`、`DegradationMap.Filter` / `WriteCsv`）、および GUI マップタブ・CLI コマンド生成への統合を追加。UTF-8 用縮退マップ CSV から SJIS（Windows-31J / CP932）入力時に到達可能な縮退元（9,402 スカラー）だけを抽出したマップ CSV と除去レポート CSV を生成可能。

## 0.1.0

初回公開。JIS X 0208 / JIS X 0213 / Unicode の判定、Windows-31J・UTF-8 相互変換、外部 CSV の検証と一段階縮退を提供。内蔵表はサンプル第1版。

- Windows Forms と互換 CLI、自己完結型の .NET 10 CLI、3ターゲットの Core、2ターゲットの Reporting を収録。
- 一括処理、事前計画、バックアップ、診断ログ、日本語 PDF、シェル別コマンド生成、16種類の文字集合一覧を追加。
- [制約](docs/KNOWN_LIMITATIONS.md) と [計測条件](docs/BENCHMARKS.md) を参照。
