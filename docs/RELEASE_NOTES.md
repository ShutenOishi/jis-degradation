## v0.4.0

内蔵マップを公式の **MJ 縮退マップ 1.2.0（21,623 件）** へ置き換えるとともに、GUI・CLI の運用機能強化（診断種別フィルタ、`validate-map --strict`、GUI 設定プロファイル JSON、複数ファイル並列変換 `--jobs N`、除外自己参照診断の表示切替等）を行いました（PR #20〜#23）。

- **内蔵マップの MJ 縮退マップ 1.2.0（21,623 件）組み込み**:
  - 標準内蔵マップ（`builtin`）を自作サンプル 3 件から、公式の MJ 縮退マップ 一意な変換表 Ver.1.2.0（`MJSU.1.2.0.json`）および MJ 文字情報一覧表 Ver.006.02（`mji.00602.xlsx`）から生成した `data/mappings/mj-degradation-1.2.0.csv`（21,623 件、単一スカラー 12,561 + IVS 8,973 + SVS 89、全縮退先 JIS X 0213 内、診断 0 件、CC BY-SA 2.1 JP）へ置き換えました。`Deflate` 圧縮埋め込みリソースとして同梱し、`export-map` で原本バイト一致 CSV を取り出せます。`licenses/CC-BY-SA-2.1-JP.txt` を各配布物および NuGet パッケージに同梱しています。旧 `data/mappings/builtin.csv`（サンプル 3 件）は廃止しました。
  - 未登録の IVS / SVS（`U+E0100..U+E01EF` / `U+FE00..U+FE0F`）が入力された際に基底文字だけを単独消費して異体字セレクタを取り残さないようトークン化を改善し、2 スカラー縮退元が IVS / SVS のみで構成されるマップ向けの高速パス最適化を追加しました。
- **GUI「マップ」タブの診断種別フィルタ・`validate-map --strict`**:
  - GUI の「診断一覧を出力」で診断種別（`all` または `error` / `self-ref` / `chain` / `cycle` / `cycle-entry` / `duplicate` / `outside-0213` のカンマ区切り、CLI `--diagnostics-kind` と同一仕様）を選択でき、「CLI コマンド」タブに「マップ検証（`validate-map`）」対象を追加しました。
  - 検証警告が 1 件以上ある場合に終了コード `1` を返す `--strict` を追加しました（既定の終了コード `0`・エラー優先の終了コード `3` は維持。GUI および CLI コマンド生成にも対応）。
- **GUI 変換設定プロファイル（JSON）の保存・読込**:
  - 「変換設定」タブに「設定プロファイルを保存」「設定プロファイルを読み込む」を追加しました。変換設定・マップ設定の 28 項目をバージョン付き JSON（`version: 1`）としてオフライン保存・読込でき、上書き前確認・厳格スキーマ検証・読込前の変更差分一覧確認に対応します。
- **複数ファイル並列変換 `--jobs N`**:
  - `convert` に `--jobs N`（`1..64`、既定 `1`）を追加しました。複数ファイル変換を最大 `N` 並列で実行しつつ、出力・TXT/CSV/詳細ログ・PDF レポート・`--verbose` 出力・サマリー・終了コードを `--jobs 1` と決定論的に一致させます（GUI および CLI コマンド生成にも対応）。
- **診断・検証オプションの厳格化と表示切替**:
  - `validate-map --diagnostics-kind` を `--diagnostics-csv` なしで単独指定した場合は引数エラー（終了コード `2`）を返すよう厳格化しました。
  - 自己参照除外 ON 時の除外済み自己参照行に対する診断・警告（`自己参照（除外）` およびその行の `TargetOutsideJis0213`）を抑止できる `--hide-excluded-self-ref`（既定は表示する `--show-excluded-self-ref`）を CLI・GUI・Core API へ追加しました。

Unicode テキストを縮退し、JIS X 0208:1997、JIS X 0213:2004 または Unicode と、Windows-31J / UTF-8 の両方で出力可否を検査する。Unicode 属性は 17.0.0。内蔵マップは公式の **MJ 縮退マップ 1.2.0（21,623 件、CC BY-SA 2.1 JP）** を同梱し、業務要件に応じた外部 CSV の検証・指定にも対応する。

Windows x64 向け。両 CLI は同じ引数で、複数ファイル（並列変換 `--jobs` 対応）、フォルダー、パイプ、検査、マップ診断 CSV 出力、マップ絞り込み・ソート、TXT・CSV・日本語 PDF に対応する。上書きは明示時のみ、バックアップは既定で有効。まず別名保存または Dry Run で試す。診断には文字やパスが残り得る。署名なし。手動の高 DPI・読み上げ、.NET 未導入のクリーン環境は未確認。

|ファイル|用途|
|---|---|
|JisDegradation.exe|引数なしで GUI、引数ありで互換 CLI。OS に .NET Framework 4.8 以降が必要|
|JisDegradation.Cli.exe|.NET 10.0.16 ベースの Native AOT 単一 EXE CLI（ランタイム導入・展開用一時領域不要）。引数なしでヘルプ|
|jis-degradation-0.4.0-windows.zip|両 EXE、MJ 縮退マップ・サンプル、文字集合一覧、文書|
|jis-degradation-0.4.0-cli-win-x64.zip|Native AOT 単一 EXE、MJ 縮退マップ・サンプル、文字集合一覧、文書|
|jis-degradation-0.4.0-sdk.zip|Core 3 TFM、Reporting 2 TFM、XML、利用例、一覧|
|JisDegradation.Core.0.4.0.nupkg|ローカル NuGet ソース用 Core|
|jis-degradation-0.4.0-character-sets.zip|全16一覧・manifest・列定義|
|jis-degradation-0.4.0-sample-mappings.zip|MJ 縮退マップ 1.2.0 CSV・ヘッダーなしサンプル・CC BY-SA 2.1 JP 通知・仕様|
|sample-report.pdf|合成入力による帳票|
|HowToUse.ja.txt|日本語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|HowToUse.en.txt|英語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|sbom.cdx.json|CycloneDX 形式の構成情報|
|SHA256SUMS.txt|他の添付12点のハッシュ|

[HowToUse.ja.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.4.0/HowToUse.ja.txt) ・ [HowToUse.en.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.4.0/HowToUse.en.txt) ・ [概要 (README)](https://github.com/ShutenOishi/jis-degradation/blob/v0.4.0/README.md) ・ [変更履歴](https://github.com/ShutenOishi/jis-degradation/blob/v0.4.0/CHANGELOG.md) ・ [測定結果](https://github.com/ShutenOishi/jis-degradation/blob/v0.4.0/docs/BENCHMARKS.md) ・ [制約](https://github.com/ShutenOishi/jis-degradation/blob/v0.4.0/docs/KNOWN_LIMITATIONS.md) ・ [第三者資料](https://github.com/ShutenOishi/jis-degradation/blob/v0.4.0/THIRD-PARTY-NOTICES.md)
