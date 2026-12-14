# EXE サイズ削減・ライト版・高速化の調査・設計書

## 1. 調査の前提と目的

本設計書は `ShutenOishi/jis-degradation` v0.2.0（ベースコミット `bef7f40`）を対象に、以下の 3 点を実測とコード解析に基づいて整理・設計するものである。

1. 両 EXE（`JisDegradation.exe` / `JisDegradation.Cli.exe`）のサイズ内訳と削減候補の定量比較
2. PDF レポート等を削ったライト版の是非と設計案（通常版軽量化による一本化との比較）
3. 変換スループットおよび起動時間のボトルネック特定と高速化候補

本ドキュメントでは、**実測値**と**見積もり**を明確に区別して記載する。なお、本タスクは調査・設計のみであり、製品コードの変更は含まない。

---

## 2. 両 EXE のサイズ内訳（実測）

### 2.1 `JisDegradation.exe`（`net48`、GUI＋互換 CLI、単一 EXE）

- **v0.2.0 Windows CI 実測サイズ**: **6,670,336 B（6.36 MiB）**
- `src/JisDegradation.App/JisDegradation.App.csproj` および `src/Resources.props` の埋め込みリソース実測値からの内訳:

| 構成要素 | サイズ（バイト） | 比率 | 区分 | 備考 |
|---|---:|---:|---|---|
| `fonts/Report.ttf`（BIZ UDGothic 1.05） | 4,667,376 | 70.0% | 実測 | PDF レポート専用埋め込みフォント |
| `data/charsets/ucd.bin` | 1,617,573 | 24.3% | 実測 | Unicode 17.0.0 属性表（`inspect-char` / `export-charset` 専用・遅延読込） |
| `data/charsets/jis.bin` | 146,029 | 2.2% | 実測 | JIS X 0208 / 0213 所属表 |
| `data/charsets/cp932.bin` | 49,000 | 0.7% | 実測 | Windows-31J 往復符号化表 |
| その他埋め込みリソース（`README.md`, `NOTICES.md`, `manifest.json`, `OFL.txt`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `builtin.csv`） | 18,157 | 0.3% | 実測 | 法務・メタデータ・内蔵サンプル |
| コード（GUI + CLI + Core + Reporting）・`UiText.resx`・埋め込み PDB・PE メタデータ | 172,201 | 2.6% | 差分実測 | 全体から埋め込みリソース計 6,498,135 B を差し引いた値 |
| **合計** | **6,670,336** | **100.0%** | **実測** | `Report.ttf` + `ucd.bin` の 2 ファイルで **94.2%** |

### 2.2 `JisDegradation.Cli.exe`（`.NET 10.0.16` 自己完結型・単一ファイル `win-x64`）

- **v0.2.0 Windows CI 実測サイズ**: **80,313,232 B（76.59 MiB）**
- **Linux SDK 10.0.405 による `win-x64` クロス発行実測値**: **80,312,455 B（76.59 MiB）**（ほぼ同一）
- 同条件の非単一ファイル発行（`PublishSingleFile=false`、全 196 ファイル合計 87,387,448 B。うち `Microsoft.DiaSymReader.Native.amd64.dll`・`mscordaccore*.dll`・`mscordbi.dll`・`createdump.exe`・`.xml`・`.pdb` の約 7.3 MB は単一ファイル発行時に自動除外）から算出した内訳:

| 構成要素 | サイズ（バイト） | 比率 | 区分 | 主な中身 |
|---|---:|---:|---|---|
| .NET 10 ランタイム＋未トリミング BCL 全体 | ~73,546,000 | ~91.6% | 差分実測 | `System.Private.CoreLib.dll` (16.03 MB)、`System.Private.Xml.dll` (7.79 MB)、`coreclr.dll` (4.61 MB)、`System.Linq.Expressions.dll` (3.64 MB)、`System.Data.Common.dll` (2.77 MB)、`System.Security.Cryptography.dll` (2.55 MB)、`clrjit.dll` (2.10 MB)、`System.Private.DataContractSerialization.dll` (2.06 MB)、`System.Text.Json.dll` (1.89 MB)、`System.Net.Http.dll` (1.75 MB)、`Microsoft.VisualBasic.Core.dll` (1.19 MB) 等 |
| `JisDegradation.Reporting.dll` | 4,708,352 | 5.9% | 実測 | うち `Report.ttf` 4,667,376 B、`OFL.txt` 4,408 B、コード等 ~36.6 KB |
| `JisDegradation.Core.dll` | 1,908,224 | 2.4% | 実測 | うち `data/charsets/*` 1,824,140 B、法務 2,159 B、`builtin.csv` 52 B、コード等 ~81.9 KB |
| `JisDegradation.Cli.dll` | 98,816 | 0.1% | 実測 | うち `licenses/*.TXT` 84,348 B |
| `JisDegradation.CommandLine.dll` | 51,200 | 0.1% | 実測 | CLI 引数解析・実行部 |
| **合計** | **80,312,455** | **100.0%** | **実測** | **最大要因は未トリミング BCL（約 59 MB が未使用）** |

---

## 3. サイズ削減候補の比較（実測・見積もり）

### 3.1 `win-x64` CLI 発行実験の実測結果一覧

Linux 上の .NET SDK 10.0.405 で、製品コードを変更せず一時プロジェクトを用いて `win-x64` 向け単一ファイル発行を実測した結果（`PublishReadyToRun=false`）:

| 実験構成 | 発行後サイズ（B） | 基準比削減量 | 削減率 | 区分 | 備考 |
|---|---:|---:|---:|---|---|
| 基準（現行 `JisDegradation.Cli.exe`） | 80,312,455 | — | — | 実測 | `PublishTrimmed=false`, 非圧縮 |
| `EnableCompressionInSingleFile=true` のみ | 41,216,788 | -39,095,667 | -48.7% | 実測 | Windows 起動 +94 ms 増（`docs/BENCHMARKS.md`） |
| `InvariantGlobalization=true` のみ（未トリミング） | 80,312,455 | 0 | 0.0% | 実測 | 未トリミングでは効果なし |
| **`PublishTrimmed=true` のみ（機能無劣化）** | **21,060,356** | **-59,252,099** | **-73.8%** | **実測** | **IL トリム警告 0 件** |
| `PublishTrimmed=true` + `InvariantGlobalization=true` | 20,933,380 | -59,379,075 | -73.9% | 実測 | 単独比 -127 KB のみ |
| `PublishTrimmed=true` + `EnableCompressionInSingleFile=true` | 15,457,668 | -64,854,787 | -80.8% | 実測 | トリム＋圧縮 |
| `PublishTrimmed=true` + `InvGlob` + 圧縮 | 15,407,206 | -64,905,249 | -80.8% | 実測 | `DebuggerSupport=false` 等は追加効果ほぼ 0 B |
| PDF フォント除外のみ（未トリミング） | 75,609,060 | -4,703,395 | -5.9% | 実測 | 単独では CLI への寄与小 |
| PDF フォント除外 + `PublishTrimmed=true` | 16,367,106 | -63,945,349 | -79.6% | 実測 | トリム後なら -22.3% の効果 |
| PDF フォント除外 + `PublishTrimmed=true` + `InvGlob` + 圧縮 | 12,372,322 | -67,940,133 | -84.6% | 実測 | 自己完結・最小級 |
| フレームワーク依存単一 EXE（`--self-contained false`、PDF あり） | 6,930,539 | -73,381,916 | -91.4% | 実測 | .NET 10 導入済み環境限定（単一ファイル圧縮は `NETSDK1176` で不可） |
| フレームワーク依存単一 EXE（PDF 除外） | 2,236,265 | -78,076,190 | -97.2% | 実測 | さらに文字集合圧縮で ~0.89 MB（見積もり） |

### 3.2 埋め込みリソースの Deflate（zlib level 9）圧縮実測

| リソース | 現行（B） | Deflate 後（B） | 削減量（B） | 圧縮後比率 | 区分 | 実行時影響 |
|---|---:|---:|---:|---:|---|---|
| `data/charsets/ucd.bin` | 1,617,573 | 377,248 | -1,240,325 | 23.3% | 実測 | 遅延ロードのため `convert` / `filter-map` への影響 0 |
| `data/charsets/jis.bin` | 146,029 | 47,071 | -98,958 | 32.2% | 実測 | 初回読込のみ（数 ms 未満の見積もり） |
| `data/charsets/cp932.bin` | 49,000 | 41,068 | -7,932 | 83.8% | 実測 | 初回読込のみ（1 ms 未満の見積もり） |
| **文字集合 3 表 小計** | **1,812,602** | **465,387** | **-1,347,215** | **25.7%** | **実測** | **両 EXE + Core DLL / nupkg に共通で効く** |
| `fonts/Report.ttf` | 4,667,376 | 3,012,693 | -1,654,683 | 64.5% | 実測 | PDF 生成時のみ展開。通常変換・起動への影響 0 |

### 3.3 全削減候補の総合比較

| 順位 | 候補 | 対象 | 削減量（実測／見積もり） | 失う機能 | 互換性・運用影響 | 実装コスト |
|---:|---|---|---|---|---|---|
| 1 | **`PublishTrimmed=true` 有効化** | CLI | **-59.25 MB**（80.3 → 21.1 MB、実測） | なし | **要注意**: 起動時間が伸びる可能性あり（後述 §5.4）。`Cli.csproj` 内に設定すること（CLI 引数 `-p:PublishTrimmed=true` は参照先 `net48` で `NETSDK1124` エラー） | 低（設定＋全コマンド回帰試験） |
| 2 | **文字集合データ（`*.bin`）の Deflate 圧縮** | GUI / CLI / SDK | **-1.35 MB**（両 EXE 共通、実測） | なし | なし（`Core` 内部の `Resource()` で `DeflateStream` 展開） | 低（生成スクリプト＋読込部） |
| 3 | **PDF フォント（`Report.ttf`）の Deflate 圧縮** | GUI / CLI / Reporting | **-1.65 MB**（両 EXE 共通、実測） | なし | なし（`EmbeddedFont` 初期化時のみ展開） | 低（ビルド時または生成時圧縮＋読込部） |
| 4 | **PDF レポート機能の分離／削除（ライト版）** | GUI / CLI | GUI **-4.67 MB（-70%）**、トリム済 CLI **-4.69 MB（-22%）**（実測） | `--pdf` / `--pdf-limit` | ライト版で `--pdf` 指定時は終了コード 2 で明示エラー | 中（条件ビルド・CI・配布物増） |
| 5 | **未使用 BCL 依存整理（`CodePages` / `Regex`）** | トリム済 CLI | **約 -1.05 MB**（`CodePages` 716 KB + `Regex` 333 KB、内訳実測からの見積もり） | なし | なし（`Host.cs` の `CodePagesEncodingProvider` は独自 `cp932.bin` のため未使用、`Files.cs` のデバイス名 `Regex` は 1 箇所のみ） | 低 |
| 6 | **`EnableCompressionInSingleFile=true`** | CLI | トリム併用時 **-5.60 MB**（21.1 → 15.5 MB、実測） | なし | 起動時間悪化（Windows 実測 +94 ms、Linux トリム併用実測 +15 ms） | 低 |
| 7 | **フレームワーク依存版（`--self-contained false`）** | CLI | **-73.38 MB**（80.3 → 6.93 MB、PDF 除外で 2.24 MB、実測） | 自己完結性 | 実行環境に .NET 10 ランタイム事前導入が必須 | 低（配布形態の追加） |
| 8 | **Native AOT（`PublishAot=true`）** | CLI | **推定 -70〜72 MB**（PDF あり ~8–10 MB、PDF なし ~4–6 MB、見積もり・未実測） | なし（要リフレクション確認） | Windows CI に C++ Build Tools 必須。起動時間は 10–30 ms 級へ大幅改善見込み | 中〜高 |
| 9 | **`InvariantGlobalization=true`** | トリム済 CLI | **-127 KB**（実測） | カルチャ依存機能 | 効果極小の割に将来の日本語カルチャ処理制約リスクあり | 低（非推奨） |
| 10 | **フォントのサブセット化で PDF 維持** | GUI / CLI | **数%未満**（見積もり） | JIS 3/4 水準を削るなら表示劣化 | JIS X 0213 全 11,233 文字を明細表示するため削れる余地が小さく、OFL 改変管理・フォント生成工程が増える | 高（非推奨） |
| 11 | **文字集合データの外部ファイル化** | GUI / CLI | **-1.82 MB**（総配布容量は不変） | 単一 EXE 完結性 | ファイル欠落・差し替えリスクが生じ設計方針に反する | 中（非推奨） |
| 12 | **GUI / CLI の分離** | GUI (`net48`) | **数十 KB 未満**（コード全体が 172 KB のみ） | 互換 CLI または GUI | サイズ削減効果がほぼ皆無 | 中（非推奨） |

#### `PublishTrimmed=true` の動作検証メモ（`linux-x64` 実測）
- `EnableTrimAnalyzer=true` 付きで `PublishTrimmed=true` 発行を実行したところ、**IL トリム警告は 0 件**だった。
- 発行した `linux-x64` トリミング済みバイナリ（23,023,501 B）で `version`、`convert-text --charset jis0208 --pdf --csv-log --details`、`filter-map --source-range cp932 --sort conversion`、`inspect-char`、`export-charset --charset all` を実行し、さらに `scripts/test-pdf.py` の字形・抽出検査まで全件通過を確認した。

---

## 4. ライト版の設計と一本化の検討

### 4.1 3 案の比較

| 案 | 構成 | サイズ見込み（実測＋圧縮見積もり） | メリット | デメリット・保守コスト |
|---|---|---|---|---|
| **案 A（推奨・第1段階）: 通常版の無劣化軽量化で一本化** | PDF を含む全機能を維持したまま、`*.bin` 圧縮 + `Report.ttf` 圧縮 + CLI `PublishTrimmed=true` + 未使用 `CodePages`/`Regex` 削除を適用 | GUI: 6.67 MB → **約 3.67 MB（-45%）**<br>CLI: 80.3 MB → **約 17.0 MB（非圧縮）** / **約 14.3 MB（圧縮）**（-79〜-82%） | 機能削除ゼロ、既存コマンド・終了コード・両ランタイム同等性 100% 維持、Release 添付数・CI 増加なし | GUI は 3.67 MB まで（1 MB 未満にはならない） |
| **案 B（第2段階オプション）: 通常版維持＋PDF 除外「Lite」版を追加配布** | 案 A に加え、`JisDegradation.Reporting`（`Report.ttf` 含む）を除外した Lite 版を条件コンパイル（`#if !LITE`）で追加発行 | GUI Lite (`net48`): **約 0.65 MB（650 KB、-90%）**<br>CLI Lite (`.NET 10` 自己完結): **約 14.0 MB**（圧縮 **約 11.0 MB**）<br>CLI Lite (FDD): **約 0.89 MB** | メール添付・端末大量配布など「PDF 不要で極小サイズ」の用途に対応可能 | Release 添付増、CI（`smoke.py` / `gui-test.ps1` / `package.py`）とドキュメントの保守コスト増 |
| **案 C（非推奨）: 既存通常版を PDF なしへ置換** | 既存 EXE から PDF を削除し、PDF は別ツール／プラグイン化 | 案 B の Lite と同等 | 配布点数を増やさない | 既存の `--pdf` ユーザーに対する破壊的変更 |

### 4.2 推奨方針とライト版の詳細設計（案 B を採用する場合）

**推奨は「まず案 A で通常版を無劣化軽量化し、それでも 1 MB 未満の極小配布需要がある場合に案 B（特に `JisDegradation.Lite.exe` 650 KB 級）を追加する」2 段階構成**である。理由は、現行サイズ問題の主因が CLI では未トリミング BCL（59 MB）、GUI では非圧縮フォント＋非圧縮 `ucd.bin`（6.28 MB）にあり、機能を 1 つも削らずに CLI を約 1/5、GUI を約半分まで縮められるためである。

案 B（ライト版）を実装する場合の仕様:
- **削るもの**: `JisDegradation.Reporting`（`Report.ttf` 4.67 MB、`OFL.txt`、PDF 生成コード）。GUI の設定タブでは PDF 出力欄・上限設定を非表示（または無効＋注記）にする。
- **残すもの**: `Core` 全機能（変換・`filter-map`・`validate-map`・`inspect-char`・`export-charset`・TXT/CSV ログ・バッチ・GUI の他タブすべて）。
- **不変条件の維持**:
  - テキスト変換結果、TXT/CSV ログ、統計、`filter-map` 出力、通常時の終了コードは通常版・両ランタイム間で **完全一致** を維持する。
  - ライト版で `--pdf` / `--pdf-limit` が指定された場合は、通常版と同じ終了コード体系に従い **終了コード 2（引数・設定エラー）** で「このライト版は PDF レポート出力に対応していません」と `stderr` へ明示出力する（サイレント無視はしない）。
- **命名と配布形態**: 既存添付を置換せず、`JisDegradation.Lite.exe`（単体、`net48` 約 650 KB）および必要に応じ `JisDegradation.Cli.Lite.exe`（または `jis-degradation-<ver>-lite-windows.zip`）を追加添付とする。
- **テスト・CI への影響**: `smoke.py` に Lite モード（`--pdf` が終了コード 2 で拒否され、他の全コマンドは通常版とバイト一致することを検証）を追加し、`package.py` の添付リスト・SBOM・`SHA256SUMS.txt` を拡張する。

---

## 5. 高速化・起動時間短縮の検討

### 5.1 現行の計測事実

- **Windows 実測（`docs/BENCHMARKS.md`、v0.1.0 調整後）**:
  - 1 GiB 混在: Framework 106.32 MB/s / .NET 10 106.05 MB/s
  - 100 MiB CP932: Framework **77.77 MB/s** vs .NET 10 **56.90 MB/s**（.NET 10 が 27% 遅い）
  - 1 MiB `details` CSV: Framework 3.96 MB/s（34.08 MiB）vs .NET 10 3.71 MB/s（**75.30 MiB** へ倍増）
- **Linux `.NET 10` v0.2.0 簡易実測（トリミング済み単一 EXE、`linux-x64`、3 回中央値）**:
  - UTF-8 50 MiB（ログなし）: 0.600 s（**87.4 MB/s**）
  - CP932 50 MiB（入出力とも CP932）: 0.794 s（**66.0 MB/s**）
  - UTF-8 1 MiB（ログなし）: 0.230 s（**4.6 MB/s**）
  - UTF-8 1 MiB（`--details` CSV あり）: 0.602 s（**1.7 MB/s**、ログなし比 **2.6 倍遅化**）
- **Linux `.NET 10` 起動時間（`version` 5 回中央値、初回展開除く）**:
  - `untrimmed`（80.43 MB）: **53.3 ms**
  - `trimmed`（23.05 MB）: **134.5 ms**（+81.2 ms）
  - `trimmed + compressed`（17.48 MB）: **149.9 ms**（+96.6 ms）

### 5.2 コード解析で特定したボトルネックと高速化候補

| 順位 | ボトルネックと箇所 | 原因 | 改善案 | 期待効果（見積もり） | リスク・検証方法 |
|---:|---|---|---|---|---|
| 1 | **CP932 2 バイト出力経路**（`Engine.cs` L217–229） | `.NET 10` 側の出力分岐に `Length == 3` と `Length == 1` しかなく、CP932 の 2 バイト文字が毎回 `AsSpan().CopyTo(...)`（`Memmove`）へフォールバックしている | `else if (encoded.Length == 2)` の直接 2 バイト書き込みを追加。併せて `TextCodec.cs` `ScalarReader.Next()` で `cp932` 判定を UTF-8 3 バイト判定の前に配置し、2 バイト目も `index < count` インライン読取にする | .NET 10 の CP932 スループットを Framework 並み（+20〜35%）へ改善 | リスク極小。`benchmarks/measure.py` の `cp932` ケース＋全 9,800 CP932 符号テストで検証 |
| 2 | **詳細 CSV 生成の過剰割当**（`ConversionLog.cs` L31–44） | 1 明細行ごとに `new object[34]`、`new object[13]`、値型 6 個のボックス化、`Points()` 3 回の再計算、LINQ `Select(Escape)`、34 列の文字列結合を行い、1 行あたり 50 回超のヒープ割当が発生 | `Decision` に `SourceCode`/`MappedCode`/`ActualCode` をキャッシュし、`ConversionLog.Detail` を再利用 `StringBuilder`＋固定空列プレフィックス（`",,,,,,,,"`）の直接書き出しへ変更 | `details` ケースの処理時間 **30〜60% 短縮**、ピークメモリを通常並み（~36 MiB）へ大幅削減 | リスク低。既存 CSV 出力との完全バイト一致テスト（`--excel-safe` 含む）で検証 |
| 3 | **単一スカラーマップ時のリングバッファ負荷**（`Engine.cs` L90–198） | v0.2.0 で導入した `Ensure(1)` ローカル関数・`lookScalars[]`/`lookStarts[]` 配列読み書き・ラップアラウンド計算を、`map.MaxSourceScalars == 1` のマップでも毎スカラー実行している | `map.MaxSourceScalars == 1` 時はリングバッファを経由せず 1 段ローカル変数先読みの軽量ループに分岐（または `maxLookahead` を 8 固定にしてビットマスク `& 7` 化＋`Ensure` 手動展開） | 単一スカラーマップの `large`/`mapped` で **+5〜15%** のスループット改善 | リスク低〜中（2 経路の完全一致を xUnit 差分テスト＋`measure.py` で検証） |
| 4 | **`Decision` 出力バイトのインライン化**（`Engine.cs` L47–54, L87） | `Decision` が参照型かつ `byte[] Bytes` を保持するため、文字ごとに 2 段階のポインタ参照とキャッシュミスが発生 | 1〜4 バイト出力を `uint PackedBytes` + `byte ByteLen` にインライン化（5 バイト以上の複数スカラー出力のみ `byte[]` 併用）。可能ならキャッシュ配列を `struct` 配列化 | `large`/`cp932`/`mapped` で **+5〜15%** 改善 | リスク低。複数スカラー出力（5〜32 バイト）の境界テストで検証 |
| 5 | **起動時の `CharacterData` 静的初期化**（`CharacterData.cs` L46–75） | `convert` 実行時でも起動直後に `jis.bin` 11,233 件の `Position`＋`string.Format("1-01-01")` と `cp932.bin` 9,800 件の `Hex932`＋`DecodeCodes` 辞書を生成（`inspect-char`/`export-charset` 専用データを先行確保） | 変換用の最小表（BMP ビットフラグ配列＋補助平面集合＋`Decode`/`Encode` 配列）だけを即時構築し、面区点文字列・16進文字列辞書は `Properties` と同様に遅延初期化へ分離 | 小規模入力・CLI 起動時間の **10〜30 ms 短縮**、初期メモリ削減 | リスク低。スレッドセーフ（`Lazy` / 静的ネストクラス）維持、`inspect-char`/`export-charset` テストで検証 |

### 5.3 トリミングと起動時間のトレードオフ（重要な実測知見）

Linux 実測で `PublishTrimmed=true` により起動時間が **53.3 ms → 134.5 ms** へ伸びた主因は、.NET 10 ランタイム同梱の ReadyToRun（R2R）ネイティブイメージがトリミング時に破棄され、起動時の JIT コンパイル量が増えるためである。

- **検証必須事項**: Windows 実機（`benchmarks/measure.py`）で `PublishTrimmed=true` 単独、`PublishTrimmed=true + PublishReadyToRun=true`（サイズ増と起動短縮のバランス）、および `CharacterData` 遅延初期化との組み合わせを実測してから配布設定を確定する。
- **将来的な抜本策**: 起動時間を 10–30 ms 級まで短縮しつつサイズも 10 MB 以下にしたい場合は、`PublishAot=true`（Native AOT）が唯一の抜本解となる。

---

## 6. 未決事項

### 6.1 ユーザー判断が必要な事項（U1〜U4）

| ID | 論点 | 選択肢 | 推奨 |
|---|---|---|---|
| **U1** | **軽量化の基本方針（一本化 vs ライト版追加）** | A: まず通常版を無劣化軽量化（案 A: `*.bin` 圧縮＋`Report.ttf` 圧縮＋CLI トリム＋未使用 BCL 整理）して一本化し、必要なら後日ライト版を追加<br>B: 最初から通常版軽量化と並行して PDF 除外の Lite 版（案 B）も Release 添付に追加<br>C: 既存通常版から PDF を分離（非推奨） | **A**（機能・互換性・CI コストを傷めず CLI 80→17 MB、GUI 6.7→3.7 MB を達成可能） |
| **U2** | **CLI の `EnableCompressionInSingleFile` 採否** | A: トリミング後は非圧縮（~17 MB、起動優先）<br>B: トリミング＋圧縮（~14 MB、サイズ優先・起動時間増を許容） | **A**（Windows 実機ベンチマークで起動差が許容内なら B も可） |
| **U3** | **フレームワーク依存版（.NET 10 前提・~6.9 MB / PDF なし ~0.9 MB）の追加要否** | A: 追加しない（オフライン単体 EXE 原則を維持）<br>B: 自己完結版とは別に Release 添付へ追加 | **A**（社内標準端末等で .NET 10 導入済み環境が多い場合のみ B） |
| **U4** | **Native AOT の導入検討時期** | A: 次段階（まずトリミング＋高速化を先行し、CI に C++ Build Tools を入れる負担を避ける）<br>B: 今すぐ CLI を Native AOT 化してサイズ ~10 MB 未満・起動高速化を狙う | **A** |

### 6.2 実装判断事項（I1〜I4、推奨どおりで進行可）

| ID | 論点 | 推奨方針 |
|---|---|---|
| **I1** | 埋め込みリソース圧縮形式 | 標準ライブラリ（`System.IO.Compression.DeflateStream`、追加 NuGet 不要）を使用し、生成スクリプト（`generate.py` 等）とビルド時に決定的に生成する |
| **I2** | 高速化の実装優先順 | (1) `Engine.cs` CP932 2 バイト経路＋`TextCodec.cs` 読取順 → (2) `ConversionLog.cs` 詳細 CSV 割当削減 → (3) `CharacterData` 遅延初期化 → (4) 単一スカラーマップ用ファストパス／`Decision` インライン化。各段階で `benchmarks/measure.py` の Windows 実測比較を行う |
| **I3** | `PublishTrimmed=true` の設定場所 | `JisDegradation.Cli.csproj` の `<PropertyGroup>` に記述する（コマンドライン引数 `-p:PublishTrimmed=true` は `net48` 参照に波及し `NETSDK1124` で失敗するため） |
| **I4** | `InvariantGlobalization` の扱い | 削減量が 127 KB と極小のため無効（既定）を維持する |
