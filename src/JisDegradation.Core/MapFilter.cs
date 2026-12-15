using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace JisDegradation.Core;

/// <summary>縮退マップ絞り込みで指定するトークン範囲。</summary>
public enum MapTokenRange
{
    /// <summary>すべての有効トークン（1,112,064 スカラー + 複合文字 25 件）。</summary>
    Unicode,

    /// <summary>JIS X 0213:2004 厳密所属（11,233 トークン）。</summary>
    JisX0213,

    /// <summary>JIS X 0208:1997 厳密所属（6,879 トークン）。</summary>
    JisX0208,

    /// <summary>Windows-31J (CP932) 対応スカラー（9,402 スカラー）。</summary>
    Cp932
}

/// <summary>絞り込み後の出力 CSV の並び順。</summary>
public enum MapSortOrder
{
    /// <summary>元マップ CSV の先出順を維持する。</summary>
    Preserve,

    /// <summary>変換優先順（Unicode スカラー数降順 → Unicode スカラー列の辞書式昇順）に並べ替える。</summary>
    Conversion
}

/// <summary>絞り込みにより除去された要因の区分。</summary>
public enum MapFilterRemovalSide
{
    /// <summary>縮退元（入力側）のみ範囲外。</summary>
    Source,

    /// <summary>縮退先（出力側）のみ範囲外。</summary>
    Target,

    /// <summary>縮退元・縮退先ともに範囲外。</summary>
    Both
}

/// <summary>縮退マップの絞り込み条件。</summary>
public sealed class MapFilterOptions
{
    /// <summary>想定する入力ファイルの符号化（SourceRange 未指定時の互換フォールバック）。</summary>
    public TextEncoding InputEncoding { get; set; } = TextEncoding.Cp932;

    /// <summary>縮退元（入力側）の許容範囲。null の場合は InputEncoding から決定する。</summary>
    public MapTokenRange? SourceRange { get; set; }

    /// <summary>縮退先（出力側）の許容範囲。既定は Unicode（縮退先の追加制限なし）。</summary>
    public MapTokenRange TargetRange { get; set; } = MapTokenRange.Unicode;

    /// <summary>縮退元範囲が JIS 系（jis0208 / jis0213）の場合に共通許容文字（161 文字）を含めるか。</summary>
    public bool IncludeCommonInSource { get; set; }

    /// <summary>縮退先範囲が JIS 系（jis0208 / jis0213）の場合に共通許容文字（161 文字）を含めるか。</summary>
    public bool IncludeCommonInTarget { get; set; }

    /// <summary>出力 CSV の並び順。既定は元順序維持（Preserve）。</summary>
    public MapSortOrder SortOrder { get; set; } = MapSortOrder.Preserve;

    /// <summary>出力 CSV にヘッダー行を含めるか。</summary>
    public bool IncludeHeader { get; set; } = true;

    /// <summary>自己参照 (a → a) を除外するか。既定は true。</summary>
    public bool ExcludeSelfReferences { get; set; } = true;

    /// <summary>非循環連鎖 (a → b, b → c ⇒ a → c) を静的平坦化するか。既定は true。</summary>
    public bool ResolveChains { get; set; } = true;

    /// <summary>自己参照除外時に、除外された自己参照行の警告・診断を抑止するか。既定は false。</summary>
    public bool SuppressExcludedSelfReferenceDiagnostics { get; set; }

    /// <summary>実際に適用される縮退元範囲。</summary>
    public MapTokenRange EffectiveSourceRange =>
        SourceRange ?? (InputEncoding == TextEncoding.Cp932 ? MapTokenRange.Cp932 : MapTokenRange.Unicode);
}

/// <summary>絞り込みにより除去された 1 エントリ。</summary>
public sealed class RemovedMapEntry
{
    /// <summary>元 CSV での 1 起点行番号（先出位置）。</summary>
    public int SourceLine { get; internal set; }

    /// <summary>縮退元トークン。</summary>
    public string Source { get; internal set; }

    /// <summary>縮退先トークン。</summary>
    public string Target { get; internal set; }

    /// <summary>除去理由。</summary>
    public string Reason { get; internal set; }

    /// <summary>除去要因の区分（縮退元のみ／縮退先のみ／両方）。</summary>
    public MapFilterRemovalSide Side { get; internal set; }
}

/// <summary>縮退マップ絞り込みの結果と統計。</summary>
public sealed class DegradationMapFilterResult
{
    /// <summary>検証済み元マップ（入力エラー時は null）。</summary>
    public DegradationMap SourceMap { get; internal set; }

    /// <summary>絞り込み後マップ（入力エラーまたは残存 0 件時は null）。</summary>
    public DegradationMap FilteredMap { get; internal set; }

    /// <summary>絞り込み後の UTF-8 BOM 付き CSV バイト列（エラーまたは 0 件時は null）。</summary>
    public byte[] OutputBytes { get; internal set; }

    /// <summary>入力マップの有効エントリ数（同一重複集約後）。</summary>
    public int SourceEntryCount { get; internal set; }

    /// <summary>同一重複により集約された行数。</summary>
    public int DuplicateCount { get; internal set; }

    /// <summary>残存エントリ数。</summary>
    public int KeptCount { get; internal set; }

    /// <summary>除去されたエントリ数。</summary>
    public int RemovedCount { get; internal set; }

    /// <summary>縮退元（入力側）のみ範囲外として除去されたエントリ数。</summary>
    public int RemovedBySourceCount { get; internal set; }

    /// <summary>縮退先（出力側）のみ範囲外として除去されたエントリ数。</summary>
    public int RemovedByTargetCount { get; internal set; }

    /// <summary>縮退元・縮退先ともに範囲外として除去されたエントリ数。</summary>
    public int RemovedByBothCount { get; internal set; }

    /// <summary>除去されたエントリ一覧（元順序）。</summary>
    public IReadOnlyList<RemovedMapEntry> RemovedEntries { get; internal set; } = Array.Empty<RemovedMapEntry>();

    /// <summary>検証エラーおよび空結果エラー。</summary>
    public List<string> Errors { get; } = new List<string>();

    /// <summary>入力マップの検証警告。</summary>
    public List<string> Warnings { get; } = new List<string>();

    /// <summary>入力マップの構造化診断一覧。</summary>
    public List<MapDiagnostic> Diagnostics { get; } = new List<MapDiagnostic>();

    /// <summary>除外された自己参照の件数。</summary>
    public int ExcludedSelfReferenceCount { get; internal set; }

    /// <summary>静的平坦化された非循環連鎖の件数。</summary>
    public int ResolvedChainCount { get; internal set; }

    /// <summary>除去されたエントリ一覧を UTF-8 BOM 付き CRLF CSV として書き出す。ストリームは閉じない。</summary>
    public void WriteRemovedReportCsv(Stream output, bool excelSafe = false)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        using var writer = new StreamWriter(output, new UTF8Encoding(true, true), 65536, true);
        writer.NewLine = "\r\n";
        writer.WriteLine("SourceLine,Source,SourceCode,Target,TargetCode,Reason,Side");
        foreach (var entry in RemovedEntries)
        {
            writer.WriteLine(string.Join(",",
                entry.SourceLine.ToString(CultureInfo.InvariantCulture),
                FormatReportCell(entry.Source, excelSafe),
                FormatReportCell(CharacterSetValidator.Points(entry.Source), excelSafe),
                FormatReportCell(entry.Target, excelSafe),
                FormatReportCell(CharacterSetValidator.Points(entry.Target), excelSafe),
                FormatReportCell(entry.Reason, excelSafe),
                SideName(entry.Side)));
        }
    }

    private static string SideName(MapFilterRemovalSide side) => side switch
    {
        MapFilterRemovalSide.Source => "source",
        MapFilterRemovalSide.Target => "target",
        MapFilterRemovalSide.Both => "both",
        _ => "source"
    };

    private static string FormatReportCell(string value, bool excelSafe)
    {
        string s = value ?? "";
        if (excelSafe && s.Length > 0 && ("=+-@\r\n\t＝＋－＠".IndexOf(s[0]) >= 0 || char.IsWhiteSpace(s[0])))
            s = "'" + s;
        return DegradationMap.EscapeCsvField(s);
    }
}

public sealed partial class DegradationMap
{
    /// <summary>縮退マップ CSV を検証し、指定の縮退元・縮退先範囲（または入力符号化）に収まるエントリだけに絞り込む。</summary>
    public static DegradationMapFilterResult Filter(
        byte[] data, bool hasHeader, MapFilterOptions options, CancellationToken cancel = default)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (options == null) throw new ArgumentNullException(nameof(options));
        if (options.SourceRange.HasValue)
        {
            if (!Enum.IsDefined(typeof(MapTokenRange), options.SourceRange.Value))
                throw new ArgumentOutOfRangeException(nameof(options), "縮退元範囲が不正です");
        }
        else if (!Enum.IsDefined(typeof(TextEncoding), options.InputEncoding))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "入力符号化が不正です");
        }
        if (!Enum.IsDefined(typeof(MapTokenRange), options.TargetRange))
            throw new ArgumentOutOfRangeException(nameof(options), "縮退先範囲が不正です");
        if (!Enum.IsDefined(typeof(MapSortOrder), options.SortOrder))
            throw new ArgumentOutOfRangeException(nameof(options), "並び順が不正です");
        cancel.ThrowIfCancellationRequested();

        var sourceRange = options.EffectiveSourceRange;
        var targetRange = options.TargetRange;

        var result = new DegradationMapFilterResult();
        var loadOptions = new MapLoadOptions
        {
            ExcludeSelfReferences = options.ExcludeSelfReferences,
            ResolveChains = options.ResolveChains,
            SuppressExcludedSelfReferenceDiagnostics = options.SuppressExcludedSelfReferenceDiagnostics
        };
        var validated = Validate(data, hasHeader, loadOptions);
        result.Warnings.AddRange(validated.Warnings);
        result.Errors.AddRange(validated.Errors);
        result.Diagnostics.AddRange(validated.Diagnostics);
        result.ExcludedSelfReferenceCount = validated.ExcludedSelfReferenceCount;
        result.ResolvedChainCount = validated.ResolvedChainCount;
        if (validated.Map == null) return result;

        var source = validated.Map;
        result.SourceMap = source;
        result.SourceEntryCount = source.OrderedEntries.Count;
        result.DuplicateCount = source.DuplicateCount;

        var kept = new List<KeyValuePair<string, string>>(source.OrderedEntries.Count);
        var removed = new List<RemovedMapEntry>();
        int bySource = 0, byTarget = 0, byBoth = 0;
        foreach (var pair in source.OrderedEntries)
        {
            cancel.ThrowIfCancellationRequested();
            bool sourceOk = CharacterData.MatchesSourceRange(sourceRange, pair.Key, options.IncludeCommonInSource);
            bool targetOk = CharacterData.MatchesTargetRange(targetRange, pair.Value, options.IncludeCommonInTarget);
            if (sourceOk && targetOk)
            {
                kept.Add(pair);
            }
            else
            {
                MapFilterRemovalSide side;
                string reason;
                if (!sourceOk && !targetOk)
                {
                    side = MapFilterRemovalSide.Both;
                    byBoth++;
                    reason = "縮退元・縮退先ともに範囲外(元:" + RangeLabel(sourceRange) + ", 先:" + RangeLabel(targetRange) + ")";
                }
                else if (!sourceOk)
                {
                    side = MapFilterRemovalSide.Source;
                    bySource++;
                    if (sourceRange == MapTokenRange.Cp932)
                    {
                        reason = CharacterData.Composite(pair.Key)
                            ? "CP932到達不可(複合文字)"
                            : "CP932到達不可";
                    }
                    else
                    {
                        reason = "縮退元が範囲外(" + RangeLabel(sourceRange) + ")";
                    }
                }
                else
                {
                    side = MapFilterRemovalSide.Target;
                    byTarget++;
                    reason = targetRange == MapTokenRange.Cp932
                        ? "縮退先がCP932符号化不可"
                        : "縮退先が範囲外(" + RangeLabel(targetRange) + ")";
                }

                removed.Add(new RemovedMapEntry
                {
                    SourceLine = source.SourceLines[pair.Key],
                    Source = pair.Key,
                    Target = pair.Value,
                    Reason = reason,
                    Side = side
                });
            }
        }

        result.KeptCount = kept.Count;
        result.RemovedCount = removed.Count;
        result.RemovedBySourceCount = bySource;
        result.RemovedByTargetCount = byTarget;
        result.RemovedByBothCount = byBoth;
        result.RemovedEntries = removed.AsReadOnly();

        if (kept.Count == 0)
        {
            result.Errors.Add("絞り込み後の有効なデータ行がありません");
            return result;
        }

        if (options.SortOrder == MapSortOrder.Conversion)
            kept.Sort((a, b) => CompareConversionOrder(a.Key, b.Key));

        byte[] outputBytes;
        using (var ms = new MemoryStream())
        {
            WriteCsvRows(ms, kept, options.IncludeHeader);
            outputBytes = ms.ToArray();
        }
        cancel.ThrowIfCancellationRequested();

        var revalidated = Validate(outputBytes, options.IncludeHeader, loadOptions);
        if (revalidated.Map == null)
        {
            result.Errors.AddRange(revalidated.Errors);
            return result;
        }

        result.OutputBytes = outputBytes;
        result.FilteredMap = revalidated.Map;
        return result;
    }

    private static string RangeLabel(MapTokenRange range) => range switch
    {
        MapTokenRange.Unicode => "unicode",
        MapTokenRange.JisX0213 => "jis0213",
        MapTokenRange.JisX0208 => "jis0208",
        MapTokenRange.Cp932 => "cp932",
        _ => range.ToString()
    };
}
