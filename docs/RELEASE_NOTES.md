## v0.2.0

縮退マップの縮退元・縮退先ともに 1〜8 Unicode スカラー列（例: `ｶﾞ→ガ`、`カ+U+3099→ガ`、`㈱→(株)`）および空白文字同士の縮退（例: `　→ `、`  → `、`\t→ `）に対応しました。縮退先は JIS X 0213 厳密集合に限定せず一般スカラー列を受理し（JIS X 0213・共通許容外の文字を含む場合は警告）、変換時の出力文字集合・CP932 厳密符号化検査で安全性を保証します。あわせて、`filter-map` に `--sort preserve|conversion`（変換優先順ソート、`--sort` 単独指定可）、複数スカラー列の全構成トークン AND 判定、`--target-range` 既定値の `unicode` 化、`--include-common` の入出力対称適用、GUI マップタブの「出力並び順」と CLI コマンド生成への反映、および PDF レポートの空白・複数スカラーセル表示を追加しました。

Unicode テキストを一段階で縮退し、JIS X 0208:1997、JIS X 0213:2004 または Unicode と、Windows-31J / UTF-8 の両方で出力可否を検査する。Unicode 属性は 17.0.0。内蔵は **自作サンプル第1版の3件のみ**（髙→高、﨑→崎、𠮷→吉）。正式マップは未提供。業務用の CSV は検証して外部指定する。

Windows x64 向け。両 CLI は同じ引数で、複数ファイル、フォルダー、パイプ、検査、マップ絞り込み・ソート、TXT・CSV・日本語 PDF に対応する。上書きは明示時のみ、バックアップは既定で有効。まず別名保存または Dry Run で試す。診断には文字やパスが残り得る。署名なし。手動の高 DPI・読み上げ、.NET 未導入のクリーン環境は未確認。

|ファイル|用途|
|---|---|
|JisDegradation.exe|引数なしで GUI、引数ありで互換 CLI。OS に .NET Framework 4.8 以降が必要|
|JisDegradation.Cli.exe|.NET 10.0.16 同梱の自己完結型 CLI。引数なしでヘルプ。展開用の私有一時領域が必要|
|jis-degradation-0.2.0-windows.zip|両 EXE、サンプル、文字集合一覧、文書|
|jis-degradation-0.2.0-cli-win-x64.zip|自己完結版、サンプル、文字集合一覧、文書|
|jis-degradation-0.2.0-sdk.zip|Core 3 TFM、Reporting 2 TFM、XML、利用例、一覧|
|JisDegradation.Core.0.2.0.nupkg|ローカル NuGet ソース用 Core|
|jis-degradation-0.2.0-character-sets.zip|全16一覧・manifest・列定義|
|jis-degradation-0.2.0-sample-mappings.zip|ヘッダー有無のサンプルと仕様|
|sample-report.pdf|合成入力による帳票|
|sbom.cdx.json|CycloneDX 形式の構成情報|
|SHA256SUMS.txt|他の添付10点のハッシュ|

[使い方](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.0/README.md) ・ [変更履歴](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.0/CHANGELOG.md) ・ [測定結果](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.0/docs/BENCHMARKS.md) ・ [制約](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.0/docs/KNOWN_LIMITATIONS.md) ・ [第三者資料](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.0/THIRD-PARTY-NOTICES.md)
