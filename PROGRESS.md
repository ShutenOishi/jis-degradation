# v0.1.0 開発記録

- 2026-12-14 JST 開始。gh 認証主体 ShutenOishi と同名リポジトリ不存在を確認し、新規 Public 作成。main。公式 10.0 release-metadata の最新 SDK 10.0.405 (runtime 10.0.16) を選定。
- 仕様 §28 に沿って文字集合表・日本語 PDF・GUI を並行実装。正式マップ未提供につき自作サンプルのみ。CP932 はランタイム差を避けるため固定往復表を利用する。Framework ホストはソース共有で依存 DLL 解決を不要にし、同期 CLI のため Console サブシステムを選択。
- 残作業は実装、検証、配布。Windows 結果は Actions で確認後に記録する。タグ・Release 未作成。
- SDK tarball の SHA-512 を公式メタデータと照合。Linux で Core 3 TFM のコンパイル成功（Windows 実行未確認）。元入力の最長一致、厳密デコード、BOM、1段階判定、位置と64ビット統計を実装。固定長の決定キャッシュと .NET 10 の Rune、ArrayPool、Span を使用。
- 全ソリューション Release クロスビルド成功。Linux で CLI の「髙﨑𠮷😀か゚」→「高崎吉〓か゚」、適用3・代替1・無変換1、CSV と PDF 生成を確認。GUI・両ホスト・ファイル計画・ログ・標準出力スプールを統合。Windows 検証開始。Release ジョブは検証後に追加。
