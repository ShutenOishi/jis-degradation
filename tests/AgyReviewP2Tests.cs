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

        using (var sOut = new MemoryStream())
        using (var sErr = new StringWriter())
        {
            int scanCode = Runner.Run(
                new[] { "scan", "--no-profile", "--input-dir", inDir, "--recursive", "--continue-on-error", "--on-unmappable", "abort", "--summary-json", scanJson },
                Stream.Null, sOut, sErr);
            Assert.NotEqual(0, scanCode);
        }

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

        using (var cOut = new MemoryStream())
        using (var cErr = new StringWriter())
        {
            int convCode = Runner.Run(
                new[] { "convert", "--no-profile", "--input-dir", inDir, "--recursive", "--continue-on-error", "--output-dir", outDir2, "--on-unmappable", "abort", "--summary-json", rerunJson },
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
    public void RerunFailed_FromOverwriteSummary_PreservesSubdirStructureWithoutCollision()
    {
        string inDir = Path.Combine(dir, "ow-in");
        string subA = Path.Combine(inDir, "a");
        string subB = Path.Combine(inDir, "b", "nested");
        string outDir = Path.Combine(dir, "ow-out");
        string owJson = Path.Combine(dir, "ow-summary.json");
        Directory.CreateDirectory(subA);
        Directory.CreateDirectory(subB);

        File.WriteAllText(Path.Combine(subA, "dup.txt"), "髙😀", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(subB, "dup.txt"), "𠮷😀", new UTF8Encoding(false));

        using (var cOut = new MemoryStream())
        using (var cErr = new StringWriter())
        {
            int convCode = Runner.Run(
                new[] { "convert", "--no-profile", "--input-dir", inDir, "--recursive", "--overwrite", "--no-backup", "--continue-on-error", "--on-unmappable", "abort", "--summary-json", owJson },
                Stream.Null, cOut, cErr);
            Assert.Equal(7, convCode);
        }

        using (var rOut = new MemoryStream())
        using (var rErr = new StringWriter())
        {
            int rerunCode = Runner.Run(
                new[] { "convert", "--no-profile", "--rerun-failed", owJson, "--output-dir", outDir, "--on-unmappable", "replace" },
                Stream.Null, rOut, rErr);
            Assert.Equal(1, rerunCode);
        }
        Assert.True(File.Exists(Path.Combine(outDir, "a", "dup.txt")));
        Assert.True(File.Exists(Path.Combine(outDir, "b", "nested", "dup.txt")));
        Assert.Equal("高〓", File.ReadAllText(Path.Combine(outDir, "a", "dup.txt"), new UTF8Encoding(false)));
        Assert.Equal("吉〓", File.ReadAllText(Path.Combine(outDir, "b", "nested", "dup.txt"), new UTF8Encoding(false)));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData(@"..\..\outside.txt")]
    [InlineData("./sub/file.txt")]
    [InlineData("sub//file.txt")]
    [InlineData("C:file.txt")]
    [InlineData("")]
    public void BatchPlanner_RejectsUnsafeExplicitRelativePaths(string badRelPath)
    {
        string inFile = Path.Combine(dir, "input.txt");
        File.WriteAllText(inFile, "abc", new UTF8Encoding(false));
        string outDir = Path.Combine(dir, "safe-out");

        var opts = new BatchConversionOptions
        {
            Inputs = new[] { inFile },
            OutputDirectory = outDir,
            ExplicitRelativePaths = new[] { badRelPath }
        };
        Assert.Throws<ArgumentException>(() => BatchPlanner.Plan(opts));
    }

    [Fact]
    public void RerunFailed_RejectsTraversalSegmentsInSummaryJson()
    {
        string sub = Path.Combine(dir, "sub");
        Directory.CreateDirectory(sub);
        string realFile = Path.Combine(sub, "f.txt");
        File.WriteAllText(realFile, "😀", new UTF8Encoding(false));
        string traversalPath = Path.Combine(sub, "..", "sub", "f.txt");
        string craftedJson = Path.Combine(dir, "crafted.json");
        string outDir = Path.Combine(dir, "crafted-out");

        string escaped = traversalPath.Replace("\\", "\\\\");
        File.WriteAllText(craftedJson,
            "{\"version\":1,\"files\":[{\"path\":\"" + escaped + "\",\"destination\":\"" + escaped + "\",\"result\":\"Failed 5\",\"success\":false}]}",
            new UTF8Encoding(false));

        using var rOut = new MemoryStream();
        using var rErr = new StringWriter();
        int code = Runner.Run(
            new[] { "convert", "--no-profile", "--rerun-failed", craftedJson, "--output-dir", outDir },
            Stream.Null, rOut, rErr);
        Assert.Equal(2, code);
        Assert.False(File.Exists(Path.Combine(outDir, "f.txt")));
    }

    [Fact]
    public void PdfReport_CompressesEmbeddedFontWithFlateDecode()
    {
        using var ms = new MemoryStream();
        PdfReport.Write(ms, new Report());
        byte[] bytes = ms.ToArray();
        string headerText = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 32768));
        Assert.Contains("/Filter /FlateDecode", headerText);
        Assert.True(bytes.Length < 3_500_000, $"Expected compressed PDF < 3.5MB, actual {bytes.Length}");
    }

    [Fact]
    public void SharedJsonParser_RoundTripsProfileAndUiState_AndRejectsNonRfc8259Whitespace()
    {
        var profile = new ConversionProfile { Map = @"C:\tmp\a""b\map.csv", Replacement = "？", Jobs = 4 };
        string profileJson = profile.ToJson();
        var parsedProfile = ConversionProfile.Parse(profileJson);
        Assert.Equal(@"C:\tmp\a""b\map.csv", parsedProfile.Map);
        Assert.Equal("？", parsedProfile.Replacement);
        Assert.Equal(4, parsedProfile.Jobs);

        var ui = new GuiUiState { FontSize = 14 };
        ui.RecentMaps.Add(@"C:\tmp\a""b\map.csv");
        var parsedUi = GuiUiState.Parse(ui.ToJson());
        Assert.Equal(14, parsedUi.FontSize);
        Assert.Single(parsedUi.RecentMaps);
        Assert.Equal(@"C:\tmp\a""b\map.csv", parsedUi.RecentMaps[0]);

        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\u00A0\"version\": 2}"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\u3000\"version\": 2}"));
    }

    [Fact]
    public void Scan_WritesSummaryJsonLast_RecordingExitCode8WhenSuggestMapCsvFails()
    {
        string inFile = Path.Combine(dir, "in-s.txt");
        string suggestCsv = Path.Combine(dir, "existing-suggest.csv");
        string summaryJson = Path.Combine(dir, "scan-exit8.json");
        File.WriteAllText(inFile, "😀", new UTF8Encoding(false));
        File.WriteAllText(suggestCsv, "existing", new UTF8Encoding(false));

        using var sOut = new MemoryStream();
        using var sErr = new StringWriter();
        int code = Runner.Run(
            new[] { "scan", "--no-profile", "--input", inFile, "--suggest-map-csv", suggestCsv, "--summary-json", summaryJson },
            Stream.Null, sOut, sErr);
        Assert.Equal(8, code);
        string json = File.ReadAllText(summaryJson, new UTF8Encoding(false));
        Assert.Contains("\"exitCode\": 8", json);
    }
}
