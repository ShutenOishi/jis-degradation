## v0.2.1

全機能（日本語 PDF レポート出力を含む）を維持したまま無劣化軽量化と変換・起動経路の高速化を実施しました。CLI の `PublishTrimmed=true` 有効化、埋め込み文字集合バイナリ（`jis.bin` / `cp932.bin` / `ucd.bin`）および PDF 用フォント（`Report.ttf`）のビルド時決定的 Deflate 圧縮、未使用 BCL 依存の整理により、Windows CI 実測で `JisDegradation.exe`（`net48`）は 6,670,336 B から **3,723,776 B（-44.2%）**、`JisDegradation.Cli.exe`（`win-x64`）は 80,313,232 B から **16,938,983 B（-78.9%）** へ削減しています（いずれも PR #10 時点の Windows CI 実測値）。あわせて、CP932 2 バイト入出力経路、詳細 CSV 生成（`ConversionLog`）、`CharacterData` 照会用メタデータの遅延初期化、および単一スカラーマップ用ファストパスと `Decision` 出力バイトのインライン化により変換・起動性能を改善しました。

Unicode テキストを一段階で縮退し、JIS X 0208:1997、JIS X 0213:2004 または Unicode と、Windows-31J / UTF-8 の両方で出力可否を検査する。Unicode 属性は 17.0.0。内蔵は **自作サンプル第1版の3件のみ**（髙→高、﨑→崎、𠮷→吉）。正式マップは未提供。業務用の CSV は検証して外部指定する。

Windows x64 向け。両 CLI は同じ引数で、複数ファイル、フォルダー、パイプ、検査、マップ絞り込み・ソート、TXT・CSV・日本語 PDF に対応する。上書きは明示時のみ、バックアップは既定で有効。まず別名保存または Dry Run で試す。診断には文字やパスが残り得る。署名なし。手動の高 DPI・読み上げ、.NET 未導入のクリーン環境は未確認。

|ファイル|用途|
|---|---|
|JisDegradation.exe|引数なしで GUI、引数ありで互換 CLI。OS に .NET Framework 4.8 以降が必要|
|JisDegradation.Cli.exe|.NET 10.0.16 同梱の自己完結型 CLI。引数なしでヘルプ。展開用の私有一時領域が必要|
|jis-degradation-0.2.1-windows.zip|両 EXE、サンプル、文字集合一覧、文書|
|jis-degradation-0.2.1-cli-win-x64.zip|自己完結版、サンプル、文字集合一覧、文書|
|jis-degradation-0.2.1-sdk.zip|Core 3 TFM、Reporting 2 TFM、XML、利用例、一覧|
|JisDegradation.Core.0.2.1.nupkg|ローカル NuGet ソース用 Core|
|jis-degradation-0.2.1-character-sets.zip|全16一覧・manifest・列定義|
|jis-degradation-0.2.1-sample-mappings.zip|ヘッダー有無のサンプルと仕様|
|sample-report.pdf|合成入力による帳票|
|sbom.cdx.json|CycloneDX 形式の構成情報|
|SHA256SUMS.txt|他の添付10点のハッシュ|

[使い方](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.1/README.md) ・ [変更履歴](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.1/CHANGELOG.md) ・ [測定結果](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.1/docs/BENCHMARKS.md) ・ [制約](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.1/docs/KNOWN_LIMITATIONS.md) ・ [第三者資料](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.1/THIRD-PARTY-NOTICES.md)
