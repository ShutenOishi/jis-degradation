# v0.1.0 開発記録

- 2026-12-14 JST 開始。gh 認証主体 ShutenOishi と同名リポジトリ不存在を確認し、新規 Public 作成。main。公式 10.0 release-metadata の最新 SDK 10.0.405 (runtime 10.0.16) を選定。
- 仕様 §28 に沿って文字集合表・日本語 PDF・GUI を並行実装。正式マップ未提供につき自作サンプルのみ。CP932 はランタイム差を避けるため固定往復表を利用する。Framework ホストはソース共有で依存 DLL 解決を不要にし、同期 CLI のため Console サブシステムを選択。
- 残作業は実装、検証、配布。Windows 結果は Actions で確認後に記録する。タグ・Release 未作成。
- SDK tarball の SHA-512 を公式メタデータと照合。Linux で Core 3 TFM のコンパイル成功（Windows 実行未確認）。元入力の最長一致、厳密デコード、BOM、1段階判定、位置と64ビット統計を実装。固定長の決定キャッシュと .NET 10 の Rune、ArrayPool、Span を使用。
- 全ソリューション Release クロスビルド成功。Linux で CLI の「髙﨑𠮷😀か゚」→「高崎吉〓か゚」、適用3・代替1・無変換1、CSV と PDF 生成を確認。GUI・両ホスト・ファイル計画・ログ・標準出力スプールを統合。Windows 検証開始。Release ジョブは検証後に追加。
- 00:27 JST 再開。main 806d423 の Windows Run [49127654856](https://github.com/ShutenOishi/jis-degradation/actions/runs/49127654856) 成功。取得した TRX で net48, net10.0 各16件成功を確認。Forms / Windows シェル検査も成功。SDK 10.0.405 と runtime 10.0.16 を公式 metadata と再照合。Gitleaks 8.30.1 で開始時点の8コミットに検出なし。
- §21 用に Windows 上で両ホストと発行設定を比較する手動ジョブを追加。配布前検証、実測結果、タグ公開は未完了。
- Core の安全性、厳密なスカラー検査、GUI から生成した引数と実行結果の比較、破断パイプ処理、回帰テストを追加。Linux Release ビルド警告0。net10.0 CLI で合成データから6ページ PDF を生成し scripts/test-pdf.py を通過。全16一覧を生成し、独立検査で全1,112,064スカラーと JIS・CP932 符号位置の照合成功。
- 配布物組立・検証、実 EXE の単独起動・全コマンド・全一覧比較、SDK 利用例、履歴検査を CI に追加。ランタイムの通知は 10.0.16 配布パック原本を収録。Windows での新検査結果は次の Run で確認する。
- 初回比較 Run 49128041706 成功。1 GiB は Framework 102.50 MB/s、.NET 10 初期設定 95.11 MB/s。動的 PGO 無効時の起動・縮退多発の改善を踏まえ無効化し、バッファ補充と日本語3バイト経路を調整。再測定予定。Linux でローカル NuGet、net10.0 DLL・netstandard2.0 DLL のサンプルを実行。
- Run 49128554248 は Linux 成功、Windows は単独 GUI の検査で WaitForInputIdle が Console サブシステムを拒否。ウィンドウハンドル・タイトル・正常終了を確認する方式に変更し再試行。
- [Windows・Linux Run 49128802135](https://github.com/ShutenOishi/jis-degradation/actions/runs/49128802135) e551534 成功。Windows net48 / net10.0 と Linux net10.0 各116件合格。Windows の実ウィンドウ、両単独 EXE、3 シェル、全一覧、バイト・統計比較、PDF、SDK 5構成の実行を確認。distribution を取得し全11点と ZIP・NuGet の内容、SHA-256 を scripts/package.py で再検査。カバレッジは Windows net48 行91.55%・分岐85.65%、net10.0 行91.64%・分岐85.78%。GUI 手動・未導入 PC は未確認。
- §27 の手順書、制約、変更履歴、Release Notes、配布物の再ダウンロード検査を追加。v* の push に限り全検証後に新規ドラフトを作成し、添付の照合後に公開する。既存タグ・Release の変更と NuGet.org への公開は行わない。
- [再測定 49128821310](https://github.com/ShutenOishi/jis-degradation/actions/runs/49128821310) 成功。e551534（製品コード）の合成9ケースで結果一致。Framework / .NET 10 の順で起動93.9 / 120.9 ms、約1 GiB 106.32 / 106.05 MB/s、縮退多発74.15 / 80.53 MB/s、CP932 77.77 / 56.90 MB/s。初回とはホスト CPU が異なる。実測詳細は docs/BENCHMARKS.md。
