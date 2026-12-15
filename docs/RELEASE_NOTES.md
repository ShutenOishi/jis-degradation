## v0.2.3

単体 EXE 利用者向けのオフライン使い方ガイド `HowToUse.ja.txt`（日本語版）および `HowToUse.en.txt`（英語版、いずれも UTF-8 BOM 付き・CRLF）を追加し、GitHub Releases の添付物（計 13 点、`SHA256SUMS.txt` 対象 12 点）および各配布 ZIP（`windows.zip` / `cli-win-x64.zip` / `sdk.zip`）に収録しました。変換機能・CLI コマンド互換・Native AOT 構成（`JisDegradation.Cli.exe`）および `net48` GUI 兼互換 CLI 構成（`JisDegradation.exe`）は v0.2.2 と同一です。

Unicode テキストを一段階で縮退し、JIS X 0208:1997、JIS X 0213:2004 または Unicode と、Windows-31J / UTF-8 の両方で出力可否を検査する。Unicode 属性は 17.0.0。内蔵は **自作サンプル第1版の3件のみ**（髙→高、﨑→崎、𠮷→吉）。正式マップは未提供。業務用の CSV は検証して外部指定する。

Windows x64 向け。両 CLI は同じ引数で、複数ファイル、フォルダー、パイプ、検査、マップ絞り込み・ソート、TXT・CSV・日本語 PDF に対応する。上書きは明示時のみ、バックアップは既定で有効。まず別名保存または Dry Run で試す。診断には文字やパスが残り得る。署名なし。手動の高 DPI・読み上げ、.NET 未導入のクリーン環境は未確認。

|ファイル|用途|
|---|---|
|JisDegradation.exe|引数なしで GUI、引数ありで互換 CLI。OS に .NET Framework 4.8 以降が必要|
|JisDegradation.Cli.exe|.NET 10.0.16 ベースの Native AOT 単一 EXE CLI（ランタイム導入・展開用一時領域不要）。引数なしでヘルプ|
|jis-degradation-0.2.3-windows.zip|両 EXE、サンプル、文字集合一覧、文書|
|jis-degradation-0.2.3-cli-win-x64.zip|Native AOT 単一 EXE、サンプル、文字集合一覧、文書|
|jis-degradation-0.2.3-sdk.zip|Core 3 TFM、Reporting 2 TFM、XML、利用例、一覧|
|JisDegradation.Core.0.2.3.nupkg|ローカル NuGet ソース用 Core|
|jis-degradation-0.2.3-character-sets.zip|全16一覧・manifest・列定義|
|jis-degradation-0.2.3-sample-mappings.zip|ヘッダー有無のサンプルと仕様|
|sample-report.pdf|合成入力による帳票|
|HowToUse.ja.txt|日本語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|HowToUse.en.txt|英語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|sbom.cdx.json|CycloneDX 形式の構成情報|
|SHA256SUMS.txt|他の添付12点のハッシュ|

[HowToUse.ja.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.3/HowToUse.ja.txt) ・ [HowToUse.en.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.3/HowToUse.en.txt) ・ [概要 (README)](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.3/README.md) ・ [変更履歴](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.3/CHANGELOG.md) ・ [測定結果](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.3/docs/BENCHMARKS.md) ・ [制約](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.3/docs/KNOWN_LIMITATIONS.md) ・ [第三者資料](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.3/THIRD-PARTY-NOTICES.md)
