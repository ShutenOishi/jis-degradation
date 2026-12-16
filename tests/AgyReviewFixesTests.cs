using System;
using System.IO;
using System.Text;
using JisDegradation.CommandLine;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public class AgyReviewFixesTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "jisdeg-agy-" + Guid.NewGuid().ToString("N"));

    public AgyReviewFixesTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public void MergeMap_WritesPostExclusionAndFlattenedCsv_PassingStrictValidate()
    {
        string baseCsv = Path.Combine(dir, "base.csv");
        string overrideCsv = Path.Combine(dir, "override.csv");
        string outCsv = Path.Combine(dir, "merged.csv");

        File.WriteAllText(baseCsv, "縮退元,縮退先\r\n甲,乙\r\n", new UTF8Encoding(true));
        File.WriteAllText(overrideCsv, "縮退元,縮退先\r\n乙,丙\r\n丁,丁\r\n", new UTF8Encoding(true));

        using var outMs = new MemoryStream();
        using var err = new StringWriter();
        int mergeCode = Runner.Run(
            new[] { "merge-map", "--no-profile", "--base", baseCsv, "--override", overrideCsv, "--output", outCsv },
            Stream.Null, outMs, err);
        Assert.Equal(0, mergeCode);

        string saved = File.ReadAllText(outCsv, new UTF8Encoding(true));
        Assert.Contains("甲,丙\r\n", saved);
        Assert.Contains("乙,丙\r\n", saved);
        Assert.DoesNotContain("甲,乙", saved);
        Assert.DoesNotContain("丁,丁", saved);

        using var valMs = new MemoryStream();
        using var valErr = new StringWriter();
        int valCode = Runner.Run(
            new[] { "validate-map", "--no-profile", "--map", outCsv, "--strict" },
            Stream.Null, valMs, valErr);
        Assert.Equal(0, valCode);

        var apiResult = DegradationMap.Merge(
            File.ReadAllBytes(baseCsv), true,
            new[] { new MapOverrideInput(File.ReadAllBytes(overrideCsv), true, "override") },
            new MapMergeOptions());
        Assert.Equal(apiResult.ResultEntryCount, apiResult.MergedMap.OrderedEntries.Count);
        Assert.Equal(File.ReadAllBytes(outCsv), apiResult.OutputBytes);
    }

    [Fact]
    public void Engine_FastPathAndSlowPathMatch_WhenMultiScalarStartsWithVariationSelector()
    {
        string mapCsv = Path.Combine(dir, "vs-start.csv");
        File.WriteAllText(mapCsv, "縮退元,縮退先\r\n\uFE00\uFE00,X\r\n", new UTF8Encoding(true));
        var map = DegradationMap.Load(File.ReadAllBytes(mapCsv), hasHeader: true);
        Assert.False(map.MultiScalarSecondIsOnlyVariationSelector);

        var engine = new DegradationEngine(map);
        var opts = new DegradationOptions
        {
            OutputEncoding = TextEncoding.Utf8,
            TargetCharacterSet = CharacterSetKind.Unicode,
            UnmappableAction = UnmappableCharacterAction.Replace
        };

        byte[] input = Encoding.UTF8.GetBytes("A\uFE00\uFE00B");
        using var fastOut = new MemoryStream();
        using var slowOut = new MemoryStream();
        var fastStats = new DegradationStatistics();
        var slowStats = new DegradationStatistics();

        engine.Convert(new MemoryStream(input), fastOut, TextEncoding.Utf8, opts, detail: null, stats: fastStats);
        engine.Convert(new MemoryStream(input), slowOut, TextEncoding.Utf8, opts, detail: _ => { }, stats: slowStats);

        Assert.Equal("AXB", Encoding.UTF8.GetString(slowOut.ToArray()));
        Assert.Equal(slowOut.ToArray(), fastOut.ToArray());
        Assert.Equal(slowStats.Converted, fastStats.Converted);
    }

    [Fact]
    public void CsvFormatting_ExcelSafeEscapesNewlineFullwidthAndWhitespace()
    {
        Assert.Equal("'=A", CsvFormatting.FormatCell("=A", true));
        Assert.Equal("\"'\nA\"", CsvFormatting.FormatCell("\nA", true));
        Assert.Equal("'＝A", CsvFormatting.FormatCell("＝A", true));
        Assert.Equal("'＋A", CsvFormatting.FormatCell("＋A", true));
        Assert.Equal("'－A", CsvFormatting.FormatCell("－A", true));
        Assert.Equal("'＠A", CsvFormatting.FormatCell("＠A", true));
        Assert.Equal("' A", CsvFormatting.FormatCell(" A", true));
        Assert.Equal("=A", CsvFormatting.FormatCell("=A", false));
    }
}
