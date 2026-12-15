## v0.2.2

全機能（日本語 PDF レポート出力を含む）と既存コマンド互換を維持したまま、高速化第2段階（CLI の Native AOT 化および変換ホットパス・詳細 CSV 出力の最適化）を実施しました。CLI（`JisDegradation.Cli.exe`）は `PublishAot=true`・`StripSymbols=true` による単一ネイティブ EXE へ移行し、従来の単一ファイル展開用一時領域が不要になったほか、Windows CI 実測で **6,147,584 B（5.86 MiB）**（v0.2.1 `16,938,983 B` 比 **-63.7%**、v0.2.0 `80,313,232 B` 比 **-92.3%**）へさらに軽量化しています（GUI 兼互換 CLI の `JisDegradation.exe` は Windows CI 実測 **3,729,408 B（3.56 MiB）**、v0.2.1 `3,723,776 B` 比 +5,632 B）。あわせて、`DegradationEngine` のバッファ直接ファストパス（ASCII バルク通過、UTF-8 2/3/4 バイト・CP932 1/2 バイト直接処理、ローカル統計積算）と `ConversionLog` のゼロ割当数値展開・CSV 明細テールキャッシュ（上限 4,096 件）を `net48` / `net10.0` 共通で実装しました。Linux x64（.NET 10.0.16）実測では v0.2.1 比で起動 **13.6 倍**（123.97 ms → 9.09 ms）、極小変換 **22.5 倍**（203.50 ms → 9.06 ms）、ASCII 50 MiB **6.8 倍**（529.5 MB/s）、UTF-8 50 MiB **2.5 倍**（286.8 MB/s）、CP932 50 MiB **1.9 倍**（168.0 MB/s）、縮退多発 50 MiB **2.1 倍**（213.9 MB/s）、詳細 CSV 1 MiB **11.7 倍**（50.6 MB/s）を確認しています（Windows 実機での実行速度は別途リリース前検証で計測）。

Unicode テキストを一段階で縮退し、JIS X 0208:1997、JIS X 0213:2004 または Unicode と、Windows-31J / UTF-8 の両方で出力可否を検査する。Unicode 属性は 17.0.0。内蔵は **自作サンプル第1版の3件のみ**（髙→高、﨑→崎、𠮷→吉）。正式マップは未提供。業務用の CSV は検証して外部指定する。

Windows x64 向け。両 CLI は同じ引数で、複数ファイル、フォルダー、パイプ、検査、マップ絞り込み・ソート、TXT・CSV・日本語 PDF に対応する。上書きは明示時のみ、バックアップは既定で有効。まず別名保存または Dry Run で試す。診断には文字やパスが残り得る。署名なし。手動の高 DPI・読み上げ、.NET 未導入のクリーン環境は未確認。

|ファイル|用途|
|---|---|
|JisDegradation.exe|引数なしで GUI、引数ありで互換 CLI。OS に .NET Framework 4.8 以降が必要|
|JisDegradation.Cli.exe|.NET 10.0.16 ベースの Native AOT 単一 EXE CLI（ランタイム導入・展開用一時領域不要）。引数なしでヘルプ|
|jis-degradation-0.2.2-windows.zip|両 EXE、サンプル、文字集合一覧、文書|
|jis-degradation-0.2.2-cli-win-x64.zip|Native AOT 単一 EXE、サンプル、文字集合一覧、文書|
|jis-degradation-0.2.2-sdk.zip|Core 3 TFM、Reporting 2 TFM、XML、利用例、一覧|
|JisDegradation.Core.0.2.2.nupkg|ローカル NuGet ソース用 Core|
|jis-degradation-0.2.2-character-sets.zip|全16一覧・manifest・列定義|
|jis-degradation-0.2.2-sample-mappings.zip|ヘッダー有無のサンプルと仕様|
|sample-report.pdf|合成入力による帳票|
|HowToUse.ja.txt|日本語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|HowToUse.en.txt|英語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|sbom.cdx.json|CycloneDX 形式の構成情報|
|SHA256SUMS.txt|他の添付12点のハッシュ|

[HowToUse.ja.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.2/HowToUse.ja.txt) ・ [HowToUse.en.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.2/HowToUse.en.txt) ・ [概要 (README)](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.2/README.md) ・ [変更履歴](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.2/CHANGELOG.md) ・ [測定結果](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.2/docs/BENCHMARKS.md) ・ [制約](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.2/docs/KNOWN_LIMITATIONS.md) ・ [第三者資料](https://github.com/ShutenOishi/jis-degradation/blob/v0.2.2/THIRD-PARTY-NOTICES.md)
