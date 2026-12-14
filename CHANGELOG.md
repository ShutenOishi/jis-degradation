# 変更履歴

## Unreleased

- `filter-map` サブコマンド、Core API（`CharacterData.CanDecode932` / `CanReachFrom`、`DegradationMap.Filter` / `WriteCsv`）、および GUI マップタブ・CLI コマンド生成への統合を追加。UTF-8 用縮退マップ CSV から SJIS（Windows-31J / CP932）入力時に到達可能な縮退元（9,402 スカラー）だけを抽出したマップ CSV と除去レポート CSV を生成可能。

## 0.1.0

初回公開。JIS X 0208 / JIS X 0213 / Unicode の判定、Windows-31J・UTF-8 相互変換、外部 CSV の検証と一段階縮退を提供。内蔵表はサンプル第1版。

- Windows Forms と互換 CLI、自己完結型の .NET 10 CLI、3ターゲットの Core、2ターゲットの Reporting を収録。
- 一括処理、事前計画、バックアップ、診断ログ、日本語 PDF、シェル別コマンド生成、16種類の文字集合一覧を追加。
- [制約](docs/KNOWN_LIMITATIONS.md) と [計測条件](docs/BENCHMARKS.md) を参照。
