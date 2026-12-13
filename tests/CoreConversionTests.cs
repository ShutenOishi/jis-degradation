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
    static DegradationMap Map(string body)
    {
        var r = DegradationMap.Validate(Csv(body), false);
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
    [InlineData("髙,高\n😀,😀", false)]
    [InlineData("髙,A", false)]
    [InlineData("髙,ｱ", false)]
    [InlineData("髙,\t", false)]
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
        var r = DegradationMap.Validate(Csv("髙,高\n高,崎\n崎,高\n吉,吉"), false);
        Assert.Empty(r.Errors);
        foreach (string warning in new[] { "自己参照", "連鎖", "循環" })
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
        var whole = new DegradationEngine(Map("か,蚊\nか゚,可\n゚,丸\nき,木\n可,蚊")).Convert(input, options);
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
        var engine = new DegradationEngine(Map("高,𠂉\n𠂉,吉\n〓,下"));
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
}
