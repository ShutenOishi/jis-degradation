## v0.3.0

文字検索の不具合修正およびマップ機能の強化を行いました（`docs/SEARCH_AND_MAP_DESIGN.md`、PR #18）。

- **文字検索の不具合修正・複数スカラー対応**: `inspect-char` および GUI「文字検索」タブで 1〜8 Unicode スカラー（JIS 複合文字・IVS 異体字・絵文字+VS16・NFD 結合文字・複数スカラー縮退元等）を受理し、構成スカラー詳細と全体のマップ照合・連鎖解決経路を表示します。複数スカラー縮退先（例: `㈱→(株)`）の `候補出力可` 誤判定、GUI「文字検索」欄へのマップ検証警告混入、外部マップエラー時の文字属性非表示、`--codepoint` 範囲外エラー表示、`validate-map --search` の `--` 始まり引数・コードポイント検索・一致件数表示を修正・改善しました。
- **マップ診断一覧の CSV 出力**: 3 色 DFS により診断種別（エラー・自己参照・連鎖・循環・循環合流・重複・JIS0213範囲外）を構造化分類し、`validate-map --diagnostics-csv`（UTF-8 BOM 付き CRLF、`--diagnostics-kind` 種別フィルタ・`--excel-safe` 対応・既存ファイル上書き禁止）および GUI マップタブの「診断一覧を出力」ボタンを追加しました。
- **既定挙動の変更（自己参照除外・非循環連鎖の読込時静的平坦化）**:
  - マップ読込時の既定動作として、先に自己参照（`a→a`）を除外し（診断一覧には「自己参照（除外）」として記録、除外により連鎖でなくなったエントリは正常扱い）、続いて非循環連鎖（完全一致の `a→b`, `b→c` ⇒ `a→c`、複数スカラー縮退先の部分再分解なし）を静的に平坦化します。変換実行本体の 1 パス・非再帰不変条件と高速パスは維持しています。
  - 連鎖解決有効時に循環・循環合流がある場合は検証エラー（終了コード 3）となります。除外・解決件数はマップ概要行・検証サマリーに明示されます。
  - 従来の挙動（自己参照を残す／連鎖を 1 段適用）に戻す場合は、CLI の `--keep-self-ref` / `--no-resolve-chains`、または GUI マップタブのチェックボックスで無効化できます。

Unicode テキストを縮退し、JIS X 0208:1997、JIS X 0213:2004 または Unicode と、Windows-31J / UTF-8 の両方で出力可否を検査する。Unicode 属性は 17.0.0。内蔵は **自作サンプル第1版の3件のみ**（髙→高、﨑→崎、𠮷→吉）。正式マップは未提供。業務用の CSV は検証して外部指定する。

Windows x64 向け。両 CLI は同じ引数で、複数ファイル、フォルダー、パイプ、検査、マップ診断 CSV 出力、マップ絞り込み・ソート、TXT・CSV・日本語 PDF に対応する。上書きは明示時のみ、バックアップは既定で有効。まず別名保存または Dry Run で試す。診断には文字やパスが残り得る。署名なし。手動の高 DPI・読み上げ、.NET 未導入のクリーン環境は未確認。

|ファイル|用途|
|---|---|
|JisDegradation.exe|引数なしで GUI、引数ありで互換 CLI。OS に .NET Framework 4.8 以降が必要|
|JisDegradation.Cli.exe|.NET 10.0.16 ベースの Native AOT 単一 EXE CLI（ランタイム導入・展開用一時領域不要）。引数なしでヘルプ|
|jis-degradation-0.3.0-windows.zip|両 EXE、サンプル、文字集合一覧、文書|
|jis-degradation-0.3.0-cli-win-x64.zip|Native AOT 単一 EXE、サンプル、文字集合一覧、文書|
|jis-degradation-0.3.0-sdk.zip|Core 3 TFM、Reporting 2 TFM、XML、利用例、一覧|
|JisDegradation.Core.0.3.0.nupkg|ローカル NuGet ソース用 Core|
|jis-degradation-0.3.0-character-sets.zip|全16一覧・manifest・列定義|
|jis-degradation-0.3.0-sample-mappings.zip|ヘッダー有無のサンプルと仕様|
|sample-report.pdf|合成入力による帳票|
|HowToUse.ja.txt|日本語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|HowToUse.en.txt|英語版使い方ガイド（UTF-8 BOM 付き・CRLF）。単体 EXE 利用者向け|
|sbom.cdx.json|CycloneDX 形式の構成情報|
|SHA256SUMS.txt|他の添付12点のハッシュ|

[HowToUse.ja.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.3.0/HowToUse.ja.txt) ・ [HowToUse.en.txt](https://github.com/ShutenOishi/jis-degradation/blob/v0.3.0/HowToUse.en.txt) ・ [概要 (README)](https://github.com/ShutenOishi/jis-degradation/blob/v0.3.0/README.md) ・ [変更履歴](https://github.com/ShutenOishi/jis-degradation/blob/v0.3.0/CHANGELOG.md) ・ [測定結果](https://github.com/ShutenOishi/jis-degradation/blob/v0.3.0/docs/BENCHMARKS.md) ・ [制約](https://github.com/ShutenOishi/jis-degradation/blob/v0.3.0/docs/KNOWN_LIMITATIONS.md) ・ [第三者資料](https://github.com/ShutenOishi/jis-degradation/blob/v0.3.0/THIRD-PARTY-NOTICES.md)
