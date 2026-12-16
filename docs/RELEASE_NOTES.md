## v0.6.1

`v0.6.0` 以降の不具合修正（`scan --output-encoding` / `--suggest-map-csv` 整合、`merge-map` 再検証整合、`--rerun-failed` パストラバーサル防止・`--overwrite` サマリー衝突解消、`ResultsLineFilter` の `summary` モード修正）、PDF フォント `FlateDecode` 圧縮、GUI「失敗分を再試行」階層保持、SBOM 複合ライセンス・CycloneDX 1.5 形式対応、および `actions/attest-build-provenance` 対応を収録したパッチリリースです。

`convert` 出力先必須化（P5）・`convert-text` オプション厳格化（破壊的変更）、`--rerun-failed` と GUI「失敗分を再試行」導線（P1）、`scan --fail-on-changes` 向け GitHub Actions テンプレート（P2）、シェル補完スクリプト生成 `completion`（P3）、未登録文字の最小追加マップ雛形出力 `scan --suggest-map-csv`（P4）、`scan --text-base64` 対応などを収録しています（PR #43〜#45）。

- **【破壊的変更】`convert` 出力先の必須化（P5）**:
  - `--input FILE` または `--input-dir DIR` 指定時は `--output` / `--output-dir` / `--overwrite` の明示を必須化しました（未指定時は終了コード `2`）。標準入力（`--input` 省略または `--input -`）時のみ出力先省略で `stdout` を維持します。
- **【破壊的変更】`convert-text` オプションの厳格化**:
  - 単一文字列変換に無関係な `--stream` / `--no-stream` / `--collision` / `--backup` / `--no-backup` を終了コード `2` で拒否するようにしました。
- **`scan --text-base64` 対応・失敗ファイルのみ再実行 `--rerun-failed` と GUI 再試行（P1）**:
  - `scan` でも `--text-base64` を受理し、`ShellCommand.Format` の退避対象へ `scan --text` を追加しました。
  - `convert` / `scan` に `--rerun-failed JSON` を追加し、`--summary-json` の失敗ファイル一覧のみを再実行可能にしました（存在しない JSON 指定は終了コード `4`、失敗 0 件時は `--log` / `--csv-log` 空ヘッダーや副次出力を含め終了コード `0`、匿名化サマリーは拒否）。GUI「処理結果」タブにも「失敗分を再試行」ボタンを追加しました。
- **CI テンプレート・シェル補完・最小追加マップ雛形（P2 / P3 / P4）**:
  - `docs/ci/jis-degradation-scan.yml`（`scan --fail-on-changes` 用 GitHub Actions テンプレート）を同梱しました。
  - `completion powershell|bash|zsh` で `Arguments` 定義から補完スクリプトを生成できるようにしました。
  - `scan --suggest-map-csv CSV` で未登録の代替・削除・中断対象文字を `source,target` 雛形 CSV として決定論的に出力できるようにしました（`merge-map` への橋渡し）。

Unicode テキストを縮退し、JIS X 0208:1997、JIS X 0213:2004 または Unicode と、Windows-31J / UTF-8 の両方で出力可否を検査する。Unicode 属性は 17.0.0。内蔵マップは公式の **MJ 縮退マップ 1.2.0（21,623 件、CC BY-SA 2.1 JP）** を同梱し、業務要件に応じた外部 CSV の検証・統合・比較・指定にも対応する。

Windows x64 向け。両 CLI は同じ引数で、事前チェック、複数ファイル（並列変換 `--jobs` 対応）、フォルダー、パイプ（`--stream` 対応）、検査、マップ診断 CSV 出力、マップ絞り込み・統合・比較、TXT・CSV・JSON サマリー・日本語 PDF、補完スクリプト生成に対応する。上書きは明示時のみ、バックアップは既定で有効。まず別名保存または Dry Run で試す。診断には文字やパスが残り得る。署名なし。手動の高 DPI・読み上げ、.NET 未導入のクリーン環境は未確認。

|ファイル|用途|
|---|---|
|JisDegradation.exe|引数なしで GUI、引数ありで互換 CLI。OS に .NET Framework 4.8 以降が必要|
|JisDegradation.Cli.exe|.NET 10.0.16 ベースの Native AOT 単一 EXE CLI（ランタイム導入・展開用一時領域不要）。引数なしでヘルプ|
|jis-degradation-0.6.1-windows.zip|両 EXE、MJ 縮退マップ・サンプル、文字集合一覧、文書|
|jis-degradation-0.6.1-cli-win-x64.zip|Native AOT 単一 EXE、MJ 縮退マップ・サンプル、文字集合一覧、文書|
|jis-degradation-0.6.1-sdk.zip|Core 3 TFM、Reporting 2 TFM、XML、利用例、一覧|
|JisDegradation.Core.0.6.1.nupkg|ローカル NuGet ソース用 Core|
|jis-degradation-0.6.1-character-sets.zip|全16一覧・manifest・列定義|
|jis-degradation-0.6.1-sample-mappings.zip|MJ 縮退マップ 1.2.0 CSV・ヘッダーなしサンプル・CC BY-SA 2.1 JP 通知・仕様|
|jis-degradation-0.6.1-mj-map.zip|MJ 縮退マップ 1.2.0 単体再利用パック（最小/生/メタデータ CSV・重複/検証レポート・ライセンス）|
|sample-report.pdf|合成入力による帳票|
|HowToUse.ja.txt|日本語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|HowToUse.en.txt|英語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|sbom.cdx.json|CycloneDX 形式の構成情報|
|SHA256SUMS.txt|他の添付点のハッシュ|

[HowToUse.ja.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.6.1/HowToUse.ja.txt) ・ [HowToUse.en.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.6.1/HowToUse.en.txt) ・ [概要 (README)](https://github.com/ShutenOishi/jis-degradation/blob/v0.6.1/README.md) ・ [変更履歴](https://github.com/ShutenOishi/jis-degradation/blob/v0.6.1/CHANGELOG.md) ・ [測定結果](https://github.com/ShutenOishi/jis-degradation/blob/v0.6.1/docs/BENCHMARKS.md) ・ [制約](https://github.com/ShutenOishi/jis-degradation/blob/v0.6.1/docs/KNOWN_LIMITATIONS.md) ・ [第三者資料](https://github.com/ShutenOishi/jis-degradation/blob/v0.6.1/THIRD-PARTY-NOTICES.md)
