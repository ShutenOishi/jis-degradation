using System;
using System.IO;
using System.Text;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public sealed class CoreLogTests
{
    const string Label = "=1,\"合成\"";
    static string BuildLog(bool csv, bool safe)
    {
        var map = DegradationMap.Validate(Encoding.UTF8.GetBytes("\uFEFF=,等\n𠮷,吉\n\"\n\",改"), false).Map;
        using var stream = new MemoryStream();
        using (var log = new ConversionLog(stream, csv, safe))
        {
            var result = new DegradationEngine(map).Convert("=𠮷\n😀か゚", new DegradationOptions(), e => log.Detail(Label, e));
            log.Summary("host", "test", "conditions", map, Label, "+destination", 12,
                TimeSpan.FromMilliseconds(10), "DryRun", result.Statistics);
        }
        Assert.True(stream.CanRead);
        stream.Position = 0;
        return TextCodec.Read(stream, TextEncoding.Utf8Bom);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CsvEscapesFieldsAndPreservesUnambiguousCodepoints(bool safe)
    {
        string csv = BuildLog(true, safe);
        string prefix = safe ? "'" : "";
        Assert.Contains("\"" + prefix + "=1,\"\"合成\"\"\"", csv);
        Assert.Contains("\"" + prefix + "+destination\"", csv);
        Assert.Contains("\"" + prefix + "=\",\"U+003D\"", csv);
        Assert.Contains("\"" + prefix + "\n\",\"U+000A\"", csv);
        Assert.Contains("\"𠮷\",\"U+20BB7\",\"吉\",\"U+5409\"", csv);
        Assert.Contains("\"😀\",\"U+1F600\",\"\",\"\",\"〓\",\"U+3013\",\"Replaced\"", csv);
        Assert.Contains("\"DryRun\",\"5\",\"6\",\"1\",\"3\",\"3\",\"1\",\"0\",\"0\"", csv);
    }

    [Fact]
    public void TextDetailsEscapeControlCharactersAndCountOnlyChanges()
    {
        string text = BuildLog(false, false);
        string[] lines = text.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.Contains("Source=\\n", lines[2]);
        Assert.Contains("Line=2  Column=1  Offset=4  ByteOffset=-1", lines[3]);
        Assert.Contains("Kind=Summary", lines[4]);
        Assert.Contains("Tokens=5  Scalars=6  Unchanged=1  Mapped=3  Converted=3  Replaced=1", lines[4]);
        Assert.DoesNotContain("か゚", text);
    }

    [Fact]
    public void FailedDiagnosticFlushIsObservable()
    {
        using var stream = new FailingOutput();
        var writer = new ConversionLog(stream, true);
        Assert.Throws<IOException>(() => writer.Dispose());
    }

    sealed class FailingOutput : MemoryStream
    {
        public override void Write(byte[] bytes, int offset, int count) => throw new IOException("模擬ログ出力障害");
#if NET10_0_OR_GREATER
        public override void Write(ReadOnlySpan<byte> bytes) => throw new IOException("模擬ログ出力障害");
#endif
    }
}
