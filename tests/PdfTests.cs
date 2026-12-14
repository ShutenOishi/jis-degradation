using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using JisDegradation.Core;
using JisDegradation.Reporting;
using Xunit;

namespace JisDegradation.Tests;

public sealed class PdfTests
{
    [Fact]
    public void ReportPreservesSearchableJisSequencesAndBoundsDetails()
    {
        var report = new Report { Map = DegradationMap.Builtin.Version, DetailLimit = 40 };
        var result = new DegradationEngine(DegradationMap.Builtin).Convert(
            "𠮷か゚𠀋" + new string('髙', 45),
            new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208 },
            e => report.AddDetail("合成データ", e));
        report.Files.Add(new ReportFile { Success = true, Path = "合成データ", Statistics = result.Statistics });
        Assert.Equal(8L, report.Omitted);

        using var output = new MemoryStream();
        PdfReport.Write(output, report);
        Assert.True(output.CanWrite);
        string data = Encoding.ASCII.GetString(output.GetBuffer(), 0, (int)output.Length);
        Assert.Contains("/MediaBox [0 0 595 842]", data);
        Assert.Contains("/FontFile2 6 0 R", data);
        Assert.Contains("/ToUnicode 8 0 R", data);
        Assert.True(Regex.Matches(data, @"/Type /Page ").Count >= 2);
        Assert.Contains("> <304B309A>", data);
        Assert.Contains("> <D840DC0B>", data);
        // U+20BB7 is not in BIZ UDGothic. It is printed as its code point.
        Assert.DoesNotContain("> <D842DFB7>", data);
        Assert.EndsWith("%%EOF\n", data);
    }

    [Fact]
    public void PdfWriterDoesNotHideCancellationOrIoFailure()
    {
        using var output = new MemoryStream();
        Assert.Throws<OperationCanceledException>(() => PdfReport.Write(output, new Report(), new CancellationToken(true)));
        Assert.Equal(0L, output.Length);
        using var failing = new FailingStream();
        Assert.Throws<IOException>(() => PdfReport.Write(failing, new Report()));
    }

    private sealed class FailingStream : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (Position > 500) throw new IOException("模擬書込障害");
            base.Write(buffer, offset, count);
        }
    }

    [Fact]
    public void ReportRendersMultiScalarAndWhitespaceDetailsSafely()
    {
        var map = DegradationMap.Validate(Encoding.UTF8.GetBytes("\uFEFFｶﾞ,ガ\nカ\u3099,ガ\n㈱,(株)\n　, \n  , \n"), false).Map;
        var report = new Report { Map = map.Version, DetailLimit = 50 };
        var result = new DegradationEngine(map).Convert(
            "ｶﾞカ\u3099㈱　  ",
            new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0213 },
            e => report.AddDetail("複数スカラー", e));
        report.Files.Add(new ReportFile { Success = true, Path = "複数スカラー", Statistics = result.Statistics });

        using var output = new MemoryStream();
        PdfReport.Write(output, report);
        string data = Encoding.ASCII.GetString(output.GetBuffer(), 0, (int)output.Length);
        Assert.Contains("/MediaBox [0 0 595 842]", data);
        Assert.EndsWith("%%EOF\n", data);
    }
}
