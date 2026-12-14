# 動作要件と受け入れ条件

|利用形態|必要な環境|
|---|---|
|GUI / 互換 CLI|Windows x64、.NET Framework 4.8 または互換更新版。GUI には対話デスクトップ|
|自己完結 CLI|.NET 10 Native AOT がサポートする Windows x64。追加の .NET インストールおよび展開用一時領域不要|
|Core|net48 / netstandard2.0 / net10.0 対応のホスト。Reporting は net48 / net10.0 のみ|
|開発|[ビルド手順](BUILD.md) の SDK、Windows 開発環境、Python|

対応 Windows の範囲は [Microsoft の OS 要件](https://learn.microsoft.com/en-us/dotnet/core/install/windows) と使用ランタイムのサポート範囲を確認する。CI は Windows Server 2025 x64。実行時にはネット接続・管理者権限・フォントの追加インストールは要求しない。入出力、一時ファイル、バックアップ、ログ、PDF の空き容量と権限を用意する。

受け入れ条件は元データ保護、文字集合表と変換の一致、両ホストの出力・統計・終了コードの一致、単独 EXE、SDK 利用と再配布条件の検証。Windows 以外は配布対象外。[自動検証と手動確認](TESTING.md) を区別する。
