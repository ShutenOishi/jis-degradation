# ビルドと単体発行

Windows x64（CI は windows-2025）、.NET Framework 4.8 Developer Pack、PowerShell 7 と Windows PowerShell 5.1、64 ビット Python 3.11 以降を使う。global.json は SDK 10.0.405 を rollForward 無効で固定する。[10.0 の公開メタデータ](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json) の SDK とランタイム 10.0.16 を基準にした。復元には NuGet 接続が必要。リポジトリ直下の新規チェックアウトで各コマンドの終了値 0 を確認して進む。

```powershell
$env:PYTHONUTF8 = 1
dotnet --version
python tools/CharacterSetGenerator/generate.py --check
dotnet restore
dotnet build -c Release --no-restore -warnaserror
dotnet test tests -c Release --no-build --logger "trx;LogFilePrefix=tests" --collect:"XPlat Code Coverage" --results-directory artifacts
dotnet publish src/JisDegradation.Cli -c Release -f net10.0 -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=false -o stage/cli
./scripts/stage.ps1
python scripts/smoke.py
pwsh -File scripts/gui-test.ps1 -App dist/JisDegradation.exe -Cli dist/JisDegradation.Cli.exe
python scripts/package.py
```

出力は dist。stage、dist の再利用は既存出力を壊さないため失敗する場合がある。既存ファイルを退避し、新しい作業場所で行う。Linux は Core 等の補助試験に使用できる。Windows GUI や net48 の検証には Windows が必要。

## 発行方式の選択

- App は net48 x64。共通ソースと埋込資源を直接コンパイルし、外部のアプリ DLL、独自 AssemblyResolve、バインディングリダイレクト、付属 config は不要。Forms と kernel32 は Windows 側。CLI 同期実行を維持するため OutputType は Exe。
- Cli は net10.0 の [自己完結発行](https://learn.microsoft.com/ja-jp/dotnet/core/deploying/)。Optimize、TieredCompilation、[PublishTrimmed](https://learn.microsoft.com/ja-jp/dotnet/core/deploying/trimming/trim-self-contained)（`JisDegradation.Cli.csproj` 内で指定）、IncludeNativeLibrariesForSelfExtract を有効、DebugType は embedded。TieredPGO、ReadyToRun、単一ファイル圧縮、Native AOT は無効。初回比較で動的 PGO 無効は起動と縮退多発に有利で、[ReadyToRun](https://learn.microsoft.com/ja-jp/dotnet/core/deploying/ready-to-run) は容量が増え、単一ファイル圧縮は起動負荷が増えた。[条件と実測](BENCHMARKS.md) および [サイズ削減・高速化設計](SIZE_AND_SPEED_DESIGN.md) を参照。文字集合バイナリ（`jis.bin` / `cp932.bin` / `ucd.bin`）および PDF 用フォント（`Report.ttf`）はビルド時に `src/CompressResources.targets` で決定的 Deflate 圧縮して埋め込む。
- [単一ファイル](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/) のネイティブ展開は Windows では通常 %TEMP% 配下の .net。DOTNET_BUNDLE_EXTRACT_BASE_DIR でユーザー専用の書込・実行可能な場所を指定できる。異なる権限の利用者が書き込める場所は禁止。展開後のファイルが残る場合がある。
- [netstandard2.0](https://learn.microsoft.com/ja-jp/dotnet/standard/net-standard) は互換 API 用のライブラリ。動作試験では net10.0 のコンシューマーにその DLL を明示して読み込む。ホスト同梱版と共通の API・テストを使う。
