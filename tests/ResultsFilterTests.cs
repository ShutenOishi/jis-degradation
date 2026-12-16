using System;
using System.IO;
using System.Text;
using JisDegradation.CommandLine;
using Xunit;

namespace JisDegradation.Tests;

public class ResultsFilterTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "jisdeg-rf-" + Guid.NewGuid().ToString("N"));

    public ResultsFilterTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public void Filter_CapturesRealRunnerOutputIncludingFailedReplacedRemovedAborted()
    {
        string badFile = Path.Combine(dir, "bad.txt");
        File.WriteAllBytes(badFile, new byte[] { 0xFF, 0xFE }); // triggers Failed 4

        string okFile = Path.Combine(dir, "ok.txt");
        File.WriteAllText(okFile, "髙😀", new UTF8Encoding(false));

        string outDir = Path.Combine(dir, "out");
        using var err1 = new StringWriter();
        using var out1 = new MemoryStream();
        int c1 = Runner.Run(
            new[] { "convert", "--no-profile", "--input", okFile, "--input", badFile, "--output-dir", outDir, "--continue-on-error", "--verbose" },
            Stream.Null, out1, err1);
        Assert.Equal(7, c1);

        using var err2 = new StringWriter();
        using var out2 = new MemoryStream();
        int c2 = Runner.Run(
            new[] { "scan", "--no-profile", "--text", "😀", "--on-unmappable", "remove", "--verbose" },
            Stream.Null, out2, err2);
        Assert.Equal(1, c2);

        string combined = err1.ToString() + "\r\n" + err2.ToString();

        string onlyIssues = ResultsLineFilter.Filter(combined, ResultsFilterMode.WarningsAndErrors, out int total, out int changes, out int issues);
        Assert.True(total > 0);
        Assert.True(issues >= 3);
        Assert.True(changes >= issues);
        Assert.Contains("Failed 4", onlyIssues);
        Assert.Contains("Replaced", onlyIssues);
        Assert.Contains("Removed", onlyIssues);
        Assert.DoesNotContain("Converted", onlyIssues);

        string onlyChanges = ResultsLineFilter.Filter(combined, ResultsFilterMode.ChangesAndIssues, out _, out _, out _);
        Assert.Contains("Failed 4", onlyChanges);
        Assert.Contains("Converted", onlyChanges);
    }

    [Fact]
    public void Filter_SummaryMode_ClassifiesUnchangedDegradedReplacedRemovedAccurately()
    {
        string cleanFile = Path.Combine(dir, "clean.txt");
        string degradedFile = Path.Combine(dir, "degraded.txt");
        string replacedFile = Path.Combine(dir, "replaced.txt");
        string removedFile = Path.Combine(dir, "removed.txt");
        File.WriteAllText(cleanFile, "abc", new UTF8Encoding(false));
        File.WriteAllText(degradedFile, "髙", new UTF8Encoding(false));
        File.WriteAllText(replacedFile, "😀", new UTF8Encoding(false));
        File.WriteAllText(removedFile, "😀", new UTF8Encoding(false));

        string outDir = Path.Combine(dir, "out-summary");
        using var errConv = new StringWriter();
        using var outConv = new MemoryStream();
        int c1 = Runner.Run(
            new[] { "convert", "--no-profile", "--input", cleanFile, "--input", degradedFile, "--input", replacedFile, "--output-dir", outDir, "--summary" },
            Stream.Null, outConv, errConv);
        Assert.Equal(1, c1);

        using var errScan = new StringWriter();
        using var outScan = new MemoryStream();
        int c2 = Runner.Run(
            new[] { "scan", "--no-profile", "--input", removedFile, "--on-unmappable", "remove", "--summary" },
            Stream.Null, outScan, errScan);
        Assert.Equal(1, c2);

        string combined = errConv.ToString() + "\r\n" + errScan.ToString();

        string onlyIssues = ResultsLineFilter.Filter(combined, ResultsFilterMode.WarningsAndErrors, out int total, out int changes, out int issues);
        Assert.True(total >= 4);
        Assert.True(changes >= 3);
        Assert.True(issues >= 2);
        Assert.DoesNotContain("clean.txt", onlyIssues);
        Assert.DoesNotContain("degraded.txt", onlyIssues);
        Assert.Contains("replaced.txt", onlyIssues);
        Assert.Contains("removed.txt", onlyIssues);

        string onlyChanges = ResultsLineFilter.Filter(combined, ResultsFilterMode.ChangesAndIssues, out _, out _, out _);
        Assert.DoesNotContain("clean.txt", onlyChanges);
        Assert.Contains("degraded.txt", onlyChanges);
        Assert.Contains("replaced.txt", onlyChanges);
        Assert.Contains("removed.txt", onlyChanges);
    }

    [Fact]
    public void Filter_EmptyOrNoMatches_HandledCleanly()
    {
        string empty = ResultsLineFilter.Filter("", ResultsFilterMode.WarningsAndErrors, out int t0, out int c0, out int i0);
        Assert.Equal("", empty);
        Assert.Equal(0, t0);
        Assert.Equal(0, c0);
        Assert.Equal(0, i0);

        string none = ResultsLineFilter.Filter("プロファイル読込: test.json", ResultsFilterMode.WarningsAndErrors, out int t1, out _, out int i1);
        Assert.Equal(1, t1);
        Assert.Equal(0, i1);
        Assert.Equal("（該当する行はありません）", none);
    }
}
