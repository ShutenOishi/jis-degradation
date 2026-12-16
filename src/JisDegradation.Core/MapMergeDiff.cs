using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace JisDegradation.Core;

/// <summary>縮退マップ統合時のキー競合時の振る舞い。</summary>
public enum MapMergeConflictBehavior
{
    /// <summary>後から指定した上書きマップの値で上書きする。</summary>
    Override,

    /// <summary>異なる縮退先への競合が見つかった場合はエラーにする。</summary>
    Error
}

/// <summary>縮退マップ統合のオプション。</summary>
public sealed class MapMergeOptions
{
    /// <summary>競合時の振る舞い。既定は Override。</summary>
    public MapMergeConflictBehavior ConflictBehavior { get; set; } = MapMergeConflictBehavior.Override;

    /// <summary>出力 CSV の並び順。既定は Preserve（ベース順＋追加順）。</summary>
    public MapSortOrder SortOrder { get; set; } = MapSortOrder.Preserve;

    /// <summary>出力 CSV にヘッダー行を含めるか。既定は true。</summary>
    public bool IncludeHeader { get; set; } = true;

    /// <summary>統合後に自己参照 (a → a) を除外するか。既定は true。</summary>
    public bool ExcludeSelfReferences { get; set; } = true;

    /// <summary>統合後に非循環連鎖 (a → b, b → c ⇒ a → c) を解決するか。既定は true。</summary>
    public bool ResolveChains { get; set; } = true;

    /// <summary>自己参照除外時の警告・診断を抑止するか。既定は false。</summary>
    public bool SuppressExcludedSelfReferenceDiagnostics { get; set; }
}

/// <summary>マップ統合で検出された競合エントリ。</summary>
public sealed class MapMergeConflict
{
    /// <summary>縮退元トークン。</summary>
    public string Source { get; internal set; }

    /// <summary>既存の縮退先トークン。</summary>
    public string PreviousTarget { get; internal set; }

    /// <summary>上書きマップ側の縮退先トークン。</summary>
    public string NewTarget { get; internal set; }

    /// <summary>競合が発生した上書きマップの識別名。</summary>
    public string OverrideLabel { get; internal set; }
}

/// <summary>縮退マップ統合の結果。</summary>
public sealed class DegradationMapMergeResult
{
    /// <summary>検証済みベースマップ（エラー時は null）。</summary>
    public DegradationMap BaseMap { get; internal set; }

    /// <summary>統合後マップ（エラー時は null）。</summary>
    public DegradationMap MergedMap { get; internal set; }

    /// <summary>統合後の UTF-8 BOM 付き CSV バイト列（エラー時は null）。</summary>
    public byte[] OutputBytes { get; internal set; }

    /// <summary>ベースマップの有効エントリ数。</summary>
    public int BaseEntryCount { get; internal set; }

    /// <summary>適用した上書きマップ数。</summary>
    public int OverrideMapCount { get; internal set; }

    /// <summary>新規追加されたエントリ数。</summary>
    public int AddedCount { get; internal set; }

    /// <summary>異なる縮退先で上書きされたエントリ数。</summary>
    public int OverriddenCount { get; internal set; }

    /// <summary>同一縮退先で重複していたエントリ数。</summary>
    public int UnchangedOverlapCount { get; internal set; }

    /// <summary>統合後のエントリ数。</summary>
    public int ResultEntryCount { get; internal set; }

    /// <summary>検出された競合一覧。</summary>
    public IReadOnlyList<MapMergeConflict> Conflicts { get; internal set; } = Array.Empty<MapMergeConflict>();

    /// <summary>警告メッセージ。</summary>
    public List<string> Warnings { get; } = new List<string>();

    /// <summary>エラーメッセージ。</summary>
    public List<string> Errors { get; } = new List<string>();
}

/// <summary>縮退マップ差分の種別。</summary>
public enum MapDiffChangeKind
{
    /// <summary>新マップで追加された縮退元。</summary>
    Added,

    /// <summary>新マップで削除された縮退元。</summary>
    Removed,

    /// <summary>縮退先が変更された縮退元。</summary>
    Modified
}

/// <summary>縮退マップ差分の 1 エントリ。</summary>
public sealed class MapDiffEntry
{
    /// <summary>差分種別。</summary>
    public MapDiffChangeKind Kind { get; internal set; }

    /// <summary>縮退元トークン。</summary>
    public string Source { get; internal set; }

    /// <summary>旧マップの縮退先（追加時は null）。</summary>
    public string OldTarget { get; internal set; }

    /// <summary>新マップの縮退先（削除時は null）。</summary>
    public string NewTarget { get; internal set; }
}

/// <summary>縮退マップ比較の結果。</summary>
public sealed class DegradationMapDiffResult
{
    /// <summary>検証済み旧マップ（エラー時は null）。</summary>
    public DegradationMap OldMap { get; internal set; }

    /// <summary>検証済み新マップ（エラー時は null）。</summary>
    public DegradationMap NewMap { get; internal set; }

    /// <summary>追加件数。</summary>
    public int AddedCount { get; internal set; }

    /// <summary>削除件数。</summary>
    public int RemovedCount { get; internal set; }

    /// <summary>変更件数。</summary>
    public int ModifiedCount { get; internal set; }

    /// <summary>変更なし件数。</summary>
    public int UnchangedCount { get; internal set; }

    /// <summary>差分エントリ一覧。</summary>
    public IReadOnlyList<MapDiffEntry> Entries { get; internal set; } = Array.Empty<MapDiffEntry>();

    /// <summary>警告メッセージ。</summary>
    public List<string> Warnings { get; } = new List<string>();

    /// <summary>エラーメッセージ。</summary>
    public List<string> Errors { get; } = new List<string>();

    /// <summary>差分一覧を UTF-8 BOM 付き CSV としてストリームへ書き出す。</summary>
    public void WriteCsv(Stream stream, bool excelSafe = false)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        using var writer = new StreamWriter(stream, new UTF8Encoding(true), 4096, leaveOpen: true);
        writer.NewLine = "\r\n";
        writer.WriteLine("kind,source,source_codepoints,old_target,old_target_codepoints,new_target,new_target_codepoints");
        foreach (var entry in Entries)
        {
            string kind = entry.Kind switch
            {
                MapDiffChangeKind.Added => "added",
                MapDiffChangeKind.Removed => "removed",
                MapDiffChangeKind.Modified => "modified",
                _ => entry.Kind.ToString().ToLowerInvariant()
            };
            string srcCp = CharacterSetValidator.Points(entry.Source);
            string oldTgt = entry.OldTarget ?? "";
            string oldCp = entry.OldTarget != null ? CharacterSetValidator.Points(entry.OldTarget) : "";
            string newTgt = entry.NewTarget ?? "";
            string newCp = entry.NewTarget != null ? CharacterSetValidator.Points(entry.NewTarget) : "";
            writer.WriteLine(string.Join(",",
                CsvCell(kind, excelSafe),
                CsvCell(entry.Source, excelSafe),
                CsvCell(srcCp, excelSafe),
                CsvCell(oldTgt, excelSafe),
                CsvCell(oldCp, excelSafe),
                CsvCell(newTgt, excelSafe),
                CsvCell(newCp, excelSafe)));
        }
        writer.Flush();
    }

    private static string CsvCell(string value, bool excelSafe) => CsvFormatting.FormatCell(value, excelSafe);
}

/// <summary>上書きマップの入力データ。</summary>
public sealed class MapOverrideInput
{
    /// <summary>上書きマップ入力を作成する。</summary>
    public MapOverrideInput(byte[] bytes, bool hasHeader, string label = null)
    {
        Bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
        HasHeader = hasHeader;
        Label = label ?? "override";
    }

    /// <summary>CSV バイト列。</summary>
    public byte[] Bytes { get; }
    /// <summary>ヘッダー行の有無。</summary>
    public bool HasHeader { get; }
    /// <summary>識別用ラベル。</summary>
    public string Label { get; }
}

public sealed partial class DegradationMap
{
    /// <summary>ベースマップに 1 つ以上の上書きマップを統合し、検証済みの出力 CSV を生成する。</summary>
    public static DegradationMapMergeResult Merge(
        byte[] baseBytes,
        bool baseHasHeader,
        IReadOnlyList<MapOverrideInput> overrides,
        MapMergeOptions options = null,
        CancellationToken cancel = default)
    {
        if (baseBytes == null) throw new ArgumentNullException(nameof(baseBytes));
        if (overrides == null || overrides.Count == 0)
            throw new ArgumentException("上書きマップを1つ以上指定してください", nameof(overrides));
        options ??= new MapMergeOptions();

        var result = new DegradationMapMergeResult { OverrideMapCount = overrides.Count };
        var rawLoad = new MapLoadOptions { ExcludeSelfReferences = false, ResolveChains = false };

        var baseValidation = Validate(baseBytes, baseHasHeader, rawLoad);
        result.Warnings.AddRange(baseValidation.Warnings);
        if (baseValidation.Map == null)
        {
            foreach (string err in baseValidation.Errors) result.Errors.Add("ベースマップ: " + err);
            return result;
        }
        result.BaseMap = baseValidation.Map;
        result.BaseEntryCount = baseValidation.Map.OrderedEntries.Count;

        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var pair in baseValidation.Map.OrderedEntries)
        {
            cancel.ThrowIfCancellationRequested();
            merged[pair.Key] = pair.Value;
            order.Add(pair.Key);
        }

        var conflicts = new List<MapMergeConflict>();
        int added = 0;
        int overridden = 0;
        int unchanged = 0;

        for (int i = 0; i < overrides.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var ov = overrides[i];
            var ovValidation = Validate(ov.Bytes, ov.HasHeader, rawLoad);
            foreach (string w in ovValidation.Warnings)
                result.Warnings.Add(ov.Label + ": " + w);
            if (ovValidation.Map == null)
            {
                foreach (string err in ovValidation.Errors)
                    result.Errors.Add(ov.Label + ": " + err);
                return result;
            }

            foreach (var pair in ovValidation.Map.OrderedEntries)
            {
                cancel.ThrowIfCancellationRequested();
                if (!merged.TryGetValue(pair.Key, out string existing))
                {
                    merged[pair.Key] = pair.Value;
                    order.Add(pair.Key);
                    added++;
                }
                else if (string.Equals(existing, pair.Value, StringComparison.Ordinal))
                {
                    unchanged++;
                }
                else
                {
                    conflicts.Add(new MapMergeConflict
                    {
                        Source = pair.Key,
                        PreviousTarget = existing,
                        NewTarget = pair.Value,
                        OverrideLabel = ov.Label
                    });
                    if (options.ConflictBehavior == MapMergeConflictBehavior.Override)
                    {
                        merged[pair.Key] = pair.Value;
                        overridden++;
                    }
                }
            }
        }

        result.Conflicts = conflicts.AsReadOnly();
        result.AddedCount = added;
        result.OverriddenCount = overridden;
        result.UnchangedOverlapCount = unchanged;

        if (options.ConflictBehavior == MapMergeConflictBehavior.Error && conflicts.Count > 0)
        {
            foreach (var c in conflicts.Take(20))
            {
                result.Errors.Add(
                    $"競合 ({c.OverrideLabel}): {c.Source} ({CharacterSetValidator.Points(c.Source)}) " +
                    $"既存={c.PreviousTarget} / 上書き={c.NewTarget}");
            }
            if (conflicts.Count > 20)
                result.Errors.Add($"... 他 {conflicts.Count - 20} 件の競合");
            return result;
        }

        var rows = new List<KeyValuePair<string, string>>(order.Count);
        foreach (string key in order)
            rows.Add(new KeyValuePair<string, string>(key, merged[key]));

        if (options.SortOrder == MapSortOrder.Conversion)
            rows.Sort((a, b) => CompareConversionOrder(a.Key, b.Key));

        byte[] candidateBytes;
        using (var ms = new MemoryStream())
        {
            WriteCsvRows(ms, rows, options.IncludeHeader);
            candidateBytes = ms.ToArray();
        }
        cancel.ThrowIfCancellationRequested();

        var finalOptions = new MapLoadOptions
        {
            ExcludeSelfReferences = options.ExcludeSelfReferences,
            ResolveChains = options.ResolveChains,
            SuppressExcludedSelfReferenceDiagnostics = options.SuppressExcludedSelfReferenceDiagnostics
        };
        var revalidated = Validate(candidateBytes, options.IncludeHeader, finalOptions);
        foreach (string w in revalidated.Warnings)
            if (!result.Warnings.Contains(w)) result.Warnings.Add(w);
        if (revalidated.Map == null)
        {
            result.Errors.AddRange(revalidated.Errors);
            return result;
        }

        var finalRows = new List<KeyValuePair<string, string>>(revalidated.Map.OrderedEntries);
        if (options.SortOrder == MapSortOrder.Conversion)
            finalRows.Sort((a, b) => CompareConversionOrder(a.Key, b.Key));

        byte[] outputBytes;
        using (var ms = new MemoryStream())
        {
            WriteCsvRows(ms, finalRows, options.IncludeHeader);
            outputBytes = ms.ToArray();
        }
        cancel.ThrowIfCancellationRequested();

        if (!candidateBytes.SequenceEqual(outputBytes))
        {
            var finalValidation = Validate(outputBytes, options.IncludeHeader, finalOptions);
            foreach (string w in finalValidation.Warnings)
                if (!result.Warnings.Contains(w)) result.Warnings.Add(w);
            if (finalValidation.Map == null)
            {
                result.Errors.AddRange(finalValidation.Errors);
                return result;
            }
            revalidated = finalValidation;
        }

        result.OutputBytes = outputBytes;
        result.MergedMap = revalidated.Map;
        result.ResultEntryCount = revalidated.Map.OrderedEntries.Count;
        return result;
    }

    /// <summary>2つの縮退マップを比較し、追加・削除・変更エントリを返す。</summary>
    public static DegradationMapDiffResult Diff(
        byte[] oldBytes,
        bool oldHasHeader,
        byte[] newBytes,
        bool newHasHeader,
        MapLoadOptions loadOptions = null,
        CancellationToken cancel = default)
    {
        if (oldBytes == null) throw new ArgumentNullException(nameof(oldBytes));
        if (newBytes == null) throw new ArgumentNullException(nameof(newBytes));
        loadOptions ??= new MapLoadOptions();

        var result = new DegradationMapDiffResult();
        var oldValidation = Validate(oldBytes, oldHasHeader, loadOptions);
        foreach (string w in oldValidation.Warnings) result.Warnings.Add("旧マップ: " + w);
        if (oldValidation.Map == null)
        {
            foreach (string err in oldValidation.Errors) result.Errors.Add("旧マップ: " + err);
            return result;
        }

        var newValidation = Validate(newBytes, newHasHeader, loadOptions);
        foreach (string w in newValidation.Warnings) result.Warnings.Add("新マップ: " + w);
        if (newValidation.Map == null)
        {
            foreach (string err in newValidation.Errors) result.Errors.Add("新マップ: " + err);
            return result;
        }

        var oldMap = oldValidation.Map;
        var newMap = newValidation.Map;
        result.OldMap = oldMap;
        result.NewMap = newMap;

        var entries = new List<MapDiffEntry>();
        int removed = 0;
        int modified = 0;
        int unchanged = 0;
        int added = 0;

        foreach (var pair in oldMap.OrderedEntries)
        {
            cancel.ThrowIfCancellationRequested();
            if (!newMap.Entries.TryGetValue(pair.Key, out string newTarget))
            {
                removed++;
                entries.Add(new MapDiffEntry
                {
                    Kind = MapDiffChangeKind.Removed,
                    Source = pair.Key,
                    OldTarget = pair.Value,
                    NewTarget = null
                });
            }
            else if (!string.Equals(pair.Value, newTarget, StringComparison.Ordinal))
            {
                modified++;
                entries.Add(new MapDiffEntry
                {
                    Kind = MapDiffChangeKind.Modified,
                    Source = pair.Key,
                    OldTarget = pair.Value,
                    NewTarget = newTarget
                });
            }
            else
            {
                unchanged++;
            }
        }

        foreach (var pair in newMap.OrderedEntries)
        {
            cancel.ThrowIfCancellationRequested();
            if (!oldMap.Entries.ContainsKey(pair.Key))
            {
                added++;
                entries.Add(new MapDiffEntry
                {
                    Kind = MapDiffChangeKind.Added,
                    Source = pair.Key,
                    OldTarget = null,
                    NewTarget = pair.Value
                });
            }
        }

        result.AddedCount = added;
        result.RemovedCount = removed;
        result.ModifiedCount = modified;
        result.UnchangedCount = unchanged;
        result.Entries = entries.AsReadOnly();
        return result;
    }
}
