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
    public void SharedJsonParser_RoundTripsProfileAndUiState()
    {
        var profile = new ConversionProfile { MapSource = "external", MapPath = @"C:\tmp\a""b\map.csv", Replacement = "？", Jobs = 4 };
        string profileJson = profile.ToJson();
        var parsedProfile = ConversionProfile.Parse(profileJson);
        Assert.Equal(@"C:\tmp\a""b\map.csv", parsedProfile.MapPath);
        Assert.Equal("？", parsedProfile.Replacement);
        Assert.Equal(4, parsedProfile.Jobs);

        var ui = new GuiUiState { FontSize = 14 };
        ui.RecentMaps.Add(@"C:\tmp\a""b\map.csv");
        var parsedUi = GuiUiState.Parse(ui.ToJson());
        Assert.Equal(14, parsedUi.FontSize);
        Assert.Single(parsedUi.RecentMaps);
        Assert.Equal(@"C:\tmp\a""b\map.csv", parsedUi.RecentMaps[0]);
    }
}
