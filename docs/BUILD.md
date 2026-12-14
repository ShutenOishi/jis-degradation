# ビルドと単体発行

Windows x64（CI は windows-2025）、.NET Framework 4.8 Developer Pack、Native AOT 用の MSVC C++ ツールチェーン（Visual Studio Build Tools の C++ によるデスクトップ開発ワークロード。`windows-2025` ランナーに同梱）、PowerShell 7 と Windows PowerShell 5.1、64 ビット Python 3.11 以降を使う。global.json は SDK 10.0.405 を rollForward 無効で固定する。[10.0 の公開メタデータ](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json) の SDK とランタイム 10.0.16 を基準にした。復元には NuGet 接続が必要。リポジトリ直下の新規チェックアウトで各コマンドの終了値 0 を確認して進む。

```powershell
$env:PYTHONUTF8 = 1
dotnet --version
python tools/CharacterSetGenerator/generate.py --check
dotnet restore
dotnet build -c Release --no-restore -warnaserror
dotnet test tests -c Release --no-build --logger "trx;LogFilePrefix=tests" --collect:"XPlat Code Coverage" --results-directory artifacts
dotnet publish src/JisDegradation.Cli -c Release -f net10.0 -r win-x64 -warnaserror -o stage/cli
./scripts/stage.ps1
python scripts/smoke.py
pwsh -File scripts/gui-test.ps1 -App dist/JisDegradation.exe -Cli dist/JisDegradation.Cli.exe
python scripts/package.py
```

出力は dist。stage、dist の再利用は既存出力を壊さないため失敗する場合がある。既存ファイルを退避し、新しい作業場所で行う。Linux は Core 等の補助試験に使用できる。Windows GUI や net48 の検証には Windows が必要。

## 発行方式の選択

- App は net48 x64。共通ソースと埋込資源を直接コンパイルし、外部のアプリ DLL、独自 AssemblyResolve、バインディングリダイレクト、付属 config は不要。Forms と kernel32 は Windows 側。CLI 同期実行を維持するため OutputType は Exe。
- Cli は net10.0 の [Native AOT 発行](https://learn.microsoft.com/ja-jp/dotnet/core/deploying/native-aot/)（`JisDegradation.Cli.csproj` 内で `PublishAot=true`・`StripSymbols=true` を指定）。ランタイム導入不要の単一ネイティブ EXE として生成され、従来の単一ファイル展開（`%TEMP%\.net` への展開）は発生しない。[条件と実測](BENCHMARKS.md)、[サイズ削減・高速化設計](SIZE_AND_SPEED_DESIGN.md)、[さらなる高速化設計](SPEED2_DESIGN.md) を参照。文字集合バイナリ（`jis.bin` / `cp932.bin` / `ucd.bin`）および PDF 用フォント（`Report.ttf`）はビルド時に `src/CompressResources.targets` で決定的 Deflate 圧縮して埋め込む。
- [netstandard2.0](https://learn.microsoft.com/ja-jp/dotnet/standard/net-standard) は互換 API 用のライブラリ。動作試験では net10.0 のコンシューマーにその DLL を明示して読み込む。ホスト同梱版と共通の API・テストを使う。
