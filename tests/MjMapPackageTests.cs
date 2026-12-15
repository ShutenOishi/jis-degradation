using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using JisDegradation.CommandLine;
using Xunit;

namespace JisDegradation.Tests;

public class MjMapPackageTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "data", "mappings", "mj-degradation-1.2.0.csv")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static (int Code, string Output, string Error) RunCli(params string[] args)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var error = new StringWriter();
        int code = Runner.Run(args, input, output, error);
        return (code, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }

    [Fact]
    public void RawCsv_WorksWithValidateMapAndFilterMap()
    {
        string root = FindRepoRoot();
        string rawPath = Path.Combine(root, "data", "mappings", "mj-1.2.0", "mj-degradation-1.2.0-raw.csv");
        Assert.True(File.Exists(rawPath));

        byte[] rawBytes = File.ReadAllBytes(rawPath);
        Assert.True(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF);

        // Default validate-map excludes 10,054 self-refs with warnings -> --strict returns 1
        var defaultStrict = RunCli("validate-map", "--map", rawPath, "--strict");
        Assert.Equal(1, defaultStrict.Code);

        // Hiding excluded self-ref diagnostics makes --strict pass (exit 0)
        var hiddenStrict = RunCli("validate-map", "--map", rawPath, "--hide-excluded-self-ref", "--strict");
        Assert.Equal(0, hiddenStrict.Code);

        // Keeping self-ref succeeds (exit 0) with all 31,677 rows; --strict flags kept self-ref/chain warnings (exit 1)
        var keepNormal = RunCli("validate-map", "--map", rawPath, "--keep-self-ref");
        Assert.Equal(0, keepNormal.Code);
        Assert.Contains("31677", keepNormal.Output);
        var keepStrict = RunCli("validate-map", "--map", rawPath, "--keep-self-ref", "--strict");
        Assert.Equal(1, keepStrict.Code);

        // filter-map with --keep-self-ref preserves self-ref entries
        string tempOut = Path.Combine(Path.GetTempPath(), $"mj_raw_filter_{Guid.NewGuid():N}.csv");
        try
        {
            var filtered = RunCli("filter-map", "--map", rawPath, "--keep-self-ref", "--source-range", "jis0208", "--target-range", "jis0208", "--output", tempOut);
            Assert.Equal(0, filtered.Code);
            string[] lines = File.ReadAllLines(tempOut, Encoding.UTF8);
            Assert.True(lines.Length > 100);
            Assert.Contains(lines.Skip(1), l => l == "々,々");
        }
        finally
        {
            if (File.Exists(tempOut)) File.Delete(tempOut);
        }
    }

    [Fact]
    public void MetadataCsv_IsRejectedByValidateMapAndMatchesDuplicatesReport()
    {
        string root = FindRepoRoot();
        string metaPath = Path.Combine(root, "data", "mappings", "mj-1.2.0", "mj-degradation-1.2.0-metadata.csv");
        string dupPath = Path.Combine(root, "data", "mappings", "mj-1.2.0", "duplicates-report.md");
        Assert.True(File.Exists(metaPath));
        Assert.True(File.Exists(dupPath));

        // 10-column metadata CSV must be rejected by --map with exit code 3
        var res = RunCli("validate-map", "--map", metaPath);
        Assert.Equal(3, res.Code);

        // Parse metadata CSV rows and verify 1-to-1 correspondence with duplicates-report.md
        string[] lines = File.ReadAllLines(metaPath, Encoding.UTF8);
        Assert.Equal(64201, lines.Length); // 1 header + 64,200 rows

        var dupRows = new List<(string MjId, string OriginType)>();
        int adopted = 0;
        int selfRef = 0;
        foreach (string line in lines.Skip(1))
        {
            // Columns: 0=MJ文字図形名, 3=縮退元種別, 8=採用状態
            string[] cols = line.Split(',');
            Assert.True(cols.Length >= 10);
            string status = cols[8];
            if (status == "adopted") adopted++;
            else if (status == "excluded_self_ref") selfRef++;
            else if (status == "excluded_duplicate") dupRows.Add((cols[0], cols[3]));
        }

        Assert.Equal(21623, adopted);
        Assert.Equal(10054, selfRef);
        Assert.Equal(101, dupRows.Count);

        string dupReport = File.ReadAllText(dupPath, Encoding.UTF8);
        int tableRowCount = dupReport.Split('\n').Count(l => Regex.IsMatch(l, @"^\|\s*\d+\s*\|"));
        Assert.Equal(89, tableRowCount);

        foreach (var (mjId, originType) in dupRows)
        {
            Assert.Contains($"`{mjId}` ({originType}", dupReport);
        }
    }

    [Fact]
    public void ZipReadme_HasUtf8BomCrlfAndDocumentsPackFiles()
    {
        string root = FindRepoRoot();
        string readmePath = Path.Combine(root, "data", "mappings", "mj-1.2.0", "README.txt");
        Assert.True(File.Exists(readmePath));

        byte[] bytes = File.ReadAllBytes(readmePath);
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        string rawAscii = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("\r\n", rawAscii);
        Assert.DoesNotContain("\n", rawAscii.Replace("\r\n", ""));

        Assert.Contains("mj-degradation-1.2.0.csv", rawAscii);
        Assert.Contains("mj-degradation-1.2.0-raw.csv", rawAscii);
        Assert.Contains("mj-degradation-1.2.0-metadata.csv", rawAscii);
        Assert.Contains("duplicates-report.md", rawAscii);
        Assert.Contains("CC BY-SA 2.1 JP", rawAscii);
    }
}
