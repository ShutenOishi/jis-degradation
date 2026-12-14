using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using JisDegradation.CommandLine;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public class MapFilterTests : IDisposable
{
    readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "jis-filter-" + Guid.NewGuid().ToString("N"))).FullName;
    static readonly UTF8Encoding Utf8Bom = new UTF8Encoding(true, true);

    public void Dispose() => Directory.Delete(root, true);
    string FileName(string name) => Path.Combine(root, name);
    static byte[] Utf8BomBytes(string text) => Utf8Bom.GetPreamble().Concat(Utf8Bom.GetBytes(text)).ToArray();

    static (int Code, byte[] Output, string Error) Run(string[] args, CancellationToken token = default)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var error = new StringWriter();
        int code = Runner.Run(args, input, output, error, token);
        return (code, output.ToArray(), error.ToString());
    }

    static byte[] AllCp932Bytes()
    {
        using var ms = new MemoryStream(20000);
        for (int code = 0; code < 65536; code++)
        {
            if (CharacterData.Decode932(code) < 0) continue;
            if (code > 255) ms.WriteByte((byte)(code >> 8));
            ms.WriteByte((byte)code);
        }
        return ms.ToArray();
    }

    [Fact]
    public void CanDecode932MatchesAllCp932DecodeAndEncodeScalars()
    {
        int reachableCount = 0;
        for (int cp = 0; cp <= 0x10FFFF; cp++)
        {
            if (cp >= 0xD800 && cp <= 0xDFFF) continue;
            string token = char.ConvertFromUtf32(cp);
            bool canDecode = CharacterData.CanDecode932(token);
            bool canEncode = CharacterData.Encode932(cp) >= 0;
            Assert.Equal(canEncode, canDecode);
            if (canDecode) reachableCount++;
            Assert.Equal(canDecode, CharacterData.CanReachFrom(TextEncoding.Cp932, token));
            Assert.True(CharacterData.CanReachFrom(TextEncoding.Utf8, token));
            Assert.True(CharacterData.CanReachFrom(TextEncoding.Utf8Bom, token));
        }
        Assert.Equal(9402, reachableCount);

        // Verify all 9,800 CP932 positions decode to a reachable scalar.
        int decodePositions = 0;
        for (int code = 0; code < 65536; code++)
        {
            int scalar = CharacterData.Decode932(code);
            if (scalar < 0) continue;
            decodePositions++;
            Assert.True(CharacterData.CanDecode932(char.ConvertFromUtf32(scalar)));
        }
        Assert.Equal(9800, decodePositions);

        // Composites are unreachable from CP932 but reachable from UTF-8.
        foreach (string composite in new[] { "か\u309A", "き\u309A", "セ\u309A", "æ\u0300", "˥˩" })
        {
            Assert.True(CharacterData.Composite(composite));
            Assert.False(CharacterData.CanDecode932(composite));
            Assert.False(CharacterData.CanReachFrom(TextEncoding.Cp932, composite));
            Assert.True(CharacterData.CanReachFrom(TextEncoding.Utf8, composite));
        }

        // PUA, control, common, and duplicate-code aliases are reachable.
        foreach (string ok in new[] { "\uE000", "\uE757", "\uF8F0", "\uF8F3", "\u0000", "\u001F", "\u007F", "\u0080", "A", "ｱ", "髙", "﨑", "∵", "￢" })
            Assert.True(CharacterData.CanDecode932(ok), ok);

        // Supplementary and 9 JIS X 0208 non-CP932 scalars are unreachable.
        foreach (string ng in new[] { "𠮷", "¢", "£", "¥", "¬", "—", "‖", "‾", "−", "〜", null, "", "AB", "\uD800" })
            Assert.False(CharacterData.CanDecode932(ng));

        Assert.Throws<ArgumentOutOfRangeException>(() => CharacterData.CanReachFrom((TextEncoding)99, "あ"));
    }

    [Fact]
    public void FilteredMapIsEquivalentAcrossAll9800Cp932CodePositions()
    {
        string csv = string.Join("\r\n", new[]
        {
            "縮退元,縮退先",
            "髙,高",          // CP932 alias (EEE0/FBFC)
            "𠮷,吉",          // Supplementary (unreachable)
            "﨑,崎",          // CP932 alias (ED95/FAB1)
            "髙,高",          // Identical duplicate
            "∵,・",          // 3-way alias (81E6/879A/FA5B)
            "￢,－",          // 3-way alias (81CA/EEF9/FA54)
            "か\u309A,か",    // JIS X 0213 composite (unreachable)
            "\uE000,亜",      // PUA F040 (reachable)
            "\uF8F0,い",      // Single-byte PUA A0 (reachable)
            "\u0000,　",      // Control NUL (reachable)
            "\u0080,？",      // Control 0x80 (reachable)
            "A,Ａ",           // Common allowed (reachable)
            "〜,～",          // JIS X 0208 non-CP932 (unreachable)
            "−,－",          // JIS X 0208 non-CP932 (unreachable)
            "漢,漢",          // Self-reference (must be kept!)
            "亜,唖",          // Chain step 1 (reachable)
            "唖,阿",          // Chain step 2 (reachable)
            "𠂉,人",          // JIS level 4 supplementary (unreachable)
            ""
        });
        byte[] raw = Utf8BomBytes(csv);
        var filtered = DegradationMap.Filter(raw, true, new MapFilterOptions { InputEncoding = TextEncoding.Cp932, IncludeHeader = true });

        Assert.Empty(filtered.Errors);
        Assert.NotNull(filtered.FilteredMap);
        Assert.Equal(17, filtered.SourceEntryCount);
        Assert.Equal(1, filtered.DuplicateCount);
        Assert.Equal(12, filtered.KeptCount);
        Assert.Equal(5, filtered.RemovedCount);
        Assert.Equal(new[] { "𠮷", "か\u309A", "〜", "−", "𠂉" }, filtered.RemovedEntries.Select(x => x.Source).ToArray());
        Assert.Equal("CP932到達不可(複合文字)", filtered.RemovedEntries[1].Reason);
        Assert.Equal("CP932到達不可", filtered.RemovedEntries[0].Reason);

        // Original order and self-reference must be preserved.
        Assert.Equal(
            new[] { "髙", "﨑", "∵", "￢", "\uE000", "\uF8F0", "\u0000", "\u0080", "A", "漢", "亜", "唖" },
            filtered.FilteredMap.OrderedEntries.Select(x => x.Key).ToArray());

        byte[] cp932Input = AllCp932Bytes();
        var originalEngine = new DegradationEngine(filtered.SourceMap);
        var filteredEngine = new DegradationEngine(filtered.FilteredMap);

        foreach (CharacterSet charset in new[] { CharacterSet.JisX0208, CharacterSet.JisX0213, CharacterSet.Unicode })
        foreach (TextEncoding outputEnc in new[] { TextEncoding.Utf8, TextEncoding.Utf8Bom, TextEncoding.Cp932 })
        foreach (UnmappableCharacterAction action in new[] { UnmappableCharacterAction.Replace, UnmappableCharacterAction.Remove })
        {
            var opts = new DegradationOptions
            {
                TargetCharacterSet = charset,
                OutputEncoding = outputEnc,
                UnmappableAction = action,
                ReplacementCharacter = "〓"
            };
            var origEvents = new List<DegradationEvent>();
            var filtEvents = new List<DegradationEvent>();
            using var origOut = new MemoryStream();
            using var filtOut = new MemoryStream();
            var origStats = originalEngine.Convert(new MemoryStream(cp932Input), origOut, TextEncoding.Cp932, opts, origEvents.Add);
            var filtStats = filteredEngine.Convert(new MemoryStream(cp932Input), filtOut, TextEncoding.Cp932, opts, filtEvents.Add);

            Assert.Equal(origOut.ToArray(), filtOut.ToArray());
            Assert.Equal(origStats.Tokens, filtStats.Tokens);
            Assert.Equal(origStats.Scalars, filtStats.Scalars);
            Assert.Equal(origStats.Unchanged, filtStats.Unchanged);
            Assert.Equal(origStats.Mapped, filtStats.Mapped);
            Assert.Equal(origStats.Converted, filtStats.Converted);
            Assert.Equal(origStats.Replaced, filtStats.Replaced);
            Assert.Equal(origStats.Removed, filtStats.Removed);
            Assert.Equal(origStats.Errors, filtStats.Errors);
            Assert.Equal(origEvents.Count, filtEvents.Count);
            for (int i = 0; i < origEvents.Count; i++)
            {
                Assert.Equal(origEvents[i].Line, filtEvents[i].Line);
                Assert.Equal(origEvents[i].Column, filtEvents[i].Column);
                Assert.Equal(origEvents[i].Offset, filtEvents[i].Offset);
                Assert.Equal(origEvents[i].ByteOffset, filtEvents[i].ByteOffset);
                Assert.Equal(origEvents[i].Source, filtEvents[i].Source);
                Assert.Equal(origEvents[i].MappedTo, filtEvents[i].MappedTo);
                Assert.Equal(origEvents[i].Output, filtEvents[i].Output);
                Assert.Equal(origEvents[i].Type, filtEvents[i].Type);
                Assert.Equal(origEvents[i].Reason, filtEvents[i].Reason);
            }
        }

        // Abort equivalence
        var abortOpts = new DegradationOptions
        {
            TargetCharacterSet = CharacterSet.JisX0208,
            OutputEncoding = TextEncoding.Utf8,
            UnmappableAction = UnmappableCharacterAction.Abort
        };
        var ex1 = Assert.Throws<ConversionException>(() => originalEngine.Convert(new MemoryStream(cp932Input), Stream.Null, TextEncoding.Cp932, abortOpts));
        var ex2 = Assert.Throws<ConversionException>(() => filteredEngine.Convert(new MemoryStream(cp932Input), Stream.Null, TextEncoding.Cp932, abortOpts));
        Assert.Equal(ex1.Code, ex2.Code);
        Assert.Equal(ex1.Position, ex2.Position);
    }

    [Fact]
    public void FilteredMapDiffersOnUtf8InputForRemovedCharacters()
    {
        var filtered = DegradationMap.Filter(DegradationMap.BuiltinBytes(), true, new MapFilterOptions { InputEncoding = TextEncoding.Cp932 });
        Assert.Equal(2, filtered.KeptCount);
        Assert.Equal(1, filtered.RemovedCount);

        var opts = new DegradationOptions { TargetCharacterSet = CharacterSet.Unicode, OutputEncoding = TextEncoding.Utf8 };
        var origRes = new DegradationEngine(DegradationMap.Builtin).Convert("髙﨑𠮷", opts);
        var filtRes = new DegradationEngine(filtered.FilteredMap).Convert("髙﨑𠮷", opts);
        Assert.Equal("高崎吉", origRes.OutputText);
        Assert.Equal("高崎𠮷", filtRes.OutputText);
    }

    [Fact]
    public void EmptyResultReturnsErrorAndCreatesNoOutput()
    {
        string mapPath = FileName("only-supp.csv");
        string outPath = FileName("out.csv");
        string repPath = FileName("removed.csv");
        File.WriteAllBytes(mapPath, Utf8BomBytes("縮退元,縮退先\r\n𠮷,吉\r\n"));

        var res = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", mapPath, "--output", outPath, "--report", repPath, "--verbose" });
        Assert.Equal(3, res.Code);
        Assert.Empty(res.Output);
        Assert.False(File.Exists(outPath));
        Assert.True(File.Exists(repPath));
        Assert.Contains("有効なデータ行がありません", res.Error);
        string reportText = File.ReadAllText(repPath, Utf8Bom);
        Assert.Contains("SourceLine,Source,SourceCode,Target,TargetCode,Reason", reportText);
        Assert.Contains("2,𠮷,U+20BB7,吉,U+5409,CP932到達不可", reportText);
    }

    [Fact]
    public void HeaderModesAndCsvSpecialCharactersRoundTrip()
    {
        string mapPath = FileName("special-no-header.csv");
        string outSame = FileName("out-same.csv");
        string outWithHeader = FileName("out-header.csv");
        File.WriteAllBytes(mapPath, Utf8BomBytes("\",\",、\r\n\"\"\"\",”\r\n\"\r\",　\r\n\"\n\",　\r\n ,　\r\n𠮷,吉\r\n"));

        // Default follows input (no header)
        var r1 = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", mapPath, "--map-no-header", "--output", outSame });
        Assert.Equal(0, r1.Code);
        var v1 = DegradationMap.Validate(File.ReadAllBytes(outSame), false);
        Assert.Empty(v1.Errors);
        Assert.Equal(5, v1.Map.Entries.Count);
        Assert.Equal("、", v1.Map.Entries[","]);
        Assert.Equal("”", v1.Map.Entries["\""]);
        Assert.Equal("　", v1.Map.Entries["\r"]);
        Assert.Equal("　", v1.Map.Entries["\n"]);
        Assert.Equal("　", v1.Map.Entries[" "]);

        // Explicit --output-header adds header
        var r2 = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", mapPath, "--map-no-header", "--output", outWithHeader, "--output-header" });
        Assert.Equal(0, r2.Code);
        byte[] bytes = File.ReadAllBytes(outWithHeader);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        var v2 = DegradationMap.Validate(bytes, true);
        Assert.Empty(v2.Errors);
        Assert.Equal(5, v2.Map.Entries.Count);
    }

    [Fact]
    public void CliFilterMapDryRunReportExcelSafeAndSafetyChecks()
    {
        string outPath = FileName("builtin-cp932.csv");
        string repPath = FileName("dry-report.csv");

        // Dry run without --output, with --report (U2=A: report is saved)
        var dry = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", "builtin", "--dry-run", "--report", repPath, "--verbose" });
        Assert.Equal(0, dry.Code);
        Assert.Empty(dry.Output);
        Assert.Contains("(Dry Run)", dry.Error);
        Assert.Contains("残存 2件 除去 1件", dry.Error);
        Assert.Contains("除去 𠮷 U+20BB7", dry.Error);
        Assert.True(File.Exists(repPath));

        // Real output
        var ok = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", "builtin", "--output", outPath });
        Assert.Equal(0, ok.Code);
        Assert.Empty(ok.Output);
        Assert.True(File.Exists(outPath));
        Assert.Equal(2, DegradationMap.LoadCsv(outPath, true).Entries.Count);

        // Existing output forbidden (exit code 6)
        var exists = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", "builtin", "--output", outPath });
        Assert.Equal(6, exists.Code);

        // Same path for --map and --output forbidden (exit code 2)
        var same = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", outPath, "--output", outPath });
        Assert.Equal(2, same.Code);

        // Same path for --output and --report forbidden (exit code 2)
        string fresh = FileName("fresh.csv");
        var sameRep = Run(new[] { "filter-map", "--input-encoding", "cp932", "--output", fresh, "--report", fresh });
        Assert.Equal(2, sameRep.Code);

        // All kept (0 removed) still writes header-only report
        string zeroRep = FileName("zero-report.csv");
        string zeroOut = FileName("zero-out.csv");
        var allKept = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", outPath, "--output", zeroOut, "--report", zeroRep });
        Assert.Equal(0, allKept.Code);
        Assert.Equal("SourceLine,Source,SourceCode,Target,TargetCode,Reason\r\n", File.ReadAllText(zeroRep, Utf8Bom));

        // Bad argument combinations (exit code 2)
        Assert.Equal(2, Run(new[] { "filter-map" }).Code);
        Assert.Equal(2, Run(new[] { "filter-map", "--input-encoding", "cp932" }).Code);
        Assert.Equal(2, Run(new[] { "filter-map", "--input-encoding", "cp932", "--dry-run", "--output-header", "--output-no-header" }).Code);
        Assert.Equal(2, Run(new[] { "filter-map", "--input-encoding", "sjis", "--dry-run" }).Code);

        // Missing map (exit code 3)
        Assert.Equal(3, Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", FileName("missing.csv"), "--dry-run" }).Code);

        // Cancellation (exit code 9)
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        string cancelOut = FileName("cancel.csv");
        Assert.Equal(9, Run(new[] { "filter-map", "--input-encoding", "cp932", "--output", cancelOut }, cts.Token).Code);
        Assert.False(File.Exists(cancelOut));
    }

    [Fact]
    public void Utf8FilterKeepsAllAndExcelSafeEscapesReport()
    {
        string mapPath = FileName("formula-source.csv");
        string outPath = FileName("utf8-out.csv");
        string repPath = FileName("excel-safe-report.csv");
        File.WriteAllBytes(mapPath, Utf8BomBytes("縮退元,縮退先\r\n−,－\r\n髙,高\r\n"));

        var utf8Res = Run(new[] { "filter-map", "--input-encoding", "utf8", "--map", mapPath, "--output", outPath });
        Assert.Equal(0, utf8Res.Code);
        Assert.Equal(2, DegradationMap.LoadCsv(outPath, true).Entries.Count);

        var cpRes = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", mapPath, "--dry-run", "--report", repPath, "--excel-safe" });
        Assert.Equal(0, cpRes.Code);
        string text = File.ReadAllText(repPath, Utf8Bom);
        Assert.Contains("'－", text);
    }
}
