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
        var filtered = DegradationMap.Filter(raw, true, new MapFilterOptions { InputEncoding = TextEncoding.Cp932, IncludeHeader = true, ExcludeSelfReferences = false, ResolveChains = false });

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
        Assert.Equal(30, filtered.KeptCount);
        Assert.Equal(21593, filtered.RemovedCount);

        var opts = new DegradationOptions { TargetCharacterSet = CharacterSet.Unicode, OutputEncoding = TextEncoding.Utf8 };
        var origRes = new DegradationEngine(DegradationMap.Builtin).Convert("髙﨑𠮷", opts);
        var filtRes = new DegradationEngine(filtered.FilteredMap).Convert("髙﨑𠮷", opts);
        Assert.Equal("高﨑吉", origRes.OutputText);
        Assert.Equal("高﨑𠮷", filtRes.OutputText);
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
        Assert.Contains("残存 30件 除去 21593件", dry.Error);
        Assert.Contains("𠮷,U+20BB7", File.ReadAllText(repPath, Utf8Bom));
        Assert.True(File.Exists(repPath));

        // Real output
        var ok = Run(new[] { "filter-map", "--input-encoding", "cp932", "--map", "builtin", "--output", outPath });
        Assert.Equal(0, ok.Code);
        Assert.Empty(ok.Output);
        Assert.True(File.Exists(outPath));
        Assert.Equal(30, DegradationMap.LoadCsv(outPath, true).Entries.Count);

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
        Assert.Equal("SourceLine,Source,SourceCode,Target,TargetCode,Reason,Side\r\n", File.ReadAllText(zeroRep, Utf8Bom));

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

    [Fact]
    public void RangeMatchingExactCountsAndBoundaries()
    {
        int src0208 = 0, src0208Common = 0, src0213 = 0, src0213Common = 0, srcCp932 = 0, srcUnicode = 0;
        int tgt0208 = 0, tgt0213 = 0, tgtCp932 = 0, tgt0213AndCp932 = 0, tgt0208AndCp932 = 0;
        for (int cp = 0; cp <= 0x10FFFF; cp++)
        {
            if (cp >= 0xD800 && cp <= 0xDFFF) continue;
            string tok = char.ConvertFromUtf32(cp);
            if (CharacterData.MatchesSourceRange(MapTokenRange.JisX0208, tok, false)) src0208++;
            if (CharacterData.MatchesSourceRange(MapTokenRange.JisX0208, tok, true)) src0208Common++;
            if (CharacterData.MatchesSourceRange(MapTokenRange.JisX0213, tok, false)) src0213++;
            if (CharacterData.MatchesSourceRange(MapTokenRange.JisX0213, tok, true)) src0213Common++;
            if (CharacterData.MatchesSourceRange(MapTokenRange.Cp932, tok, false)) srcCp932++;
            if (CharacterData.MatchesSourceRange(MapTokenRange.Unicode, tok, false)) srcUnicode++;

            bool isTgt0208 = CharacterData.MatchesTargetRange(MapTokenRange.JisX0208, tok);
            bool isTgt0213 = CharacterData.MatchesTargetRange(MapTokenRange.JisX0213, tok);
            bool isTgtCp932 = CharacterData.MatchesTargetRange(MapTokenRange.Cp932, tok);
            if (isTgt0208) tgt0208++;
            if (isTgt0213) tgt0213++;
            if (isTgtCp932) tgtCp932++;
            if (isTgt0213 && isTgtCp932) tgt0213AndCp932++;
            if (isTgt0208 && isTgtCp932) tgt0208AndCp932++;
        }

        // Exact scalar counts (excluding the 25 JIS X 0213 composites counted separately below)
        Assert.Equal(6879, src0208);
        Assert.Equal(7040, src0208Common);
        Assert.Equal(11208, src0213);
        Assert.Equal(11369, src0213Common);
        Assert.Equal(9402, srcCp932);
        Assert.Equal(1112064, srcUnicode);
        Assert.Equal(6879, tgt0208);
        Assert.Equal(11208, tgt0213);
        Assert.Equal(9402, tgtCp932);
        Assert.Equal(7234, tgt0213AndCp932);
        Assert.Equal(6870, tgt0208AndCp932);

        // Composite boundary
        Assert.True(CharacterData.MatchesSourceRange(MapTokenRange.Unicode, "か\u309A"));
        Assert.True(CharacterData.MatchesSourceRange(MapTokenRange.JisX0213, "か\u309A"));
        Assert.False(CharacterData.MatchesSourceRange(MapTokenRange.JisX0208, "か\u309A", true));
        Assert.False(CharacterData.MatchesSourceRange(MapTokenRange.Cp932, "か\u309A"));
        Assert.True(CharacterData.MatchesTargetRange(MapTokenRange.JisX0213, "か\u309A"));
        Assert.False(CharacterData.MatchesTargetRange(MapTokenRange.JisX0208, "か\u309A"));
        Assert.False(CharacterData.MatchesTargetRange(MapTokenRange.Cp932, "か\u309A"));

        // 9 JIS X 0208 non-CP932 characters: in jis0208, NOT in cp932
        foreach (string c in new[] { "¢", "£", "¥", "¬", "—", "‖", "‾", "−", "〜" })
        {
            Assert.True(CharacterData.MatchesSourceRange(MapTokenRange.JisX0208, c));
            Assert.False(CharacterData.MatchesSourceRange(MapTokenRange.Cp932, c));
            Assert.True(CharacterData.MatchesTargetRange(MapTokenRange.JisX0208, c));
            Assert.False(CharacterData.MatchesTargetRange(MapTokenRange.Cp932, c));
        }

        // Common allowed (ASCII, halfwidth kana, TAB)
        foreach (string c in new[] { "A", "ｱ", "\t" })
        {
            Assert.False(CharacterData.MatchesSourceRange(MapTokenRange.JisX0208, c, false));
            Assert.True(CharacterData.MatchesSourceRange(MapTokenRange.JisX0208, c, true));
            Assert.False(CharacterData.MatchesTargetRange(MapTokenRange.JisX0208, c));
            Assert.False(CharacterData.MatchesTargetRange(MapTokenRange.JisX0213, c));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => CharacterData.MatchesSourceRange((MapTokenRange)99, "あ"));
        Assert.Throws<ArgumentOutOfRangeException>(() => CharacterData.MatchesTargetRange((MapTokenRange)99, "あ"));
    }

    [Fact]
    public void SourceAndTargetRangeCombinationsAndThreeWayRemovalReport()
    {
        string csv = string.Join("\r\n", new[]
        {
            "縮退元,縮退先",
            "亜,阿",          // src: 0208+cp932, tgt: 0208+cp932 -> always kept
            "髙,高",          // src: cp932 only, tgt: 0208+cp932
            "𠮷,吉",          // src: unicode only, tgt: 0208+cp932
            "伊,𠂉",          // src: 0208+cp932, tgt: 0213 only (level 4)
            "𠮷,𠂉",          // invalid duplicate? no, distinct key: use 𠀋
            "A,Ａ",           // src: common+cp932, tgt: 0208+cp932
            "〜,～",          // src: 0208 non-cp932, tgt: 0213+cp932 (1-02-18)
            "以,〜",          // src: 0208+cp932, tgt: 0208 non-cp932
            ""
        }).Replace("𠮷,𠂉", "𠀋,𠂉");
        byte[] raw = Utf8BomBytes(csv);

        // 1. jis0208 x jis0208 (strict, no common)
        var r0208 = DegradationMap.Filter(raw, true, new MapFilterOptions
        {
            SourceRange = MapTokenRange.JisX0208,
            TargetRange = MapTokenRange.JisX0208,
            IncludeCommonInSource = false,
            IncludeHeader = true,
            ResolveChains = false
        });
        Assert.Empty(r0208.Errors);
        // Kept: 亜->阿, 以->〜 (2)
        // Source only removed: 髙->高, 𠮷->吉, A->Ａ (3)
        // Target only removed: 伊->𠂉, 〜->～ (2: ～ U+FF5E is 0213 1-02-18, NOT 0208!)
        // Both removed: 𠀋->𠂉 (1)
        Assert.Equal(2, r0208.KeptCount);
        Assert.Equal(6, r0208.RemovedCount);
        Assert.Equal(3, r0208.RemovedBySourceCount);
        Assert.Equal(2, r0208.RemovedByTargetCount);
        Assert.Equal(1, r0208.RemovedByBothCount);
        Assert.Equal(r0208.RemovedCount, r0208.RemovedBySourceCount + r0208.RemovedByTargetCount + r0208.RemovedByBothCount);

        using var repMs = new MemoryStream();
        r0208.WriteRemovedReportCsv(repMs);
        string repCsv = Utf8Bom.GetString(repMs.ToArray());
        Assert.StartsWith("\uFEFFSourceLine,Source,SourceCode,Target,TargetCode,Reason,Side\r\n", repCsv);
        Assert.Contains(",source\r\n", repCsv);
        Assert.Contains(",target\r\n", repCsv);
        Assert.Contains(",both\r\n", repCsv);

        // 2. jis0208 x jis0208 WITH includeCommon -> A->Ａ is now kept (3 kept, 2 source-only removed)
        var r0208Common = DegradationMap.Filter(raw, true, new MapFilterOptions
        {
            SourceRange = MapTokenRange.JisX0208,
            TargetRange = MapTokenRange.JisX0208,
            IncludeCommonInSource = true,
            IncludeHeader = true,
            ResolveChains = false
        });
        Assert.Equal(3, r0208Common.KeptCount);
        Assert.True(r0208Common.FilteredMap.Entries.ContainsKey("A"));
        Assert.Equal(2, r0208Common.RemovedBySourceCount);

        // 3. cp932 x cp932 -> 以->〜 removed as target CP932-unencodable; 〜->～ removed as source CP932-unreachable
        var rCp932 = DegradationMap.Filter(raw, true, new MapFilterOptions
        {
            SourceRange = MapTokenRange.Cp932,
            TargetRange = MapTokenRange.Cp932,
            IncludeHeader = true,
            ResolveChains = false
        });
        Assert.Empty(rCp932.Errors);
        Assert.Contains(rCp932.RemovedEntries, e => e.Source == "以" && e.Side == MapFilterRemovalSide.Target && e.Reason == "縮退先がCP932符号化不可");
        Assert.Contains(rCp932.RemovedEntries, e => e.Source == "〜" && e.Side == MapFilterRemovalSide.Source && e.Reason == "CP932到達不可");
        Assert.Contains(rCp932.RemovedEntries, e => e.Source == "𠀋" && e.Side == MapFilterRemovalSide.Both);

        // 4. unicode x jis0208 -> keeps 亜, 髙, 𠮷, A, 以 (5); removes 伊, 𠀋, 〜->～ (3 target-only)
        var rUni0208 = DegradationMap.Filter(raw, true, new MapFilterOptions
        {
            SourceRange = MapTokenRange.Unicode,
            TargetRange = MapTokenRange.JisX0208,
            IncludeHeader = true,
            ResolveChains = false
        });
        Assert.Equal(5, rUni0208.KeptCount);
        Assert.Equal(0, rUni0208.RemovedBySourceCount);
        Assert.Equal(3, rUni0208.RemovedByTargetCount);
        Assert.Equal(0, rUni0208.RemovedByBothCount);
    }

    [Fact]
    public void Jis0208SourceRangeEquivalenceAcrossAll6879Jis0208Characters()
    {
        var sb = new StringBuilder(7000);
        int count = 0;
        for (int cp = 0; cp <= 0xFFFF; cp++)
        {
            if (cp >= 0xD800 && cp <= 0xDFFF) continue;
            string tok = char.ConvertFromUtf32(cp);
            if (CharacterData.Contains(CharacterSet.JisX0208, tok))
            {
                sb.Append(tok);
                count++;
            }
        }
        Assert.Equal(6879, count);
        string all0208Text = sb.ToString();

        string csv = "縮退元,縮退先\r\n亜,阿\r\n髙,高\r\n𠮷,吉\r\n〜,～\r\nか\u309A,か\r\n";
        byte[] raw = Utf8BomBytes(csv);
        var original = DegradationMap.Validate(raw, true).Map;
        var filtered = DegradationMap.Filter(raw, true, new MapFilterOptions
        {
            SourceRange = MapTokenRange.JisX0208,
            TargetRange = MapTokenRange.JisX0213
        }).FilteredMap;
        Assert.Equal(2, filtered.Entries.Count); // 亜->阿, 〜->～

        foreach (var charset in new[] { CharacterSet.JisX0208, CharacterSet.JisX0213, CharacterSet.Unicode })
        {
            var opt = new DegradationOptions { TargetCharacterSet = charset, OutputEncoding = TextEncoding.Utf8 };
            var resOrig = new DegradationEngine(original).Convert(all0208Text, opt);
            var resFilt = new DegradationEngine(filtered).Convert(all0208Text, opt);
            Assert.Equal(resOrig.OutputText, resFilt.OutputText);
            Assert.Equal(resOrig.Statistics.Tokens, resFilt.Statistics.Tokens);
            Assert.Equal(resOrig.Statistics.Mapped, resFilt.Statistics.Mapped);
            Assert.Equal(resOrig.Statistics.Converted, resFilt.Statistics.Converted);
            Assert.Equal(resOrig.Statistics.Replaced, resFilt.Statistics.Replaced);
            Assert.Equal(resOrig.Statistics.Unchanged, resFilt.Statistics.Unchanged);
        }
    }

    [Fact]
    public void TargetRangeFilteringNonEquivalenceAndStderrNotice()
    {
        string mapPath = FileName("target-range.csv");
        string outPath = FileName("target-0208.csv");
        // 亜 (0208) -> 𠂉 (0213 level 4, NOT 0208); 髙 -> 高 (0208)
        File.WriteAllBytes(mapPath, Utf8BomBytes("縮退元,縮退先\r\n亜,𠂉\r\n髙,高\r\n"));

        var cli = Run(new[] { "filter-map", "--target-range", "jis0208", "--map", mapPath, "--output", outPath });
        Assert.Equal(0, cli.Code);
        Assert.Contains("注意: 縮退先の範囲指定により 1 件を除去しました", cli.Error);
        Assert.Contains("絞り込み 元:unicode 先:jis0208 残存 1件 除去 1件 (元 0 / 先 1 / 両方 0)", cli.Error);

        // Quiet suppresses notice
        var quiet = Run(new[] { "filter-map", "--target-range", "jis0208", "--map", mapPath, "--dry-run", "--quiet" });
        Assert.Equal(0, quiet.Code);
        Assert.Equal("", quiet.Error);

        // Demonstrate non-equivalence: converting "亜" with --charset jis0208
        var origMap = DegradationMap.LoadCsv(mapPath, true);
        var filtMap = DegradationMap.LoadCsv(outPath, true);
        var opt = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208 };
        Assert.Equal("〓", new DegradationEngine(origMap).Convert("亜", opt).OutputText);
        Assert.Equal("亜", new DegradationEngine(filtMap).Convert("亜", opt).OutputText);
    }

    [Fact]
    public void CliRangeOptionsCompatibilityAndConflicts()
    {
        string mapPath = FileName("compat.csv");
        File.WriteAllBytes(mapPath, Utf8BomBytes("縮退元,縮退先\r\n髙,高\r\n亜,𠂉\r\n𠮷,吉\r\n"));

        // --input-encoding + --target-range is allowed
        string out1 = FileName("out-cp932-0208.csv");
        var res1 = Run(new[] { "filter-map", "--input-encoding", "cp932", "--target-range", "jis0208", "--map", mapPath, "--output", out1 });
        Assert.Equal(0, res1.Code);
        var loaded1 = DegradationMap.LoadCsv(out1, true);
        Assert.Single(loaded1.Entries);
        Assert.Equal("高", loaded1.Entries["髙"]);

        // --input-encoding + --source-range is a conflict (exit code 2, U1)
        Assert.Equal(2, Run(new[] { "filter-map", "--input-encoding", "cp932", "--source-range", "jis0208", "--dry-run" }).Code);

        // No range/encoding option at all -> exit code 2
        Assert.Equal(2, Run(new[] { "filter-map", "--dry-run" }).Code);

        // Invalid range name -> exit code 2
        Assert.Equal(2, Run(new[] { "filter-map", "--source-range", "sjis", "--dry-run" }).Code);
        Assert.Equal(2, Run(new[] { "filter-map", "--target-range", "utf8", "--dry-run" }).Code);

        // Builtin with --source-range jis0208 -> 0 kept (exit code 3)
        Assert.Equal(3, Run(new[] { "filter-map", "--source-range", "jis0208", "--target-range", "jis0208", "--map", "builtin", "--dry-run" }).Code);
    }

    [Fact]
    public void MultiScalarSourceAndTargetRangeFilteringAndWhitespace()
    {
        string csv = string.Join("\r\n", new[]
        {
            "縮退元,縮退先",
            "ｶﾞ,ガ",          // src: cp932+common(2), tgt: 0208+cp932
            "ﾊﾟ,パ",          // src: cp932+common(2), tgt: 0208+cp932
            "カ\u3099,ガ",    // src: unicode only(2), tgt: 0208+cp932
            "カ゛,ガ",         // src: 0208+cp932(2), tgt: 0208+cp932
            "㈱,(株)",        // src: cp932, tgt: cp932+common+0208(3)
            "　, ",           // src: 0208+cp932, tgt: cp932+common (U+3000 -> U+0020)
            "\u00A0, ",      // src: unicode only, tgt: cp932+common
            "  , ",           // src: cp932+common(2), tgt: cp932+common
            ""
        });
        byte[] raw = Utf8BomBytes(csv);

        // 1. cp932 source, default target (unicode): keeps ｶﾞ, ﾊﾟ, カ゛, ㈱, 　, "  " (6); removes カ+3099, U+00A0 (2)
        var cpRes = DegradationMap.Filter(raw, true, new MapFilterOptions { SourceRange = MapTokenRange.Cp932 });
        Assert.Empty(cpRes.Errors);
        Assert.Equal(6, cpRes.KeptCount);
        Assert.Equal(2, cpRes.RemovedCount);
        Assert.True(cpRes.FilteredMap.Entries.ContainsKey("ｶﾞ"));
        Assert.True(cpRes.FilteredMap.Entries.ContainsKey("㈱"));
        Assert.True(cpRes.FilteredMap.Entries.ContainsKey("　"));
        Assert.True(cpRes.FilteredMap.Entries.ContainsKey("  "));
        Assert.False(cpRes.FilteredMap.Entries.ContainsKey("カ\u3099"));
        Assert.False(cpRes.FilteredMap.Entries.ContainsKey("\u00A0"));

        // Verify CP932 equivalence on multi-scalar + whitespace input
        var origMap = DegradationMap.Validate(raw, true).Map;
        byte[] cpBytes = new byte[] { 0xB6, 0xDE, 0xCA, 0xDF, 0x81, 0x40, 0x20, 0x20, 0x87, 0x8A }; // ｶﾞﾊﾟ　  ㈱
        var optCp = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208, OutputEncoding = TextEncoding.Cp932 };
        using var outOrig = new MemoryStream();
        using var outFilt = new MemoryStream();
        var sOrig = new DegradationEngine(origMap).Convert(new MemoryStream(cpBytes), outOrig, TextEncoding.Cp932, optCp);
        var sFilt = new DegradationEngine(cpRes.FilteredMap).Convert(new MemoryStream(cpBytes), outFilt, TextEncoding.Cp932, optCp);
        Assert.Equal(outOrig.ToArray(), outFilt.ToArray());
        Assert.Equal(sOrig.Converted, sFilt.Converted);

        // 2. U+3000 -> U+0020 under jis0208 source & cp932 target -> KEPT; under strict jis0208 target -> REMOVED (Target)
        var j0208ToCp = DegradationMap.Filter(raw, true, new MapFilterOptions { SourceRange = MapTokenRange.JisX0208, TargetRange = MapTokenRange.Cp932 });
        Assert.True(j0208ToCp.FilteredMap.Entries.ContainsKey("　"));
        Assert.True(j0208ToCp.FilteredMap.Entries.ContainsKey("カ゛"));

        var j0208Strict = DegradationMap.Filter(raw, true, new MapFilterOptions { SourceRange = MapTokenRange.JisX0208, TargetRange = MapTokenRange.JisX0208 });
        Assert.Single(j0208Strict.FilteredMap.Entries);
        Assert.True(j0208Strict.FilteredMap.Entries.ContainsKey("カ゛"));
        Assert.Contains(j0208Strict.RemovedEntries, e => e.Source == "　" && e.Side == MapFilterRemovalSide.Target);

        // 3. jis0208 + includeCommon on both source & target -> keeps ｶﾞ, ﾊﾟ, カ゛, 　, "  " (5)
        var j0208Common = DegradationMap.Filter(raw, true, new MapFilterOptions
        {
            SourceRange = MapTokenRange.JisX0208,
            TargetRange = MapTokenRange.JisX0208,
            IncludeCommonInSource = true,
            IncludeCommonInTarget = true
        });
        Assert.Equal(5, j0208Common.KeptCount);
        Assert.True(j0208Common.FilteredMap.Entries.ContainsKey("ｶﾞ"));
        Assert.True(j0208Common.FilteredMap.Entries.ContainsKey("　"));
        Assert.True(j0208Common.FilteredMap.Entries.ContainsKey("  "));
    }

    [Fact]
    public void FilterMapConversionSortOrderDeterministicAndEquivalent()
    {
        string csvA = string.Join("\r\n", new[]
        {
            "縮退元,縮退先",
            "𠮷,吉",          // 1 scalar U+20BB7 (supplementary)
            "ｶ,カ",           // 1 scalar U+FF76
            "ABC,丙",         // 3 scalars
            "ｶﾞ,ガ",          // 2 scalars U+FF76 U+FF9E
            "カ\u3099,ガ",    // 2 scalars U+30AB U+3099
            "髙,高",          // 1 scalar U+9AD9
            ""
        });
        string csvB = string.Join("\r\n", new[]
        {
            "縮退元,縮退先",
            "髙,高",
            "カ\u3099,ガ",
            "ｶ,カ",
            "𠮷,吉",
            "ABC,丙",
            "ｶﾞ,ガ",
            ""
        });

        string pathA = FileName("sort-a.csv"), pathB = FileName("sort-b.csv");
        string outA = FileName("sorted-a.csv"), outB = FileName("sorted-b.csv");
        File.WriteAllBytes(pathA, Utf8BomBytes(csvA));
        File.WriteAllBytes(pathB, Utf8BomBytes(csvB));

        // --sort conversion standalone (no range option) is accepted
        var resA = Run(new[] { "filter-map", "--sort", "conversion", "--map", pathA, "--output", outA });
        var resB = Run(new[] { "filter-map", "--sort", "conversion", "--map", pathB, "--output", outB });
        Assert.Equal(0, resA.Code);
        Assert.Equal(0, resB.Code);
        Assert.Equal(File.ReadAllBytes(outA), File.ReadAllBytes(outB));

        var sortedMap = DegradationMap.LoadCsv(outA, true);
        // Expected conversion order: ABC(3), カ+3099(2, U+30AB), ｶﾞ(2, U+FF76), 髙(1, U+9AD9), ｶ(1, U+FF76), 𠮷(1, U+20BB7)
        Assert.Equal(new[] { "ABC", "カ\u3099", "ｶﾞ", "髙", "ｶ", "𠮷" }, sortedMap.OrderedEntries.Select(e => e.Key).ToArray());

        // validate-map outputs in OrderedEntries order
        var vm = Run(new[] { "validate-map", "--map", outA, "--map-header" });
        Assert.Equal(0, vm.Code);
        string vmOut = Encoding.UTF8.GetString(vm.Output);
        Assert.True(vmOut.IndexOf("ABC", StringComparison.Ordinal) < vmOut.IndexOf("ｶﾞ", StringComparison.Ordinal));
        Assert.True(vmOut.IndexOf("ｶﾞ", StringComparison.Ordinal) < vmOut.IndexOf("𠮷", StringComparison.Ordinal));

        // Conversion equivalence before and after --sort conversion
        var origMap = DegradationMap.LoadCsv(pathA, true);
        string sample = "ABCｶﾞカ\u3099ｶ髙𠮷";
        var opt = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213 };
        Assert.Equal(new DegradationEngine(origMap).Convert(sample, opt).OutputText,
                     new DegradationEngine(sortedMap).Convert(sample, opt).OutputText);

        // --report preserves SourceLine ascending order even with --sort conversion
        string repPath = FileName("sorted-report.csv");
        var cpSorted = Run(new[] { "filter-map", "--source-range", "cp932", "--sort", "conversion", "--map", pathA, "--dry-run", "--report", repPath });
        Assert.Equal(0, cpSorted.Code);
        string[] repLines = File.ReadAllText(repPath, Utf8Bom).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, repLines.Length); // header + line 2 (𠮷) + line 6 (カ+3099)
        Assert.StartsWith("2,", repLines[1]);
        Assert.StartsWith("6,", repLines[2]);

        // Invalid --sort value -> exit code 2
        Assert.Equal(2, Run(new[] { "filter-map", "--sort", "invalid", "--dry-run" }).Code);
    }
}
