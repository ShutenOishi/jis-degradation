using System;
using System.IO;
using System.Text;
using JisDegradation.CommandLine;
using JisDegradation.Core;
using JisDegradation.Reporting;
using Xunit;

namespace JisDegradation.Tests;

public class AgyReviewP2Tests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "jisdeg-p2-" + Guid.NewGuid().ToString("N"));

    public AgyReviewP2Tests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public void RerunFailed_PreservesRecursiveDirectoryStructure_WhenSameFilenamesExistInSubdirs()
    {
        string inDir = Path.Combine(dir, "in");
        string subA = Path.Combine(inDir, "a");
        string subB = Path.Combine(inDir, "b", "nested");
        string outDir = Path.Combine(dir, "out");
        string outDir2 = Path.Combine(dir, "out2");
        string scanJson = Path.Combine(dir, "scan-summary.json");
        string rerunJson = Path.Combine(dir, "rerun-summary.json");
        Directory.CreateDirectory(subA);
        Directory.CreateDirectory(subB);

        File.WriteAllText(Path.Combine(subA, "dup.txt"), "髙😀", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(subB, "dup.txt"), "𠮷😀", new UTF8Encoding(false));

        // 1) Scan recursive -> both fail with exit 5 because --on-unmappable abort
        using (var sOut = new MemoryStream())
        using (var sErr = new StringWriter())
        {
            int scanCode = Runner.Run(
                new[] { "scan", "--no-profile", "--input-dir", inDir, "--recursive", "--on-unmappable", "abort", "--summary-json", scanJson },
                Stream.Null, sOut, sErr);
            Assert.NotEqual(0, scanCode);
        }

        // 2) Rerun from scan summary into outDir with replace: must preserve a/dup.txt and b/nested/dup.txt without collision
        using (var rOut = new MemoryStream())
        using (var rErr = new StringWriter())
        {
            int rerunCode = Runner.Run(
                new[] { "convert", "--no-profile", "--rerun-failed", scanJson, "--output-dir", outDir, "--on-unmappable", "replace" },
                Stream.Null, rOut, rErr);
            Assert.Equal(1, rerunCode);
        }
        Assert.True(File.Exists(Path.Combine(outDir, "a", "dup.txt")));
        Assert.True(File.Exists(Path.Combine(outDir, "b", "nested", "dup.txt")));
        Assert.Equal("高〓", File.ReadAllText(Path.Combine(outDir, "a", "dup.txt"), new UTF8Encoding(false)));
        Assert.Equal("吉〓", File.ReadAllText(Path.Combine(outDir, "b", "nested", "dup.txt"), new UTF8Encoding(false)));

        // 3) Convert recursive abort -> rerun into outDir2 using destination suffix
        using (var cOut = new MemoryStream())
        using (var cErr = new StringWriter())
        {
            int convCode = Runner.Run(
                new[] { "convert", "--no-profile", "--input-dir", inDir, "--recursive", "--output-dir", outDir2, "--on-unmappable", "abort", "--summary-json", rerunJson },
                Stream.Null, cOut, cErr);
            Assert.NotEqual(0, convCode);
        }
        using (var r2Out = new MemoryStream())
        using (var r2Err = new StringWriter())
        {
            int rerun2Code = Runner.Run(
                new[] { "convert", "--no-profile", "--rerun-failed", rerunJson, "--output-dir", outDir2, "--on-unmappable", "replace" },
                Stream.Null, r2Out, r2Err);
            Assert.Equal(1, rerun2Code);
        }
        Assert.True(File.Exists(Path.Combine(outDir2, "a", "dup.txt")));
        Assert.True(File.Exists(Path.Combine(outDir2, "b", "nested", "dup.txt")));
    }

    [Fact]
    public void PdfReport_CompressesEmbeddedFontWithFlateDecode()
    {
        using var ms = new MemoryStream();
        PdfReport.Write(ms, new Report { Title = "文字縮退レポート" });
        byte[] bytes = ms.ToArray();
        string headerText = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 32768));
        Assert.Contains("/Filter /FlateDecode", headerText);
        // Compressed font + PDF should be well below raw ~4.7MB font size
        Assert.True(bytes.Length < 3_000_000, $"Expected compressed PDF < 3MB, actual {bytes.Length}");
    }

    [Fact]
    public void JsonMini_RoundTripsStringsAndFlatObjects()
    {
        string raw = "line1\nline2\t\"q\"\\s";
        string quoted = JsonMini.Quote(raw);
        int idx = 0;
        Assert.Equal(raw, JsonMini.ReadString(quoted, ref idx, strict: true));

        var parsed = JsonMini.ParseFlatObject("{\"a\": " + quoted + ", \"b\": 42, \"c\": true}");
        Assert.Equal(raw, parsed["a"]);
        Assert.Equal(42, parsed["b"]);
        Assert.Equal(true, parsed["c"]);
    }
}
