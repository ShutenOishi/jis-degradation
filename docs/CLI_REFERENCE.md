# 両 EXE 共通のコマンド

引数なしでは JisDegradation.exe は GUI、JisDegradation.Cli.exe は help。オプションはコマンドの後に空白で区切って指定する。識別子は小文字。PowerShell で終了コードは `$LASTEXITCODE`、cmd では `%ERRORLEVEL%`。起動例の出力先には新しい名前を使う。

```powershell
$exe = '.\JisDegradation.Cli.exe'
& $exe help
& $exe version
& $exe convert-text --text '髙﨑𠮷' --output hello.txt
& $exe export-map --output map.csv
& $exe validate-map --map map.csv --map-header --search '髙' --strict
& $exe validate-map --map map.csv --diagnostics-csv diag.csv --diagnostics-kind self-ref,chain
& $exe filter-map --source-range cp932 --target-range jis0208 --sort conversion --map map.csv --output map-cp932-0208.csv --report removed.csv --verbose
& $exe inspect-char --codepoint 'U+304B U+309A' --charset jis0213 --output-encoding cp932
& $exe export-charset --charset all --output tables
& $exe convert --input '日本 語.txt' --input-encoding utf8 --output new.txt --charset jis0208 --output-encoding utf8-bom --map map.csv --log job.log --csv-log job.csv --details --pdf job.pdf
& $exe convert --input-dir in --output-dir out --pattern '*.txt' --pattern '*.csv' --exclude 'skip*' --recursive --jobs 4 --list
& $exe convert --input a.txt --input b.txt --overwrite --backup --dry-run
```

## 入出力

- `convert` は `--input`（反復可）・`--input-dir`・`--rerun-failed JSON`（A4 `--summary-json` の失敗ファイルのみ再実行）を入力とし、保存は `--output`（単一）・`--output-dir`（複数可）・`--overwrite` のいずれか。**【破壊的変更】ファイル／フォルダー指定時は出力先（`--output` / `--output-dir` / `--overwrite`）の明示が必須**（未指定は終了コード `2`）。標準入力（`--input` 省略または `--input -`）時のみ出力先省略で stdout となる。バイト入力は `--input-encoding utf8|utf8-bom|cp932`、既定 utf8。必ず元データに合わせる。
- `convert-text (--text TEXT | --text-base64 BASE64)` は引数文字列を変換し stdout または `--output` へ出す。機密データは引数に入れない。**【破壊的変更】単一文字列変換に無関係な `--stream` / `--no-stream` / `--collision` / `--backup` / `--no-backup` は終了コード `2` で拒否する**（許可されるのは `--profile` / `--no-profile` / `--map*` / `--charset` / `--output-encoding` / `--output` / `--on-unmappable` / `--replacement` / `--log` / `--csv-log` / `--pdf*` / `--summary-json` / `--details` / `--anonymous` / `--excel-safe` / `--dry-run` / `--warnings-as-success` / `--quiet` / `--summary` / `--verbose`）。
- `scan [--text TEXT | --text-base64 BASE64 | --input FILE ... | --input-dir DIR | --rerun-failed JSON] [--charset jis0213|jis0208|unicode] [--output-encoding utf8-bom|utf8|cp932] [--fail-on-changes] [--suggest-map-csv CSV]` は出力ファイルを一切作成せずに縮退対象・代替対象・エラー件数を事前チェックする（`--fail-on-changes` で 1 件以上の変更・代替検出時に終了コード `1`、`--suggest-map-csv` で未登録の代替・削除・中断対象文字を UTF-8 BOM 付き・ヘッダー `縮退元,縮退先` の雛形 CSV として出力し、縮退先を埋めればそのまま `validate-map` / `merge-map --override` へ渡せる。なお `--excel-safe` 併用時は数式誤解釈防止のため先頭 `=`/`+`/`-`/`@` 等に `'` が付くため、マップ入力として直接再利用する場合は `--excel-safe` なしで出力する）。`--profile` / `--no-profile` / `--jobs` / `--log` / `--csv-log` / `--pdf` / `--summary-json` に対応。GitHub Actions 向けテンプレートは [docs/ci/jis-degradation-scan.yml](ci/jis-degradation-scan.yml) を参照。
- `convert --input - --output -` は標準入力から標準出力へ変換し、進捗・診断・サマリーは標準エラーへ分離する。既定では入力不正・`abort` 時の部分出力を防ぐため一時スプール経由で原子性を保ち、`--stream` 指定時は一時ファイルなしで直接 `stdout` へ逐次ストリーミング出力する（`--no-stream` はプロファイル等で有効化した `--stream` を一時スプール経由に戻すオプション。パイプ切断時は即座に終了コード `6` で停止）。
- フォルダは既定で直下の *.txt と *.csv。ファイル名に対し `--pattern` と `--exclude` を複数指定可能（* は0個以上、? は1個のスカラー。大文字小文字を区別しない）。`--recursive` で下位を含め、`--flatten` で階層を除く。明示したマップ、ログ、レポート、出力フォルダ、.bak、一時ファイル、リンクは探索対象外。入力重複、出力同士の衝突や自己参照は事前エラー。`--list` で予定を stderr へ表示し終了。`--continue-on-error` で実行中の個別失敗後も続行。
- `--jobs N`（`1..64`、既定 `1`）は複数ファイル変換の最大並列数を指定する（単一ファイル内チャンク並列は行わない）。`N >= 2` では入力ファイル単位で並列処理しつつ、メインスレッド側で入力インデックス順に確定出力するため、出力ファイル・TXT/CSV/詳細ログ・PDF レポート・`--verbose`（先頭 500 件）・サマリー・終了コードは `--jobs 1` と決定論的に一致する。混在エラー時は `--continue-on-error` 指定なら全ファイルを処理して終了コード `7`、未指定なら最初の失敗を検知した時点で新規ファイルの投入を止め、実行中ファイルの完了後に実行済み分をインデックス順でログへ記録して終了コード `7` を返す（先に確定済みのファイルはファイル単位の安全性不変条件どおりディスクに残る）。
- `--collision fail|skip|replace` は別出力の既存ファイルに対する方針（既定 fail）。`--overwrite` は入力自体の置換。どちらの置換も `--backup` が既定。`--no-backup` で無効化。`--dry-run` は変換を検査しデータ・バックアップを作らない。指定したログと PDF は保存する。

## 共通設定と照会

- `--charset jis0213|jis0208|unicode`、`--output-encoding utf8-bom|utf8|cp932`、`--on-unmappable replace|abort|remove` はそれぞれ先頭が既定。`--replacement 〓` は replace の代替。remove は情報を失う。
- `--map builtin`（既定の MJ 縮退マップ 1.2.0・21,623 件）または CSV パス。外部は `--map-header` が既定、省略形式には `--map-no-header`。既定で自己参照（`a→a`）を除外し（`--exclude-self-ref` 既定 ON、従来挙動に戻す場合は `--keep-self-ref`）、非循環連鎖（`a→b`, `b→c` ⇒ `a→c`）を読込時に静的平坦化する（`--resolve-chains` 既定 ON、1 段適用に戻す場合は `--no-resolve-chains`。連鎖解決有効時に循環・循環合流がある場合は終了コード 3）。自己参照除外 ON のとき、除外された自己参照行の診断・警告（`自己参照（除外）` およびその行に対する JIS0213 範囲外警告・診断）は既定では表示される（`--show-excluded-self-ref`）が、`--hide-excluded-self-ref` で抑止できる（`--keep-self-ref` や `--show-excluded-self-ref` との同時指定は終了コード 2）。抑止時でもマップ概要および診断サマリーの除外件数表示（`自己参照除外 N件`）は常に維持される。
- `validate-map` は検証結果・診断サマリー・対応（定義順）を出力し、`--search`（文字および `U+XXXX` コードポイント一致・一致件数表示）で絞れるほか、`--diagnostics-csv CSV` で構造化診断一覧（UTF-8 BOM 付き CSV、既存ファイル上書き禁止、`--excel-safe` 対応）を保存できる。`--diagnostics-kind all|error,self-ref,chain,cycle,cycle-entry,duplicate,outside-0213` で種別絞り込みが可能（`--diagnostics-csv` を伴わない `--diagnostics-kind` の単独指定は終了コード 2）。`--strict` を指定すると、検証エラーがない状態で警告が 1 件以上ある場合に終了コード `1` を返す（未指定時は `0`。検証エラーがある場合はエラー優先で `3`。対象となる警告は重複・自己参照［`--hide-excluded-self-ref` で抑止された除外行を除く］・非循環連鎖・`--no-resolve-chains` 時の循環/循環合流・JIS0213 範囲外の縮退先。`--diagnostics-csv` 保存は終了コードに関わらず通常どおり行われ、`--quiet` で標準エラー出力を抑えても終了コード `1` は変わらない）。
- `merge-map [--base builtin|CSV] [--base-header|--base-no-header] --override CSV ... [--override-header|--override-no-header] [--on-conflict override|error] [--sort preserve|conversion] [--output FILE] [--output-header|--output-no-header] [--exclude-self-ref|--keep-self-ref] [--show-excluded-self-ref|--hide-excluded-self-ref] [--resolve-chains|--no-resolve-chains] [--dry-run]` は、ベースマップ（省略時 `builtin`）へ 1 つ以上の `--override` CSV を順に統合し、自己参照除外・非循環連鎖解決と再検証を通した UTF-8 BOM 付き CRLF CSV を出力する。`--on-conflict override`（既定）は異なる縮退先を後勝ちで上書きし、`--on-conflict error` は異なる縮退先の競合が見つかった時点で終了コード `3` を返す（同一縮退先の重複は競合とみなさない）。既存ファイルの置換や入出力の同一パスは拒否する。
- `diff-map --old builtin|CSV [--old-header|--old-no-header] --new builtin|CSV [--new-header|--new-no-header] [--output FILE] [--format txt|csv] [--excel-safe|--no-excel-safe] [--exclude-self-ref|--keep-self-ref] [--show-excluded-self-ref|--hide-excluded-self-ref] [--resolve-chains|--no-resolve-chains]` は、旧マップと新マップを比較し、追加（`added` / `+`）・削除（`removed` / `-`）・変更（`modified` / `~`）をテキスト（既定）または 7 列 CSV で標準出力または `--output` へ出力する。
- `inspect-char` は `--char` か `--codepoint` の一方で 1〜8 Unicode スカラー（単一文字・JIS 複合文字・IVS・絵文字+VS16・複数スカラー縮退元等）を照会し、構成スカラー詳細とマップ適用後（連鎖解決経路・複数スカラー縮退先を含む）の出力可否を表示する。外部マップにエラーがある場合も文字属性自体は表示し、マップ欄に読込エラーを明示する。
- `filter-map [--source-range unicode|jis0213|jis0208|cp932] [--target-range unicode|jis0213|jis0208|cp932] [--include-common] [--sort preserve|conversion] [--input-encoding cp932|utf8|utf8-bom] [--map builtin|CSV] [--map-header|--map-no-header] [--exclude-self-ref|--keep-self-ref] [--show-excluded-self-ref|--hide-excluded-self-ref] [--resolve-chains|--no-resolve-chains] [--output FILE] [--output-header|--output-no-header] [--report CSV] [--excel-safe] [--dry-run]` は、縮退元（入力側）と縮退先（出力側）の両方の範囲条件を満たすエントリだけを残した UTF-8 BOM 付き CRLF CSV を新規作成する（複数スカラー列は全構成トークンの AND 判定）。`--source-range` と `--target-range` の既定はいずれも `unicode`、`--sort` の既定は `preserve`（元順序保持）。`--sort conversion` を指定すると残存エントリを変換優先順（スカラー数降順 → Unicode スカラー昇順）に並べ替えて出力する（`--sort` の単独指定も受理する）。`jis0208` / `jis0213` の範囲指定は既定で厳密所属のみで、`--include-common` を付けると共通許容 161 文字を `jis0208` / `jis0213` が指定された側（入出力とも対称）へ追加できる。v0.1.1 互換の `--input-encoding` も維持し、`--input-encoding cp932 --target-range jis0208` の併用を許可する一方、`--input-encoding` と `--source-range` の同時指定および範囲・`--sort` の全省略は終了コード 2 で拒否する。出力のヘッダー有無は省略時に入力へ追従し、`--output-header` / `--output-no-header` で明示切替できる。同一重複は先出1件に集約し、既定では自己参照を除外・非循環連鎖を平坦化する（`--keep-self-ref` / `--no-resolve-chains` で従来挙動に戻せる）。`--report` で除去エントリ全件（区分 `Side`: `source`/`target`/`both` を含む 7 列 CSV、`SourceLine` 昇順維持）を出力でき（`--dry-run` 時も保存、`--excel-safe` 対応）、`--verbose` で最大 500 件を stderr に表示する。縮退先範囲の指定により 1 件以上除去された場合は、変換時に除去済み縮退元が未登録扱いとなる旨の注意を stderr に出す（終了コードは 0）。既存ファイルの置換や入出力の同一パスは拒否し、絞り込み後に 0 件になった場合は出力を作らず終了コード 3 を返す。
- `profile init [--output FILE] [--minimal] [--overwrite]` / `profile validate FILE` / `profile show [--profile JSON | --no-profile] [--minimal]` はプロファイル JSON（`version: 2`）の作成・検証・有効設定の確認を行う。`profile init` は省略時カレントディレクトリの `JisDegradation.profile.json` へ雛形を出力し（既存時は `--overwrite` が必要、`--minimal` で `"version": 2` のみの最小差分を出力）、`profile validate` は構文・未知キー・範囲外を終了コード `2`（未存在は `6`）で検出し、`profile show` は既定プロファイルと `--profile` を合成した最終設定を表示する。
- `export-map --output FILE` は内蔵 CSV 原本。`export-charset --charset NAME --output FILE` は [一覧名](CHARACTER_SETS.md)、jis0208、jis0213、unicode または all（全一覧、新規フォルダ）。既存ファイルは置換しない。
- `--log` TXT、`--csv-log` CSV、`--pdf` PDF の各出力パス。`--details` / `--no-details` で TXT/CSV 明細、`--excel-safe` / `--no-excel-safe`、`--anonymous` / `--no-anonymous`、`--pdf-limit 500`, `--summary-json JSON` は [記録仕様](REPORT_FORMAT.md) を参照。`--quiet` / `--summary` / `--verbose` で診断出力量を切り替え可能。照会結果とヘルプは stdout。`--version` と `--help` も利用可能。
- **設定ファイル（`--profile JSON` / `--no-profile`、GUI プロファイルと同一形式 `version: 2`）**: `convert` / `convert-text` / `scan` / `validate-map` / `filter-map` / `merge-map` / `diff-map` / `inspect-char` / `profile show` で利用可能。優先順位は **組み込み既定値 < EXE 同階層の `JisDegradation.profile.json`（カレントディレクトリは探索しない） < `--profile JSON` < コマンドライン明示指定**。省略キーは下位層を継承するため、`{"version": 2, "charset": "jis0208", "outputEncoding": "cp932", "jobs": 4}` のような短い JSON も記述可能。プロファイル内の相対 `map` パスはプロファイル配置ディレクトリ基準で解決される。設定ファイルで指定できるのは再利用可能な変換・マップ・検証・絞り込み設定 27 項目のみで、実行固有の入出力パス（`--input` / `--input-dir` / `--output` / `--output-dir` / `--text` / `--log` / `--csv-log` / `--pdf` / `--diagnostics-csv` / `--report` / `--dry-run` / `--list` 等）はコマンドラインで指定する。真偽値は `--no-overwrite` / `--no-backup` / `--no-continue-on-error` / `--no-details` / `--no-anonymous` / `--no-excel-safe` / `--no-warnings-as-success` / `--no-strict` / `--no-include-common` / `--keep-self-ref` / `--show-excluded-self-ref` / `--no-resolve-chains` / `--summary` で ON→OFF 方向の上書きが可能。壊れた JSON・未知キー・旧 `version: 1`・範囲外値は終了コード `2` で停止し（壊れた既定プロファイルは `--no-profile` で回避可）、読込時は `--quiet` でない限り stderr に `プロファイル読込: ...` を表示する。
- **`--args-file` との関係（`--packed` 廃止）**: `--profile` は人間が管理・再利用する設定ファイルであり、`--args-file` は 7,800 文字超コマンド退避専用の転送機構として維持している。従来の `--packed` は廃止され（終了コード `2`）、特殊文字を含む引数も PowerShell 側の個別引数エンコードで安全かつ可読に生成される（長文入力は `convert --input -` を推奨）（[GUI マニュアル](GUI_MANUAL.md)）。
- 標準診断と照会出力は UTF-8。変換データは指定バイト列。PowerShell の版によってパイプやリダイレクトで再符号化されるため、ファイル指定または cmd で `JisDegradation.exe convert --input - --output - --input-encoding cp932 < in.txt > out.txt`。stdout は一旦 TEMP に保存して変換成功後に送る。シェルは実行前に出力を切り詰め得る。送信開始後の切断や Ctrl+C では既送信部分を取り消せない。

## 終了コード

|値|意味|
|---|---|
|0|成功、検証警告のみ（`validate-map --strict` 未指定時）、またはスキップ|
|1|代替・削除あり（`--warnings-as-success` で 0）、`scan --fail-on-changes` で変更・代替検出、または `validate-map --strict` で警告検出|
|2|引数・設定|
|3|マップ（`filter-map` で絞り込み後0件を含む）|
|4|入力・復号|
|5|縮退不能で中断|
|6|出力・保存|
|7|複数件の実行中に失敗あり|
|8|PDF・JSON サマリー・提案マップ CSV 等のレポート出力失敗|
|9|キャンセル|
|99|予期しないエラー|

事前エラーは検出時に終了。なお、入力・設定・マップ等のファイル未存在時はコマンド種別により終了コードが分かれます（`convert` / `scan` / `--rerun-failed` の入力未存在: `4`、`validate-map` / `filter-map` / `merge-map` / `diff-map` のマップ未存在: `3`、`--profile` 指定ファイル未存在: `2`、`profile validate` 対象未存在: `6`）。実行時は個別失敗を警告より優先し、PDF 失敗は 0/1 を 8 に変更する。ログ保存など外側の例外・キャンセルはその時点のエラーを返す。先に確定したファイルは戻さない。

## シェル補完（completion）

- `completion powershell|bash|zsh [--output FILE]` は `Arguments` 定義からサブコマンドとオプション候補の補完スクリプトを生成し、標準出力または `--output FILE` へ出力する（両 CLI 同一仕様）。
