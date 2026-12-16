# JIS 縮退ツール

[Windows 版・SDK をダウンロード](https://github.com/ShutenOishi/jis-degradation/releases/tag/v0.6.2) ・ [使い方ガイド (HowToUse.ja.txt)](HowToUse.ja.txt) ・ [English](README.en.md) ・ [変更履歴](CHANGELOG.md)

Unicode の異体字などを指定の対応表で一度だけ変換し、出力文字集合と文字コードの両方を検査する。オフラインで利用できる。

- **内蔵マップ (`builtin`)**: 公式の **MJ 縮退マップ Ver.1.2.0**（IPA / 一般社団法人文字情報技術促進協議会、CC BY-SA 2.1 JP）から生成した **21,623 件**を収録（単一スカラー 12,561 + IVS 8,973 + SVS 89、縮退先は全件 JIS X 0213 内、再生成ツールは `tools/generate-mj-map/`）。業務要件に応じて外部 CSV も指定できる。

|目的|v0.6.2 の選び方|
|---|---|
|画面で試す・互換 CLI を使う|windows.zip または JisDegradation.exe。Windows x64 と .NET Framework 4.8 以降が必要。ダブルクリックで GUI|
|大量ファイルの処理を自動化する|cli-win-x64.zip または JisDegradation.Cli.exe。Windows x64、Native AOT（ランタイム導入不要）。引数なしでヘルプ|
|C# に組み込む|sdk.zip の Core DLL（net48、netstandard2.0、net10.0）、または Core の nupkg。PDF は別の Reporting DLL|
|対応を調べる|character-sets.zip の16一覧と manifest。サンプル CSV は sample-mappings.zip|
|MJ マップを独自加工・監査する|mj-map.zip（処理済み CSV 21,623件、自己参照込み最小限 2列 CSV `-raw.csv` 31,677件、全 58,862 図形メタデータ CSV `-metadata.csv` 64,200行、重複除去レポート `duplicates-report.md`、検証レポート、CC BY-SA 2.1 JP ライセンス同梱）|

ZIP 名の先頭は `jis-degradation-0.6.2-`。単体 EXE はそれぞれ1ファイルで動く。ダウンロード後に同梱の `scripts/verify-checksums.ps1`、または PowerShell ワンライナー（`Get-Content SHA256SUMS.txt | ForEach-Object { $h,$f=$_ -split '\s+',2; if(Test-Path $f){ (Get-FileHash $f).Hash -eq $h } }`）・Linux (`sha256sum -c SHA256SUMS.txt`) で `SHA256SUMS.txt` と照合する。配布対象と [制約](docs/KNOWN_LIMITATIONS.md) を確認する。

## 最初の変換

- **GUI で試す**: 「変換設定」で文字コードと文字集合を確認し、「テキスト」に `髙﨑𠮷😀か゚` を貼って変換すると `高﨑吉〓か゚` になる（`髙→高`・`𠮷→吉` は内蔵 MJ マップで縮退、`﨑` は JIS X 0213 のためそのまま、最後の「か゚」は JIS X 0213 の 1 文字）。ファイルはまずプレビューして別名で保存する。
- **GUI / CLI 共通プロファイル (`version: 2`)**: 変換・マップ設定は JSON プロファイルとして保存・読込でき、EXE 同階層の `JisDegradation.profile.json` は自動読込される。CLI では `--profile` で短いコマンド実行・明示オプションによる上書き・`--no-profile` で無効化、`profile init / validate / show` で雛形作成・検証・確認ができる。
- **外部マップと多スカラー対応**: 外部 CSV は縮退元・縮退先ともに最大 8 Unicode スカラー（半角カナ濁点 `ｶﾞ→ガ`、複数文字展開 `㈱→(株)`、空白同士 `　→ ` など）に対応。既定で自己参照を自動除外（`--keep-self-ref` で維持、`--hide-excluded-self-ref` で警告抑止）し、非循環連鎖を読込時に静的平坦化する（`--no-resolve-chains` で 1 段適用に戻せる。循環は検証エラー）。
- **マップ検証・絞り込み・統合・比較・並列処理**:
  - `validate-map --diagnostics-csv`（`--diagnostics-kind` 種別指定・`--strict` 警告エラー化対応）や GUI「マップ」タブで診断一覧を CSV 出力
  - `filter-map --source-range ... --target-range ... --sort conversion`（`--input-encoding cp932` も利用可）で縮退元・縮退先を絞り込み・並べ替え
  - `merge-map` でベースマップと上書きマップを統合（`--on-conflict override|error`）、`diff-map` で 2 つのマップの差分をテキスト/CSV 出力
  - 複数ファイル変換は `--jobs N`（既定 1）で決定論的並列処理に対応

PowerShell では次の例で、入力を UTF-8 BOM なし、出力を BOM 付きにする。出力先とログには未使用の名前を選ぶ。

```powershell
.\JisDegradation.Cli.exe convert --input input.txt --input-encoding utf8 --output out.txt --output-encoding utf8-bom --charset jis0213 --map builtin --csv-log result.csv
$LASTEXITCODE
```

- 終了値 `1` は代替・削除を含む完了（または `validate-map --strict` の警告検出、`scan --fail-on-changes` の変換発生）。既定の代替は「〓」。欠落を許さない場合は `--on-unmappable abort` を選ぶ。
- CP932 と JIS 所属は別の条件であり、入力の自動判定はしない。上書きは明示指定時だけ、安全性の単位はファイルごと（ログと PDF にパスや文字情報が残り得る）。

## ガイド

- [GUI](docs/GUI_MANUAL.md) ・ [CLI と終了コード](docs/CLI_REFERENCE.md) ・ [ログ・PDF](docs/REPORT_FORMAT.md) ・ [DLL](docs/API_REFERENCE.md)
- [マップ作成](docs/MAPPING_FORMAT.md) ・ [MJ 縮退マップ再生成](tools/generate-mj-map/README.md) ・ [MJ 検証レポート](data/mappings/mj-1.2.0/validation-report.md) ・ [マップ絞り込み設計](docs/MAP_FILTER_DESIGN.md) ・ [入出力範囲指定設計](docs/MAP_FILTER_RANGE_DESIGN.md) ・ [複数スカラー・ソート設計](docs/MAP_MULTI_SCALAR_DESIGN.md) ・ [縮退規則](docs/DEGRADATION_ALGORITHM.md) ・ [文字集合](docs/CHARACTER_SETS.md) ・ [符号化](docs/ENCODING.md) ・ [出典](docs/DATA_PROVENANCE.md)
- [要件](docs/REQUIREMENTS.md) ・ [設計](docs/ARCHITECTURE.md) ・ [ビルド](docs/BUILD.md) ・ [検証](docs/TESTING.md) ・ [測定](docs/BENCHMARKS.md) ・ [配布](docs/RELEASE.md) ・ [安全性](docs/SECURITY.md)

[コード本体・自作サンプル・生成ツールは MIT](LICENSE)。内蔵および同梱の MJ 縮退マップデータ（`builtin.csv.deflate`・CSV・検証レポート）は別著作物として [CC BY-SA 2.1 JP](licenses/CC-BY-SA-2.1-JP.txt)（再配布時は通知保持、データ改変時のみ継承義務）。[第三者資料の条件](THIRD-PARTY-NOTICES.md) を保持する。パッケージから読む場合は [同じ版のオンライン文書](https://github.com/ShutenOishi/jis-degradation/tree/v0.6.2/docs) を参照。

## CI 連携・補完・追加マップ雛形

- `scan --fail-on-changes` 向け GitHub Actions テンプレートを [docs/ci/jis-degradation-scan.yml](docs/ci/jis-degradation-scan.yml) に同梱（配布 ZIP にも収録）。
- `scan --suggest-map-csv` で未登録文字の最小追加マップ雛形（UTF-8 BOM 付き `縮退元,縮退先`）を出力、`--rerun-failed` で失敗ファイルのみ再実行（再帰フォルダー構造保持）、`completion powershell|bash|zsh` でシェル補完を生成可能。
