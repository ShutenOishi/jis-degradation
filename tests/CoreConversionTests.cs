using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public sealed class CoreConversionTests
{
    static byte[] Csv(string body) => Encoding.UTF8.GetBytes("\uFEFF" + body);
    static DegradationMap Map(string body, MapLoadOptions options = null)
    {
        var r = DegradationMap.Validate(Csv(body), false, options);
        Assert.Empty(r.Errors);
        return r.Map;
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("縮退元,縮退先\n", true)]
    [InlineData("髙,高", true)]
    [InlineData("縮退元,縮退先\n髙,高", false)]
    [InlineData("髙", false)]
    [InlineData("髙,高,", false)]
    [InlineData("髙,", false)]
    [InlineData(",高", false)]
    [InlineData(" 髙,高", false)]
    [InlineData("髙,高 ", false)]
    [InlineData("髙,高\n髙,崎", false)]
    [InlineData("123456789,高", false)]
    [InlineData("髙,123456789", false)]
    [InlineData("a\tb,高", false)]
    [InlineData("\"a\nb\",高", false)]
    [InlineData("髙,a\tb", false)]
    [InlineData("髙,高\r﨑,崎", false)]
    [InlineData("\"髙\",\"高\"x", false)]
    [InlineData("髙,\"高", false)]
    [InlineData("髙,高\"", false)]
    public void RejectWholeInvalidMapping(string body, bool header)
    {
        var r = DegradationMap.Validate(Csv(body), header);
        Assert.Null(r.Map);
        Assert.NotEmpty(r.Errors);
    }

    [Fact]
    public void InvalidEncodingHasPositionAndLine()
    {
        var missing = DegradationMap.Validate(Encoding.UTF8.GetBytes("髙,高"), false);
        Assert.Null(missing.Map);
        Assert.Contains("BOM", Assert.Single(missing.Errors));
        var bytes = Csv("髙,高\r\n﨑,崎");
        bytes[bytes.Length - 1] = 255;
        var bad = DegradationMap.Validate(bytes, false);
        Assert.Null(bad.Map);
        Assert.Contains("行 2", Assert.Single(bad.Errors));
        Assert.Contains("byte", bad.Errors[0]);
    }

    [Fact]
    public void QuotedKeysAndExplicitControlCharacters()
    {
        var r = DegradationMap.Validate(Csv("縮退元,縮退先\r\n\",\",\"句\"\n\"\"\"\",引\n\"\n\",改\n ,空\n𠮷,吉\n𠮷,吉\n"), true);
        Assert.Empty(r.Errors);
        Assert.Equal(5, r.Map.Entries.Count);
        Assert.Contains("行 8", Assert.Single(r.Warnings));
        Assert.Contains("U+20BB7", r.Warnings[0]);
        Assert.Equal("句引改空吉髙", new DegradationEngine(r.Map).Convert(",\"\n 𠮷髙",
            new DegradationOptions { TargetCharacterSet = CharacterSet.Unicode }).OutputText);
    }

    [Fact]
    public void CyclesChainsAndIdentityAreAppliedOnceEvenInUnicode()
    {
        var r = DegradationMap.Validate(Csv("髙,高\n高,崎\n崎,高\n吉,吉"), false, new MapLoadOptions { ExcludeSelfReferences = false, ResolveChains = false });
        Assert.Empty(r.Errors);
        foreach (string warning in new[] { "自己参照", "循環合流", "循環" })
            Assert.Contains(r.Warnings, w => w.Contains(warning));
        var result = new DegradationEngine(r.Map).Convert("髙高崎吉😀", new DegradationOptions { TargetCharacterSet = CharacterSet.Unicode });
        Assert.Equal("高崎高吉😀", result.OutputText);
        Assert.Equal(4, result.Statistics.Mapped);
        Assert.Equal(4, result.Statistics.Converted);
        Assert.Equal(1, result.Statistics.Unchanged);
    }

    [Fact]
    public void LongestMatchProtectsCompositeEvenWithoutWholeKey()
    {
        const string input = "か゚かき゚";
        var options = new DegradationOptions();
        var whole = new DegradationEngine(Map("か,蚊\nか゚,可\n゚,丸\nき,木\n可,蚊", new MapLoadOptions { ResolveChains = false })).Convert(input, options);
        Assert.Equal("可蚊き゚", whole.OutputText);
        Assert.Equal(3, whole.Statistics.Tokens);
        Assert.Equal(5, whole.Statistics.Scalars);
        Assert.Equal(2, whole.Statistics.Mapped);
        Assert.Equal("か゚蚊き゚", new DegradationEngine(Map("か,蚊\n゚,丸\nき,木")).Convert(input, options).OutputText);
    }

    [Fact]
    public void NewOutputAdjacencyIsNeverRescanned()
    {
        var engine = new DegradationEngine(Map("🌀,か\nか゚,高"));
        var options = new DegradationOptions { TargetCharacterSet = CharacterSet.Unicode };
        var result = engine.Convert("🌀゚か゚", options);
        Assert.Equal("か゚高", result.OutputText);
        Assert.Equal(3, result.Statistics.Tokens);
        Assert.Equal(2, result.Statistics.Mapped);
        Assert.Equal(1, result.Statistics.Unchanged);
    }

    [Theory]
    [InlineData(UnmappableCharacterAction.Replace, "〓吉")]
    [InlineData(UnmappableCharacterAction.Remove, "吉")]
    public void UnencodableMappedCandidateNeverFallsThrough(UnmappableCharacterAction action, string expected)
    {
        var engine = new DegradationEngine(Map("高,𠂉\n𠂉,吉\n〓,下", new MapLoadOptions { ResolveChains = false }));
        var events = new List<DegradationEvent>();
        var result = engine.Convert("高𠂉", new DegradationOptions
        {
            OutputEncoding = TextEncoding.Cp932, UnmappableAction = action
        }, events.Add);
        Assert.Equal(expected, result.OutputText);
        Assert.Equal("高", events[0].Source);
        Assert.Equal("𠂉", events[0].MappedTo);
        Assert.Equal("CP932不可", events[0].Reason);
        Assert.Equal(-1, events[0].ByteOffset);
        Assert.Equal(2, result.Statistics.Mapped);
        Assert.Equal(1, result.Statistics.Converted);
        Assert.Equal(1, result.Statistics.Removed + result.Statistics.Replaced);
    }

    [Theory]
    [InlineData("")]
    [InlineData("AA")]
    [InlineData("😀")]
    [InlineData("〜")]
    [InlineData("か゚")]
    public void ValidateReplacementBeforeAnyOutput(string replacement)
    {
        using var output = new MemoryStream();
        var options = new DegradationOptions { OutputEncoding = TextEncoding.Cp932, ReplacementCharacter = replacement };
        Assert.Throws<ArgumentException>(() => new DegradationEngine(DegradationMap.Builtin).WriteText("", output, options));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void OnlyExplicitRestrictionsAffectUnicode()
    {
        const string text = "\uFEFFＡe\u0301\u00e9\uE000\u0378\uFFFF\U0010FFFF\0\r\n\r\n\tｱ ";
        var engine = new DegradationEngine(DegradationMap.Builtin);
        Assert.Equal(text, engine.Convert(text, new DegradationOptions { TargetCharacterSet = CharacterSet.Unicode }).OutputText);
        Assert.Equal("〓〓〓〓〓\r\n\r\n\tｱ ", engine.Convert(text.Substring(5), new DegradationOptions()).OutputText);
        foreach (string invalid in new[] { "\uD800", "\uDC00", "\uD800\uD800" })
        {
            Assert.False(CharacterSetValidator.IsToken(invalid));
            var e = Assert.Throws<ConversionException>(() => engine.Convert("𠮷" + invalid, new DegradationOptions()));
            Assert.Equal(4, e.Code);
            Assert.Equal(2, e.Position);
        }
    }

    [Theory]
    [InlineData(TextEncoding.Utf8, "EF-BB-BF", 0)]
    [InlineData(TextEncoding.Utf8, "41-C0-80", 1)]
    [InlineData(TextEncoding.Utf8, "E0-80-80", 0)]
    [InlineData(TextEncoding.Utf8, "41-ED-A0-80", 1)]
    [InlineData(TextEncoding.Utf8, "F0-80-80-80", 0)]
    [InlineData(TextEncoding.Utf8, "F4-90-80-80", 0)]
    [InlineData(TextEncoding.Utf8, "41-F0-90-80", 1)]
    [InlineData(TextEncoding.Utf8Bom, "EF-BB", 0)]
    [InlineData(TextEncoding.Utf8Bom, "EF-BB-BF-80", 3)]
    [InlineData(TextEncoding.Cp932, "41-81", 1)]
    [InlineData(TextEncoding.Cp932, "41-85-40", 1)]
    [InlineData(TextEncoding.Cp932, "81-30", 0)]
    public void RejectInvalidBytesEvenForRemove(TextEncoding encoding, string hex, int position)
    {
        using var input = new MemoryStream(hex.Split('-').Select(v => Convert.ToByte(v, 16)).ToArray());
        var stats = new DegradationStatistics();
        var options = new DegradationOptions { BufferSize = 1, UnmappableAction = UnmappableCharacterAction.Remove };
        var e = Assert.Throws<ConversionException>(() => new DegradationEngine(DegradationMap.Builtin)
            .Convert(input, Stream.Null, encoding, options, statistics: stats));
        Assert.Equal(4, e.Code);
        Assert.Equal(position, e.Position);
        Assert.Equal(1, stats.Errors);
    }

    [Fact]
    public void AllShortReadBoundariesPreserveOffsetsAndLineEndings()
    {
        var engine = new DegradationEngine(DegradationMap.Builtin);
        byte[] bytes = Csv("か゚𠮷\r\nか髙\r﨑\n😀");
        for (int size = 1; size <= bytes.Length; size++)
        {
            using var source = new MemoryStream(bytes);
            using var output = new MemoryStream();
            var events = new List<DegradationEvent>();
            var stats = engine.Convert(source, output, TextEncoding.Utf8Bom, new DegradationOptions { BufferSize = size }, events.Add);
            Assert.Equal(Csv("か゚吉\r\nか高\r崎\n〓"), output.ToArray());
            Assert.Equal(10, stats.Tokens);
            Assert.Equal(11, stats.Scalars);
            Assert.Equal(new long[] { 1, 2, 3, 4 }, events.Select(x => x.Line));
            Assert.Equal(new long[] { 2, 2, 1, 1 }, events.Select(x => x.Column));
            Assert.Equal(new long[] { 2, 7, 9, 11 }, events.Select(x => x.Offset));
            Assert.Equal(new long[] { 9, 18, 22, 26 }, events.Select(x => x.ByteOffset));
        }
    }

    [Theory]
    [InlineData(TextEncoding.Cp932)]
    [InlineData(TextEncoding.Utf8)]
    [InlineData(TextEncoding.Utf8Bom)]
    public void EmptyFilesBomAndWindowsRoundTrip(TextEncoding encoding)
    {
        var engine = new DegradationEngine(DegradationMap.Builtin);
        var options = new DegradationOptions { BufferSize = 1, OutputEncoding = encoding, TargetCharacterSet = CharacterSet.Unicode };
        using var output = new MemoryStream();
        engine.WriteText("", output, options);
        Assert.Equal(encoding == TextEncoding.Utf8Bom ? 3 : 0, output.Length);
        string body = encoding == TextEncoding.Utf8Bom ? "\uFEFFＡ" : "Ａ";
        using var input = new MemoryStream();
        TextCodec.Write(input, body + "髙\r\n", encoding);
        input.Position = 0;
        output.SetLength(0);
        engine.Convert(input, output, encoding, options);
        output.Position = 0;
        Assert.Equal(body + "高\r\n", TextCodec.Read(output, encoding));
    }

    [Fact]
    public async Task ConcurrentConversionsKeepStateIndependent()
    {
        var engine = new DegradationEngine(DegradationMap.Builtin);
        byte[] bytes = Encoding.UTF8.GetBytes(new string('か', 65535) + "か゚𠮷");
        await Task.WhenAll(Enumerable.Range(1, 8).Select(async size =>
        {
            using var input = new MemoryStream(bytes);
            using var output = new MemoryStream();
            var s = await engine.ConvertAsync(input, output, TextEncoding.Utf8, new DegradationOptions { BufferSize = size });
            Assert.Equal(65537, s.Tokens);
            Assert.Equal(1, s.Converted);
            Assert.Equal(Csv(new string('か', 65535) + "か゚吉"), output.ToArray());
        }));
    }

    [Fact]
    public void CommonAndNonJisTargetsAreAllowedWithExpectedWarnings()
    {
        var commonOk = DegradationMap.Validate(Csv("髙,A\n﨑,ｱ\n𠮷,\t\n㈱,(株)\n　, \n"), false);
        Assert.Empty(commonOk.Errors);
        Assert.Empty(commonOk.Warnings);
        Assert.NotNull(commonOk.Map);
        Assert.Equal(5, commonOk.Map.Entries.Count);

        var nonJisWarn = DegradationMap.Validate(Csv("髙,高\n😀,😀\n﨑,\u2003\n"), false);
        Assert.Empty(nonJisWarn.Errors);
        Assert.NotNull(nonJisWarn.Map);
        Assert.Contains(nonJisWarn.Warnings, w => w.Contains("U+1F600") && w.Contains("JIS X 0213・共通許容外"));
        Assert.Contains(nonJisWarn.Warnings, w => w.Contains("U+2003") && w.Contains("JIS X 0213・共通許容外"));
    }

    [Fact]
    public void MultiScalarSourceLongestMatchAndNonRecursive()
    {
        var map = Map(string.Join("\n", new[]
        {
            "ｶ,カ",
            "ｶﾞ,ガ",
            "カ\u3099,ガ",
            "ガ,か",
            "ﾊ,ハ",
            "ﾊﾟ,パ",
            "ハ\u309A,パ",
            "カ,け",
            "A,甲",
            "AB,乙",
            "ABC,丙",
            "𠮷\u3099,吉"
        }), new MapLoadOptions { ResolveChains = false });
        Assert.Equal(3, map.MaxSourceScalars);

        var engine = new DegradationEngine(map);
        var opt = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213, OutputEncoding = TextEncoding.Utf8 };

        // ｶﾞ -> ガ (longest match, non-recursive: not か)
        var r1 = engine.Convert("ｶﾞｶｱｶﾟカ\u3099ガﾊﾟハ\u309Aﾊｶ", opt);
        Assert.Equal("ガカｱカﾟガかパパハカ", r1.OutputText);
        Assert.Equal(11, r1.Statistics.Tokens);
        Assert.Equal(15, r1.Statistics.Scalars); // ｶﾞ(2)+ｶ(1)+ｱ(1)+ｶ(1)+ﾟ(1)+カ+3099(2)+ガ(1)+ﾊﾟ(2)+ハ+309A(2)+ﾊ(1)+ｶ(1) = 15

        // JIS composite カ゚ (U+30AB U+309A) is protected even though カ->け exists
        var rComp = engine.Convert("カ\u309Aカ", opt);
        Assert.Equal("カ\u309Aけ", rComp.OutputText);
        Assert.Equal(2, rComp.Statistics.Tokens);
        Assert.Equal(3, rComp.Statistics.Scalars);

        // 3-scalar prefix competition & backtrack + supplementary multi-scalar
        var r3 = engine.Convert("ABCDABD𠮷\u3099", opt);
        Assert.Equal("丙D乙D吉", r3.OutputText);
        Assert.Equal(5, r3.Statistics.Tokens);
        Assert.Equal(9, r3.Statistics.Scalars);
    }

    [Fact]
    public void MultiScalarTargetOneToManyAndOutputValidation()
    {
        var map = Map("㈱,(株)\n亜,A𠂉\n");
        var engine = new DegradationEngine(map);

        // ㈱ -> (株) succeeds under jis0208 + cp932
        var ok = engine.Convert("㈱", new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208, OutputEncoding = TextEncoding.Cp932 });
        Assert.Equal("(株)", ok.OutputText);
        Assert.Equal(1, ok.Statistics.Tokens);
        Assert.Equal(1, ok.Statistics.Mapped);
        Assert.Equal(1, ok.Statistics.Converted);

        // 亜 -> A𠂉 fails jis0208 (𠂉 is level 4) -> replace / remove / abort
        var rep = engine.Convert("亜", new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208, UnmappableAction = UnmappableCharacterAction.Replace });
        Assert.Equal("〓", rep.OutputText);
        Assert.Equal(1, rep.Statistics.Replaced);

        var rem = engine.Convert("亜", new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208, UnmappableAction = UnmappableCharacterAction.Remove });
        Assert.Equal("", rem.OutputText);
        Assert.Equal(1, rem.Statistics.Removed);

        Assert.Throws<ConversionException>(() =>
            engine.Convert("亜", new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208, UnmappableAction = UnmappableCharacterAction.Abort }));

        // 亜 -> A𠂉 fails jis0213 + cp932 (𠂉 not CP932), succeeds jis0213 + utf8
        var cpFail = engine.Convert("亜", new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213, OutputEncoding = TextEncoding.Cp932 });
        Assert.Equal("〓", cpFail.OutputText);
        var utfOk = engine.Convert("亜", new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213, OutputEncoding = TextEncoding.Utf8 });
        Assert.Equal("A𠂉", utfOk.OutputText);
    }

    [Fact]
    public void WhitespaceToWhitespaceDegradation()
    {
        var map = Map("　, \n  , \n\t, \n\t\t, \n\u00A0, \n");
        var engine = new DegradationEngine(map);
        var opt = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208, OutputEncoding = TextEncoding.Cp932 };
        var res = engine.Convert("a　b  c\td\t\te\u00A0f", opt);
        Assert.Equal("a b c d e f", res.OutputText);
        Assert.Equal(11, res.Statistics.Tokens);
        Assert.Equal(13, res.Statistics.Scalars);
        Assert.Equal(5, res.Statistics.Converted);

        // Reverse: halfwidth space -> fullwidth space
        var rev = new DegradationEngine(Map(" ,　\n")).Convert("a b", opt);
        Assert.Equal("a　b", rev.OutputText);
    }

    [Fact]
    public async Task MultiScalarBufferBoundariesAndConcurrency()
    {
        var map = Map("ｶ,カ\nｶﾞ,ガ\nﾊﾟ,パ\nカ\u3099,ガ\n㈱,(株)\n髙,高\n");
        var engine = new DegradationEngine(map);
        var optUtf8 = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213, OutputEncoding = TextEncoding.Utf8 };
        byte[] utf8Input = Encoding.UTF8.GetBytes("ｶﾞ\r\nカ\u3099か゚㈱ｶ");

        byte[] expectedBytes = null;
        long[] expectedOffsets = null;
        for (int buf = 1; buf <= utf8Input.Length + 2; buf++)
        {
            optUtf8.BufferSize = buf;
            using var src = new MemoryStream(utf8Input);
            using var dst = new MemoryStream();
            var offsets = new List<long>();
            engine.Convert(src, dst, TextEncoding.Utf8, optUtf8, e => offsets.Add(e.ByteOffset));
            if (expectedBytes == null) { expectedBytes = dst.ToArray(); expectedOffsets = offsets.ToArray(); }
            else
            {
                Assert.Equal(expectedBytes, dst.ToArray());
                Assert.Equal(expectedOffsets, offsets.ToArray());
            }
        }
        Assert.Equal("ガ\r\nガか゚(株)カ", Encoding.UTF8.GetString(expectedBytes));

        // CP932 buffer boundaries: B6 DE (ｶﾞ), CA DF (ﾊﾟ), EE E0 (髙), B6 (ｶ at EOF)
        byte[] cpInput = new byte[] { 0xB6, 0xDE, 0xCA, 0xDF, 0xEE, 0xE0, 0xB6 };
        var optCp = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208, OutputEncoding = TextEncoding.Cp932 };
        byte[] expectedCp = null;
        for (int buf = 1; buf <= cpInput.Length + 2; buf++)
        {
            optCp.BufferSize = buf;
            using var src = new MemoryStream(cpInput);
            using var dst = new MemoryStream();
            engine.Convert(src, dst, TextEncoding.Cp932, optCp);
            if (expectedCp == null) expectedCp = dst.ToArray();
            else Assert.Equal(expectedCp, dst.ToArray());
        }
        Assert.Equal("ガパ高カ", TextCodec.Read(new MemoryStream(expectedCp), TextEncoding.Cp932));

        // Invalid UTF-8 byte during lookahead after ｶ -> ConversionException(4)
        byte[] badUtf8 = Encoding.UTF8.GetBytes("ｶ").Concat(new byte[] { 0xFF }).ToArray();
        var ex = Assert.Throws<ConversionException>(() =>
        {
            using var src = new MemoryStream(badUtf8);
            using var dst = new MemoryStream();
            engine.Convert(src, dst, TextEncoding.Utf8, new DegradationOptions());
        });
        Assert.Equal(4, ex.Code);

        // Concurrent ConvertAsync safety
        var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            using var src = new MemoryStream(utf8Input);
            using var dst = new MemoryStream();
            await engine.ConvertAsync(src, dst, TextEncoding.Utf8, new DegradationOptions { OutputEncoding = TextEncoding.Utf8 });
            Assert.Equal(expectedBytes, dst.ToArray());
        })).ToArray();
        await Task.WhenAll(tasks);
    }

    [Fact]
    public void SingleScalarFastPathMatchesMultiScalarPath()
    {
        var single = DegradationMap.Builtin;
        Assert.Equal(1, single.MaxSourceScalars);
        var multi = Map("髙,高\n﨑,崎\n𠮷,吉\nZZ,Z\n");
        Assert.Equal(2, multi.MaxSourceScalars);

        string sample = "あいう髙﨑𠮷😀か゚か\r\nA\nB\rC";
        foreach (var enc in new[] { TextEncoding.Utf8, TextEncoding.Cp932 })
        {
            var opt = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213, OutputEncoding = enc };
            var ev1 = new List<string>();
            var ev2 = new List<string>();
            using var s1 = new MemoryStream(Encoding.UTF8.GetBytes(sample));
            using var o1 = new MemoryStream();
            var st1 = new DegradationEngine(single).Convert(s1, o1, TextEncoding.Utf8, opt,
                e => ev1.Add($"{e.Line}:{e.Column}:{e.Offset}:{e.ByteOffset}:{e.Source}:{e.MappedTo}:{e.Output}:{e.Type}:{e.Reason}"));
            using var s2 = new MemoryStream(Encoding.UTF8.GetBytes(sample));
            using var o2 = new MemoryStream();
            var st2 = new DegradationEngine(multi).Convert(s2, o2, TextEncoding.Utf8, opt,
                e => ev2.Add($"{e.Line}:{e.Column}:{e.Offset}:{e.ByteOffset}:{e.Source}:{e.MappedTo}:{e.Output}:{e.Type}:{e.Reason}"));
            Assert.Equal(o1.ToArray(), o2.ToArray());
            Assert.Equal(st1.Tokens, st2.Tokens);
            Assert.Equal(st1.Scalars, st2.Scalars);
            Assert.Equal(st1.Unchanged, st2.Unchanged);
            Assert.Equal(st1.Mapped, st2.Mapped);
            Assert.Equal(st1.Converted, st2.Converted);
            Assert.Equal(st1.Replaced, st2.Replaced);
            Assert.Equal(ev1, ev2);
        }
    }

    [Fact]
    public void ConversionLogOptimizedOutputMatchesExactFormat()
    {
        var map = Map("\"=\"\"\",高\n");
        var engine = new DegradationEngine(map);
        var opt = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213, OutputEncoding = TextEncoding.Utf8 };
        using var csvStream = new MemoryStream();
        using (var log = new ConversionLog(csvStream, true, excelSafe: true))
        {
            var res = engine.Convert("=\"😀", opt, e => log.Detail("=in.txt", e));
            log.Summary("rt", "0.2.0", "cond", map, "=in.txt", "out.txt", -1, TimeSpan.FromMilliseconds(12), "OK", res.Statistics);
        }
        string csvText = Encoding.UTF8.GetString(csvStream.ToArray());
        Assert.Contains("\"Detail\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"'=in.txt\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"1\",\"1\",\"0\",\"'-1\",\"'=\"\"\",\"U+003D U+0022\",\"高\",\"U+9AD8\",\"高\",\"U+9AD8\",\"Converted\",\"マップ\",\"1\"", csvText);
        Assert.Contains("\"Summary\"", csvText);
        Assert.Contains("\"'-1\",\"12\",\"OK\"", csvText);

        using var txtStream = new MemoryStream();
        using (var log = new ConversionLog(txtStream, false, excelSafe: false))
        {
            engine.Convert("😀", opt, e => log.Detail("a\tb", e));
        }
        string txtText = Encoding.UTF8.GetString(txtStream.ToArray());
        Assert.Contains("Kind=Detail  Input=a\\tb  Line=1  Column=1  Offset=0  ByteOffset=-1  Source=😀  SourceCode=U+1F600  MappedCode=  Actual=〓  ActualCode=U+3013  Type=Replaced  Reason=文字集合外  Count=1", txtText);
    }

    [Fact]
    public void BufferDirectFastPathParityAndAbortCoordinates()
    {
        // Mix ASCII bulk, mapped ASCII, 2-byte/3-byte/4-byte UTF-8, JIS composite, CRLF/LF/CR, and unmappable emoji.
        var map = Map("A,Ａ\n髙,高\n𠮷,吉\nｶﾞ,ガ\n");
        var engine = new DegradationEngine(map);
        string text = "hello,world!A\r\nline2:é£髙𠮷😀か゚\nline3\rline4";
        byte[] utf8 = Encoding.UTF8.GetBytes(text);

        foreach (var action in new[] { UnmappableCharacterAction.Replace, UnmappableCharacterAction.Remove })
        {
            foreach (var outEnc in new[] { TextEncoding.Utf8, TextEncoding.Cp932 })
            {
                foreach (int bufSize in new[] { 1, 2, 3, 7, 65536 })
                {
                    var opt = new DegradationOptions
                    {
                        TargetCharacterSet = CharacterSet.JisX0213,
                        OutputEncoding = outEnc,
                        UnmappableAction = action,
                        BufferSize = bufSize
                    };
                    using var s1 = new MemoryStream(utf8);
                    using var o1 = new MemoryStream();
                    var stFast = engine.Convert(s1, o1, TextEncoding.Utf8, opt, detail: null);

                    using var s2 = new MemoryStream(utf8);
                    using var o2 = new MemoryStream();
                    var stSlow = engine.Convert(s2, o2, TextEncoding.Utf8, opt, detail: _ => { });

                    Assert.Equal(o2.ToArray(), o1.ToArray());
                    Assert.Equal(stSlow.Tokens, stFast.Tokens);
                    Assert.Equal(stSlow.Scalars, stFast.Scalars);
                    Assert.Equal(stSlow.Mapped, stFast.Mapped);
                    Assert.Equal(stSlow.Unchanged, stFast.Unchanged);
                    Assert.Equal(stSlow.Converted, stFast.Converted);
                    Assert.Equal(stSlow.Replaced, stFast.Replaced);
                    Assert.Equal(stSlow.Removed, stFast.Removed);
                }
            }
        }

        // Verify exact Line/Column/UTF-16 Offset in Abort exception after ASCII bulk + CRLF + 4-byte UTF-8 surrogate pair.
        var abortOpt = new DegradationOptions
        {
            TargetCharacterSet = CharacterSet.JisX0213,
            OutputEncoding = TextEncoding.Utf8,
            UnmappableAction = UnmappableCharacterAction.Abort
        };
        var exFast = Assert.Throws<ConversionException>(() =>
        {
            using var s = new MemoryStream(utf8);
            using var o = new MemoryStream();
            engine.Convert(s, o, TextEncoding.Utf8, abortOpt, detail: null);
        });
        var exSlow = Assert.Throws<ConversionException>(() =>
        {
            using var s = new MemoryStream(utf8);
            using var o = new MemoryStream();
            engine.Convert(s, o, TextEncoding.Utf8, abortOpt, detail: _ => { });
        });
        Assert.Equal(5, exFast.Code);
        Assert.Equal(exSlow.Position, exFast.Position);
        Assert.Equal(exSlow.Message, exFast.Message);
    }

    [Fact]
    public void ConversionLogTailCacheAndEdgeNumbers()
    {
        var map = DegradationMap.Builtin;
        var engine = new DegradationEngine(map);
        var opt = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213, OutputEncoding = TextEncoding.Utf8 };
        using var stream = new MemoryStream();
        using (var log = new ConversionLog(stream, csv: true, excelSafe: true))
        {
            // Repeated detail events exercise csvTailCache hits.
            var res = engine.Convert("髙𠮷😀髙𠮷😀", opt, e => log.Detail("in.txt", e));
            log.Summary("rt", "0.2.1", "cond", map, "in.txt", "out.txt", long.MinValue, TimeSpan.Zero, "OK", res.Statistics);
        }
        string csvText = Encoding.UTF8.GetString(stream.ToArray());
        Assert.Contains("\"'-9223372036854775808\",\"0\",\"OK\"", csvText);
        string[] lines = csvText.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(8, lines.Length); // header + 6 details + 1 summary
        Assert.Contains("\"1\",\"1\",\"0\",\"'-1\",\"髙\",\"U+9AD9\",\"高\",\"U+9AD8\",\"高\",\"U+9AD8\",\"Converted\",\"マップ\",\"1\"", lines[1]);
        Assert.Contains("\"1\",\"4\",\"5\",\"'-1\",\"髙\",\"U+9AD9\",\"高\",\"U+9AD8\",\"高\",\"U+9AD8\",\"Converted\",\"マップ\",\"1\"", lines[4]);
    }
}
