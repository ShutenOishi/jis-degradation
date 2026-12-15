## v0.5.0

GUI / CLI 統一プロファイル（`version: 2`）・既定プロファイル自動読込、事前チェック専用 `scan`、JSON サマリー `--summary-json`、真の標準出力ストリーミング `--stream`、カスタムマップ統合・差分 `merge-map` / `diff-map`、MJ 縮退マップ専用 ZIP（`jis-degradation-0.5.0-mj-map.zip`）、GUI の処理結果フィルタ・全面 D&D・UI 履歴記憶・タブ順整理・コンボボックス表示修正などを収録しています（PR #25〜#41）。

- **GUI / CLI 統一プロファイル（`version: 2`、破壊的変更）と `profile` コマンド（U2 / U3 / U6）**:
  - `ConversionProfile` を `version: 2` へ最適化（単一 `map` 項目・省略キー継承・相対パス解決）し、EXE 同階層 `JisDegradation.profile.json` の自動読込と CLI `--profile` / `--no-profile`、真偽値両方向上書き（`--no-*` / `--summary`）に対応しました。
  - `profile init / validate / show`、最小差分保存（`--minimal` / GUI チェックボックス）、グループ別読込プレビューを追加しました。
- **事前チェック `scan`（A1）・機械可読 JSON サマリー `--summary-json`（A4）**:
  - 出力ファイルを作成せず縮退・代替・エラー件数を集計する `scan`（`--fail-on-changes` 対応）と、`convert` / `convert-text` / `scan` 向け `--summary-json` を追加しました。
- **真のストリーミング `--stream`（A3）・`--packed` 廃止（U7）**:
  - `convert` / `convert-text` の標準出力出力に `--stream` / `--no-stream` を追加しました。
  - `--packed` を廃止し、特殊文字を含む引数のみを安全に退避する可読コマンド生成と `--args-file` へ役割整理しました（`convert-text --text-base64` 対応）。
- **カスタムマップ統合・差分比較 `merge-map` / `diff-map`（A5）**:
  - 複数マップの統合検証と 2 マップ間の差分比較（TXT / CSV）を CLI と Core API（`DegradationMap.Merge` / `Diff`）へ追加しました。
- **MJ 縮退マップ専用配布 ZIP の同梱**:
  - `jis-degradation-0.5.0-mj-map.zip` をリリース配布物へ追加しました（最小限 CSV 21,623 件・生 CSV・全件メタデータ CSV・重複ペア追跡／検証レポート・CC BY-SA 2.1 JP 同梱）。
- **GUI 改善・検証補助（A2 / U1 / U4 / U5 / タブ順 / コンボボックス修正）**:
  - 「処理結果」タブの表示フィルタ・件数サマリー、全面ドラッグ＆ドロップ、UI 状態・最近使ったパス履歴（`ui-state.json`）、タブ順整理、コンボボックス下端見切れ修正、SHA-256 検証スクリプト（`scripts/verify-checksums.ps1`）を追加しました。

Unicode テキストを縮退し、JIS X 0208:1997、JIS X 0213:2004 または Unicode と、Windows-31J / UTF-8 の両方で出力可否を検査する。Unicode 属性は 17.0.0。内蔵マップは公式の **MJ 縮退マップ 1.2.0（21,623 件、CC BY-SA 2.1 JP）** を同梱し、業務要件に応じた外部 CSV の検証・統合・比較・指定にも対応する。

Windows x64 向け。両 CLI は同じ引数で、事前チェック、複数ファイル（並列変換 `--jobs` 対応）、フォルダー、パイプ（`--stream` 対応）、検査、マップ診断 CSV 出力、マップ絞り込み・統合・比較、TXT・CSV・JSON サマリー・日本語 PDF に対応する。上書きは明示時のみ、バックアップは既定で有効。まず別名保存または Dry Run で試す。診断には文字やパスが残り得る。署名なし。手動の高 DPI・読み上げ、.NET 未導入のクリーン環境は未確認。

|ファイル|用途|
|---|---|
|JisDegradation.exe|引数なしで GUI、引数ありで互換 CLI。OS に .NET Framework 4.8 以降が必要|
|JisDegradation.Cli.exe|.NET 10.0.16 ベースの Native AOT 単一 EXE CLI（ランタイム導入・展開用一時領域不要）。引数なしでヘルプ|
|jis-degradation-0.5.0-windows.zip|両 EXE、MJ 縮退マップ・サンプル、文字集合一覧、文書|
|jis-degradation-0.5.0-cli-win-x64.zip|Native AOT 単一 EXE、MJ 縮退マップ・サンプル、文字集合一覧、文書|
|jis-degradation-0.5.0-sdk.zip|Core 3 TFM、Reporting 2 TFM、XML、利用例、一覧|
|JisDegradation.Core.0.5.0.nupkg|ローカル NuGet ソース用 Core|
|jis-degradation-0.5.0-character-sets.zip|全16一覧・manifest・列定義|
|jis-degradation-0.5.0-sample-mappings.zip|MJ 縮退マップ 1.2.0 CSV・ヘッダーなしサンプル・CC BY-SA 2.1 JP 通知・仕様|
|jis-degradation-0.5.0-mj-map.zip|MJ 縮退マップ 1.2.0 単体再利用パック（最小/生/メタデータ CSV・重複/検証レポート・ライセンス）|
|sample-report.pdf|合成入力による帳票|
|HowToUse.ja.txt|日本語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|HowToUse.en.txt|英語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|sbom.cdx.json|CycloneDX 形式の構成情報|
|SHA256SUMS.txt|他の添付点のハッシュ|

[HowToUse.ja.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.5.0/HowToUse.ja.txt) ・ [HowToUse.en.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.5.0/HowToUse.en.txt) ・ [概要 (README)](https://github.com/ShutenOishi/jis-degradation/blob/v0.5.0/README.md) ・ [変更履歴](https://github.com/ShutenOishi/jis-degradation/blob/v0.5.0/CHANGELOG.md) ・ [測定結果](https://github.com/ShutenOishi/jis-degradation/blob/v0.5.0/docs/BENCHMARKS.md) ・ [制約](https://github.com/ShutenOishi/jis-degradation/blob/v0.5.0/docs/KNOWN_LIMITATIONS.md) ・ [第三者資料](https://github.com/ShutenOishi/jis-degradation/blob/v0.5.0/THIRD-PARTY-NOTICES.md)
