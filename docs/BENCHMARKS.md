# Windows x64 の計測手順

Windows で SDK と .NET Framework 4.8、64 ビット CPython 3.11 以降を用意し、リポジトリ直下で `python benchmarks/measure.py`。Actions の Windows benchmark も同じ手順。空きディスクは一時領域に 4 GB 以上を推奨。

- 同一マシンでビルドした Release 版を順序をずらしながら各3回実行。各 EXE で先に version を一度実行する。startup は version の新規プロセス起動から終了まで。初回展開時間は含めない。他はプロセス生成、入出力、確定を含む経過時間。OS のキャッシュは消去しない。
- 読み書きは 64 KiB、逐次処理。全て内蔵サンプル、JIS X 0213、置換。ascii は約1 MiB。none、summary、details は同じ約1 MiB の日本語・複合・補助平面混在でログなし、CSV 集計、CSV 全明細。batch は混在8ファイル。cp932 は Windows-31J 約100 MiB。mapped は縮退多発約100 MiB。large は混在約1 GiB。cp932 以外は UTF-8 BOM なし。合成行を切り捨てず繰り返す。
- framework は .NET Framework、default は .NET 10 で階層型コンパイルと動的 PGO 有効、ReadyToRun なし、単一ファイル圧縮なし。no-pgo と no-tier はそれぞれ PGO または階層型コンパイルを無効にする環境変数を指定。r2r と compressed はそれぞれ ReadyToRun または圧縮を有効にして再発行。
- `artifacts/bench/measurements.json` に環境、SDK、版、入力・マップ・EXE・出力の SHA-256、終了コード、標準エラーの統計、実測値を記録。CSV は日時・ランタイム・経過時間以外を比較。出力や統計が各ケースで一致しなければ異常終了。
- `median.csv` は各時間の中央値と実入力バイト数から求めた MB/s（10進）、各試行のピークワーキングセットの中央値（MiB）。約5 ms 間隔で Windows の PeakWorkingSetSize を採取するため、終了直前の増加を取りこぼす可能性あり。GC 回数・割当量はホスト外から共通の方法では取得せず、未計測。
