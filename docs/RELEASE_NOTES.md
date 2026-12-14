## v0.1.2

`filter-map` の縮退元（`--source-range`）・縮退先（`--target-range`）それぞれの範囲指定（`unicode` / `jis0213` / `jis0208` / `cp932`）と `--include-common`（JIS 系縮退元への共通許容 161 文字追加）、3 区分除去統計（元／先／両方）および 7 列目 `Side` を含む除去レポート CSV、出力側絞り込み時の `stderr` 注意通知、Core API 拡張（v0.1.1 完全互換）、ならびに GUI マップタブの 2 軸範囲セレクタと CLI コマンド生成への統合を追加しました。

Unicode テキストを一段階で縮退し、JIS X 0208:1997、JIS X 0213:2004 または Unicode と、Windows-31J / UTF-8 の両方で出力可否を検査する。Unicode 属性は 17.0.0。内蔵は **自作サンプル第1版の3件のみ**（髙→高、﨑→崎、𠮷→吉）。正式マップは未提供。業務用の CSV は検証して外部指定する。

Windows x64 向け。両 CLI は同じ引数で、複数ファイル、フォルダー、パイプ、検査、マップ絞り込み、TXT・CSV・日本語 PDF に対応する。上書きは明示時のみ、バックアップは既定で有効。まず別名保存または Dry Run で試す。診断には文字やパスが残り得る。署名なし。手動の高 DPI・読み上げ、.NET 未導入のクリーン環境は未確認。

|ファイル|用途|
|---|---|
|JisDegradation.exe|引数なしで GUI、引数ありで互換 CLI。OS に .NET Framework 4.8 以降が必要|
|JisDegradation.Cli.exe|.NET 10.0.16 同梱の自己完結型 CLI。引数なしでヘルプ。展開用の私有一時領域が必要|
|jis-degradation-0.1.2-windows.zip|両 EXE、サンプル、文字集合一覧、文書|
|jis-degradation-0.1.2-cli-win-x64.zip|自己完結版、サンプル、文字集合一覧、文書|
|jis-degradation-0.1.2-sdk.zip|Core 3 TFM、Reporting 2 TFM、XML、利用例、一覧|
|JisDegradation.Core.0.1.2.nupkg|ローカル NuGet ソース用 Core|
|jis-degradation-0.1.2-character-sets.zip|全16一覧・manifest・列定義|
|jis-degradation-0.1.2-sample-mappings.zip|ヘッダー有無のサンプルと仕様|
|sample-report.pdf|合成入力による帳票|
|sbom.cdx.json|CycloneDX 形式の構成情報|
|SHA256SUMS.txt|他の添付10点のハッシュ|

[使い方](https://github.com/ShutenOishi/jis-degradation/blob/v0.1.2/README.md) ・ [変更履歴](https://github.com/ShutenOishi/jis-degradation/blob/v0.1.2/CHANGELOG.md) ・ [測定結果](https://github.com/ShutenOishi/jis-degradation/blob/v0.1.2/docs/BENCHMARKS.md) ・ [制約](https://github.com/ShutenOishi/jis-degradation/blob/v0.1.2/docs/KNOWN_LIMITATIONS.md) ・ [第三者資料](https://github.com/ShutenOishi/jis-degradation/blob/v0.1.2/THIRD-PARTY-NOTICES.md)
