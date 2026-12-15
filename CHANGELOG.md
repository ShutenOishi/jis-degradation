# 変更履歴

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
