using System;
using System.IO;
using System.Threading;
using JisDegradation.CommandLine;
using Xunit;

namespace Tests;

public sealed class AuditFixesTests
{
    private static (int Code, string StdOut, string StdErr) RunCli(params string[] args)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var error = new StringWriter();
        int code = Runner.Run(args, input, output, error, CancellationToken.None);
        string stdout = System.Text.Encoding.UTF8.GetString(output.ToArray());
        return (code, stdout, error.ToString());
    }

    [Fact]
    public void ConvertText_InvalidReplacement_ValidatesBeforeLoadingMap()
    {
        var (code, _, stderr) = RunCli("convert-text", "--text", "あ", "--replacement", "〓〓", "--map", "/nonexistent-map-path.csv");
        Assert.Equal(2, code);
        Assert.DoesNotContain("MJ縮退マップ", stderr);
        Assert.DoesNotContain("マップ読込失敗", stderr);
    }

    [Fact]
    public void ConvertText_MissingText_DoesNotEmitBuiltinMapDescription()
    {
        var (code, _, stderr) = RunCli("convert-text");
        Assert.Equal(2, code);
        Assert.DoesNotContain("MJ縮退マップ", stderr);
    }

    [Fact]
    public void Convert_InvalidJobs_ReturnsExitCode2EvenWithMissingMap()
    {
        var (code, _, stderr) = RunCli("convert", "--input", "a.txt", "--output-dir", "out", "--jobs", "0", "--map", "/nonexistent-map-path.csv");
        Assert.Equal(2, code);
        Assert.DoesNotContain("マップ読込失敗", stderr);
    }

    [Fact]
    public void Convert_InvalidPdfLimit_ReturnsExitCode2BeforeLoadingMap()
    {
        var (code, _, stderr) = RunCli("convert-text", "--text", "あ", "--pdf-limit", "100001");
        Assert.Equal(2, code);
        Assert.DoesNotContain("MJ縮退マップ", stderr);
    }

    [Fact]
    public void ConversionProfile_RejectsMultiCharacterReplacement()
    {
        var profile = new ConversionProfile { Replacement = "〓〓" };
        Assert.Throws<ArgumentException>(() => profile.Validate());

        string json = new ConversionProfile().ToJson().Replace("\"〓\"", "\"AB\"");
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse(json));
    }

    [Fact]
    public void ConversionProfile_AllowsSingleSupplementaryAndJisCompositeReplacement()
    {
        var composite = new ConversionProfile { Replacement = "か\u309A" };
        composite.Validate();

        var single = new ConversionProfile { Replacement = "？" };
        single.Validate();
    }
}
