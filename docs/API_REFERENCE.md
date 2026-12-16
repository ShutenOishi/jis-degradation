# C# への組み込み

SDK ZIP の lib から対象 TFM の JisDegradation.Core.dll を参照し、同名 XML を隣に置く。net48、netstandard2.0、net10.0 とも Core は対応するプラットフォームの標準ライブラリのみで使える。PDF は net48 / net10.0 の同じ版の JisDegradation.Reporting.dll と Core を参照する。[生成例](PDF.md) も参照。

```csharp
using JisDegradation.Core;

var map = DegradationMap.Builtin; // または DegradationMap.LoadCsv("mapping.csv", true)
var engine = new DegradationEngine(map);
var options = new DegradationOptions {
    TargetCharacterSet = CharacterSet.JisX0213,
    OutputEncoding = TextEncoding.Utf8Bom,
    UnmappableAction = UnmappableCharacterAction.Replace,
    ReplacementCharacter = "〓"
};
var result = engine.Convert("髙﨑𠮷😀", options);
System.Console.WriteLine(result.OutputText); // 高﨑吉〓
System.Console.WriteLine(result.Statistics.Mapped); // 2
```

## 利用例の実行

SDK ZIP を展開したルートで、.NET 10 SDK と Framework 4.8 開発環境を用意する。リポジトリから直接実行する場合はまず配布用 lib を用意する。NuGet を使う場合は別途取得した nupkg をローカルソースに置く。

```powershell
dotnet run --project samples/Consumer -c Release -f net48
dotnet run --project samples/Consumer -c Release -f net10.0
dotnet run --project samples/Consumer -c Release -f net10.0 -p:LibraryTarget=netstandard2.0
dotnet run --project samples/Consumer -c Release -f net10.0 -p:UsePackage=true -p:RestoreSources=C:\local-feed
```

## API の選択

- `DegradationMap.Validate(bytes, hasHeader, MapLoadOptions)`（`MapLoadOptions` 省略時は `ExcludeSelfReferences = true`, `ResolveChains = true`, `SuppressExcludedSelfReferenceDiagnostics = false`）の `Errors`、`Warnings`、`Diagnostics`（`MapDiagnostic` / `MapDiagnosticKind`）、`ExcludedSelfReferenceCount`、`ResolvedChainCount` を確認する。`ExcludeSelfReferences = true` かつ `SuppressExcludedSelfReferenceDiagnostics = true` を指定すると、除外された自己参照行に対する `SelfReference` および `TargetOutsideJis0213` の警告・診断を抑止しつつ `ExcludedSelfReferenceCount` は維持する。`WriteDiagnosticsCsv` で構造化診断一覧を UTF-8 BOM 付き CSV として出力でき、`FormatDiagnosticSummary` で件数サマリーを得られる。エラー時（連鎖解決有効時の循環・循環合流を含む）は `Map` が null。`LoadCsv`（`MapLoadOptions` 対応）は無効時に `InvalidDataException`。縮退元・縮退先ともに 1〜8 Unicode スカラー（`CharacterSetValidator.MaxSourceScalars` / `MaxTargetScalars`）および空白同士の縮退（`CharacterSetValidator.IsMapWhitespace` / `CountScalars` / `IsMapSource` / `IsMapTarget`）に対応し、`Builtin` は遅延検証され、`Entries`、`OrderedEntries`、`ChainPaths`、`ExcludedSelfReferenceCount`、`ResolvedChainCount`、`MaxSourceScalars`、`Version`、`Sha256` を参照できる。`DegradationMap.CompareConversionOrder` で変換優先順（スカラー数降順 → Unicode スカラー昇順）を比較できる。
- `DegradationMap.Filter(bytes, hasHeader, new MapFilterOptions { SourceRange = MapTokenRange.Cp932, TargetRange = MapTokenRange.JisX0208, IncludeCommonInSource = false, IncludeCommonInTarget = false, SortOrder = MapSortOrder.Conversion, IncludeHeader = true })`（v0.1.1 互換の `InputEncoding` 指定もそのまま有効、`TargetRange` 既定値は `MapTokenRange.Unicode`、`SortOrder` 既定値は `MapSortOrder.Preserve`、`SuppressExcludedSelfReferenceDiagnostics` にも対応）で指定の縮退元・縮退先範囲に収まるエントリだけを抽出・並べ替えた `DegradationMapFilterResult`（FilteredMap、OutputBytes、KeptCount、RemovedCount、RemovedBySourceCount、RemovedByTargetCount、RemovedByBothCount、RemovedEntries（各要素の `Side` は `MapFilterRemovalSide`、`SourceLine` 昇順）、`WriteRemovedReportCsv`）を取得できる。`CharacterData.MatchesSourceRange` / `MatchesTargetRange`（2 引数・3 引数オーバーロード）で単一・複数スカラー列の範囲所属も直接判定できる。`DegradationMap.WriteCsv` で UTF-8 BOM 付き CRLF CSV を書き出せる。マップとエンジンは共有可能。オプション、統計、ストリーム、ログ、Report は実行ごとに分ける。
- `DegradationMap.Merge(baseBytes, baseHasHeader, overrides, MapMergeOptions)` でベースマップに複数の `MapOverrideInput` を統合した `DegradationMapMergeResult`（`MergedMap`、`OutputBytes`、`AddedCount`、`OverriddenCount`、`Conflicts`）を取得でき、`DegradationMap.Diff(oldBytes, oldHasHeader, newBytes, newHasHeader, MapLoadOptions)` で 2 つのマップの差分 `DegradationMapDiffResult`（`AddedCount`、`RemovedCount`、`ModifiedCount`、`Entries`、`WriteCsv`）を取得できる。
- `CharacterData.Contains` は厳密な所属、Common は共通許容、Composite は規格複合、Decode932 と Encode932 は非対応で -1、`CanDecode932` と `CanReachFrom` は入力符号化からの復号到達可能性を返す。`Inspect`（1 トークン）および `InspectSequence`（1〜8 スカラー列）で説明、`Export` / `ExportAll` で一覧出力。`CharacterSetValidator.CanOutput` は単一トークン、`CanOutputCandidate` は 1〜8 スカラー候補列についてマップを適用せず出力可否を返す。
- `Convert(string, ...)` は本文のみを返し、符号化可能性も検査する。WriteText は指定形式でストリームへ書く。Convert のストリーム版は入力符号化を明示する。ConvertAsync はスレッドプール上で同じ処理を実行する。progress は入力バイト数、detail は同期通知で位置と最終処理を受け取る。キャンセルは CancellationToken。呼び出し側でストリームを閉じ、失敗時は部分出力を破棄する。
- `BatchPlanner.Plan` は事前検査後に FileConversion の一覧を返す。外部マップ・診断の予約は Reserved に指定。Execute は1入力単位で確定し、dryRun ではファイルを作らない。AtomicFile は Commit 前に Dispose すると一時出力を破棄する。ConversionLog は Detail の後に Summary を記録し Dispose してから出力を確定する。
- `JisDegradation.CommandLine.ConversionProfile`（`CurrentVersion = 2`、`DefaultFileName = "JisDegradation.profile.json"`）は GUI / CLI 共通の設定ファイルモデルで、`FindDefaultProfilePath`、`LoadFile`、`Parse(json, baseProfile, baseDirectory)`、`ToJson(compact)`、`DescribeChanges`、`FormatGroupedChanges`、`Validate` を提供する。`Runner.Run` の省略可能引数 `baseDirectory` で既定プロファイル探索ディレクトリを差し替えられる（未指定時は `AppContext.BaseDirectory`）。
- 事前の引数異常は ArgumentException、変換異常は ConversionException の Code と Position、キャンセルは OperationCanceledException。通常の IOException、UnauthorizedAccessException も扱う。失敗時に調査するには新しい DegradationStatistics を渡しておく。[位置と統計](REPORT_FORMAT.md) は成功と未確定を分けて解釈する。

## ライセンス境界

- `JisDegradation.Core` のコード本体は MIT License ですが、同梱される内蔵 MJ 縮退マップデータ（`builtin.csv.deflate`）は独立行政法人情報処理推進機構（IPA）・文字情報技術促進協議会の原著作物に基づく別著作物（CC BY-SA 2.1 JP）です。再配布時は `THIRD-PARTY-NOTICES.md` / `licenses/CC-BY-SA-2.1-JP.txt` の通知を保持してください（マップデータ自体を改変して再配布する場合のみ CC BY-SA 2.1 JP の継承条項が適用されます）。
