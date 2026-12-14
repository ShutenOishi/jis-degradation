using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace JisDegradation.Core;

/// <summary>縮退マップの絞り込み条件。</summary>
public sealed class MapFilterOptions
{
    /// <summary>想定する入力ファイルの符号化。</summary>
    public TextEncoding InputEncoding { get; set; } = TextEncoding.Cp932;

    /// <summary>出力 CSV にヘッダー行を含めるか。</summary>
    public bool IncludeHeader { get; set; } = true;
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

    /// <summary>除去されたエントリ一覧（元順序）。</summary>
    public IReadOnlyList<RemovedMapEntry> RemovedEntries { get; internal set; } = Array.Empty<RemovedMapEntry>();

    /// <summary>検証エラーおよび空結果エラー。</summary>
    public List<string> Errors { get; } = new List<string>();

    /// <summary>入力マップの検証警告。</summary>
    public List<string> Warnings { get; } = new List<string>();

    /// <summary>除去されたエントリ一覧を UTF-8 BOM 付き CRLF CSV として書き出す。ストリームは閉じない。</summary>
    public void WriteRemovedReportCsv(Stream output, bool excelSafe = false)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        using var writer = new StreamWriter(output, new UTF8Encoding(true, true), 65536, true);
        writer.NewLine = "\r\n";
        writer.WriteLine("SourceLine,Source,SourceCode,Target,TargetCode,Reason");
        foreach (var entry in RemovedEntries)
        {
            writer.WriteLine(string.Join(",",
                entry.SourceLine.ToString(CultureInfo.InvariantCulture),
                FormatReportCell(entry.Source, excelSafe),
                FormatReportCell(CharacterSetValidator.Points(entry.Source), excelSafe),
                FormatReportCell(entry.Target, excelSafe),
                FormatReportCell(CharacterSetValidator.Points(entry.Target), excelSafe),
                FormatReportCell(entry.Reason, excelSafe)));
        }
    }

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
    /// <summary>縮退マップ CSV を検証し、指定の入力符号化で到達可能な縮退元だけに絞り込む。</summary>
    public static DegradationMapFilterResult Filter(
        byte[] data, bool hasHeader, MapFilterOptions options, CancellationToken cancel = default)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (options == null) throw new ArgumentNullException(nameof(options));
        if (!Enum.IsDefined(typeof(TextEncoding), options.InputEncoding))
            throw new ArgumentOutOfRangeException(nameof(options), "入力符号化が不正です");
        cancel.ThrowIfCancellationRequested();

        var result = new DegradationMapFilterResult();
        var validated = Validate(data, hasHeader);
        result.Warnings.AddRange(validated.Warnings);
        result.Errors.AddRange(validated.Errors);
        if (validated.Map == null) return result;

        var source = validated.Map;
        result.SourceMap = source;
        result.SourceEntryCount = source.OrderedEntries.Count;
        result.DuplicateCount = source.DuplicateCount;

        var kept = new List<KeyValuePair<string, string>>(source.OrderedEntries.Count);
        var removed = new List<RemovedMapEntry>();
        foreach (var pair in source.OrderedEntries)
        {
            cancel.ThrowIfCancellationRequested();
            if (CharacterData.CanReachFrom(options.InputEncoding, pair.Key))
            {
                kept.Add(pair);
            }
            else
            {
                string reason = CharacterData.Composite(pair.Key)
                    ? "CP932到達不可(複合文字)"
                    : "CP932到達不可";
                removed.Add(new RemovedMapEntry
                {
                    SourceLine = source.SourceLines[pair.Key],
                    Source = pair.Key,
                    Target = pair.Value,
                    Reason = reason
                });
            }
        }

        result.KeptCount = kept.Count;
        result.RemovedCount = removed.Count;
        result.RemovedEntries = removed.AsReadOnly();

        if (kept.Count == 0)
        {
            result.Errors.Add("絞り込み後の有効なデータ行がありません");
            return result;
        }

        byte[] outputBytes;
        using (var ms = new MemoryStream())
        {
            WriteCsvRows(ms, kept, options.IncludeHeader);
            outputBytes = ms.ToArray();
        }
        cancel.ThrowIfCancellationRequested();

        var revalidated = Validate(outputBytes, options.IncludeHeader);
        if (revalidated.Map == null)
        {
            result.Errors.AddRange(revalidated.Errors);
            return result;
        }

        result.OutputBytes = outputBytes;
        result.FilteredMap = revalidated.Map;
        return result;
    }
}
