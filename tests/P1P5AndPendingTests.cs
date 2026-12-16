using System;
using System.IO;
using System.Text;
using JisDegradation.CommandLine;
using Xunit;

namespace JisDegradation.Tests;

public sealed class P1P5AndPendingTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "jisdeg-p1p5-" + Guid.NewGuid().ToString("N"));

    public P1P5AndPendingTests()
    {
        Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private string PathOf(string name) => Path.Combine(root, name);

    private static (int Code, string Stdout, string Stderr) RunCli(params string[] args)
    {
        using var outMs = new MemoryStream();
        using var err = new StringWriter();
        int code = Runner.Run(args, Stream.Null, outMs, err);
        return (code, Encoding.UTF8.GetString(outMs.ToArray()), err.ToString());
    }

    [Fact]
    public void ScanSupportsTextBase64AndShellEscaping()
    {
        string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("髙😀"));
        var (code, _, stderr) = RunCli("scan", "--no-profile", "--text-base64", b64, "--fail-on-changes");
        Assert.Equal(1, code);
        Assert.Contains("縮退 1 代替 1", stderr);

        var (badCode, _, _) = RunCli("scan", "--no-profile", "--text-base64", "not-base64!!!");
        Assert.Equal(2, badCode);

        var (conflictCode, _, _) = RunCli("scan", "--no-profile", "--text", "a", "--text-base64", b64);
        Assert.Equal(2, conflictCode);

        string cmd = ShellCommand.Format(PathOf("JisDegradation.Cli.exe"), new[] { "scan", "--text", "a\"b\nc" }, powerShell: true);
        Assert.Contains("--text-base64", cmd);
        Assert.DoesNotContain("'--text'", cmd);
    }

    [Theory]
    [InlineData("--stream")]
    [InlineData("--no-stream")]
    [InlineData("--collision", "fail")]
    [InlineData("--backup")]
    [InlineData("--no-backup")]
    public void ConvertTextRejectsFileAndStreamFlags(params string[] extra)
    {
        var args = new string[4 + extra.Length];
        args[0] = "convert-text";
        args[1] = "--no-profile";
        args[2] = "--text";
        args[3] = "あ";
        Array.Copy(extra, 0, args, 4, extra.Length);
        var (code, _, _) = RunCli(args);
        Assert.Equal(2, code);
    }

    [Fact]
    public void ConvertRequiresExplicitDestinationForFileAndFolderInputs()
    {
        string input = PathOf("in.txt");
        File.WriteAllText(input, "髙", new UTF8Encoding(false));
        string inDir = PathOf("indir");
        Directory.CreateDirectory(inDir);
        File.WriteAllText(Path.Combine(inDir, "a.txt"), "髙", new UTF8Encoding(false));

        Assert.Equal(2, RunCli("convert", "--no-profile", "--input", input).Code);
        Assert.Equal(2, RunCli("convert", "--no-profile", "--input-dir", inDir).Code);

        // Explicit stdout or output-dir succeeds
        var (okCode, stdout, _) = RunCli("convert", "--no-profile", "--input", input, "--output", "-", "--output-encoding", "utf8");
        Assert.Equal(0, okCode);
        Assert.Equal("高", stdout);

        // Stdin default stdout still succeeds
        using var inMs = new MemoryStream(Encoding.UTF8.GetBytes("髙"));
        using var outMs = new MemoryStream();
        using var err = new StringWriter();
        int stdinCode = Runner.Run(new[] { "convert", "--no-profile", "--output-encoding", "utf8" }, inMs, outMs, err);
        Assert.Equal(0, stdinCode);
        Assert.Equal("高", Encoding.UTF8.GetString(outMs.ToArray()));
    }

    [Fact]
    public void RerunFailedProcessesOnlyFailedFiles()
    {
        string good = PathOf("good.txt");
        string bad = PathOf("bad.txt");
        File.WriteAllText(good, "あいう", new UTF8Encoding(false));
        File.WriteAllBytes(bad, new byte[] { 0xFF, 0xFE }); // invalid UTF-8

        string summaryPath = PathOf("summary.json");
        string outDir1 = PathOf("out1");
        var (firstCode, _, _) = RunCli("convert", "--no-profile", "--input", good, "--input", bad,
            "--output-dir", outDir1, "--continue-on-error", "--summary-json", summaryPath);
        Assert.Equal(7, firstCode);
        Assert.True(File.Exists(Path.Combine(outDir1, "good.txt")));
        Assert.False(File.Exists(Path.Combine(outDir1, "bad.txt")));

        // Fix bad.txt and rerun failed only
        File.WriteAllText(bad, "髙", new UTF8Encoding(false));
        string outDir2 = PathOf("out2");
        string rerunSummary = PathOf("rerun.json");
        var (rerunCode, _, rerunErr) = RunCli("convert", "--no-profile", "--rerun-failed", summaryPath,
            "--output-dir", outDir2, "--summary-json", rerunSummary);
        Assert.True(rerunCode == 0, $"Expected 0, got {rerunCode}: {rerunErr}");
        Assert.False(File.Exists(Path.Combine(outDir2, "good.txt")));
        Assert.True(File.Exists(Path.Combine(outDir2, "bad.txt")));

        // Zero failed files in rerun.json returns 0 cleanly
        var (zeroCode, _, zeroErr) = RunCli("convert", "--no-profile", "--rerun-failed", rerunSummary, "--output-dir", PathOf("out3"));
        Assert.Equal(0, zeroCode);
        Assert.Contains("0件", zeroErr);

        // Anonymous summary cannot be rerun
        string anonSummary = PathOf("anon.json");
        File.WriteAllText(bad, "😀", new UTF8Encoding(false));
        Assert.Equal(5, RunCli("scan", "--no-profile", "--input", bad, "--on-unmappable", "abort", "--anonymous", "--summary-json", anonSummary).Code);
        Assert.Equal(2, RunCli("convert", "--no-profile", "--rerun-failed", anonSummary, "--output-dir", PathOf("out4")).Code);

        // Missing --rerun-failed file returns exit code 4
        string missingSummary = PathOf("nonexistent-summary.json");
        Assert.Equal(4, RunCli("scan", "--no-profile", "--rerun-failed", missingSummary).Code);
        Assert.Equal(4, RunCli("convert", "--no-profile", "--rerun-failed", missingSummary, "--output-dir", PathOf("out_missing")).Code);

        // Zero-failed --rerun-failed emits empty --log and header-only --csv-log
        string emptyLog = PathOf("empty.log");
        string emptyCsvLog = PathOf("empty.csv");
        Assert.Equal(0, RunCli("scan", "--no-profile", "--rerun-failed", rerunSummary, "--log", emptyLog, "--csv-log", emptyCsvLog).Code);
        Assert.True(File.Exists(emptyLog));
        string csvHeader = File.ReadAllText(emptyCsvLog, Encoding.UTF8);
        Assert.Contains("Kind,Time,Runtime,", csvHeader);

        // Conflict with --input
        Assert.Equal(2, RunCli("convert", "--no-profile", "--rerun-failed", summaryPath, "--input", good, "--output-dir", PathOf("out5")).Code);
    }

    [Fact]
    public void ScanSuggestMapCsvGeneratesDeterministicTemplate()
    {
        string f1 = PathOf("f1.txt");
        string f2 = PathOf("f2.txt");
        File.WriteAllText(f1, "😀😀", new UTF8Encoding(false));
        File.WriteAllText(f2, "🍺", new UTF8Encoding(false));

        string csv1 = PathOf("suggest1.csv");
        string csv2 = PathOf("suggest2.csv");
        Assert.Equal(1, RunCli("scan", "--no-profile", "--input", f1, "--input", f2, "--suggest-map-csv", csv1).Code);
        Assert.Equal(1, RunCli("scan", "--no-profile", "--input", f1, "--input", f2, "--jobs", "2", "--suggest-map-csv", csv2).Code);

        byte[] b1 = File.ReadAllBytes(csv1);
        byte[] b2 = File.ReadAllBytes(csv2);
        Assert.Equal(b1, b2);

        Assert.True(b1.Length >= 3 && b1[0] == 0xEF && b1[1] == 0xBB && b1[2] == 0xBF, "Expected UTF-8 BOM");
        string content = Encoding.UTF8.GetString(b1, 3, b1.Length - 3);
        Assert.StartsWith("縮退元,縮退先\r\n", content);
        Assert.Contains("😀,\r\n", content);
        Assert.Contains("🍺,\r\n", content);

        // Fill targets and pass directly to validate-map and merge-map --override
        string filledCsv = PathOf("suggest-filled.csv");
        File.WriteAllText(filledCsv, content.Replace("😀,\r\n", "😀,？\r\n").Replace("🍺,\r\n", "🍺,酒\r\n"), new UTF8Encoding(true));
        Assert.Equal(0, RunCli("validate-map", "--no-profile", "--map", filledCsv, "--strict").Code);
        string mergedCsv = PathOf("merged-from-suggest.csv");
        Assert.Equal(0, RunCli("merge-map", "--no-profile", "--override", filledCsv, "--output", mergedCsv).Code);

        // --excel-safe prefixes formula-leading chars
        string formulaInput = PathOf("formula.txt");
        File.WriteAllText(formulaInput, "=😀", new UTF8Encoding(false));
        string safeCsv = PathOf("suggest-safe.csv");
        Assert.Equal(1, RunCli("scan", "--no-profile", "--input", formulaInput, "--suggest-map-csv", safeCsv, "--excel-safe").Code);
        string safeText = File.ReadAllText(safeCsv, new UTF8Encoding(true));
        Assert.Contains("😀,\r\n", safeText);

        // P0-1: scan --output-encoding cp932 detects CP932-unmappable characters even in jis0213
        string cp932Check = PathOf("cp932check.txt");
        File.WriteAllText(cp932Check, "𠂉", new UTF8Encoding(false));
        Assert.Equal(1, RunCli("scan", "--no-profile", "--input", cp932Check, "--charset", "jis0213", "--output-encoding", "cp932", "--fail-on-changes").Code);

        // Refuses overwrite
        Assert.Equal(8, RunCli("scan", "--no-profile", "--input", f1, "--suggest-map-csv", csv1).Code);

        // Zero-failed --rerun-failed also returns 8 when --suggest-map-csv refuses overwrite
        string okFile = PathOf("ok.txt");
        File.WriteAllText(okFile, "あ", new UTF8Encoding(false));
        string zeroSummary = PathOf("zero-summary.json");
        Assert.Equal(0, RunCli("scan", "--no-profile", "--input", okFile, "--summary-json", zeroSummary).Code);
        Assert.Equal(8, RunCli("scan", "--no-profile", "--rerun-failed", zeroSummary, "--suggest-map-csv", csv1).Code);
    }

    [Fact]
    public void CompletionGeneratesScriptsForAllSupportedShells()
    {
        var (psCode, psOut, _) = RunCli("completion", "powershell");
        Assert.Equal(0, psCode);
        Assert.Contains("Register-ArgumentCompleter", psOut);
        Assert.Contains("--rerun-failed", psOut);
        Assert.Contains("--suggest-map-csv", psOut);

        var (bashCode, bashOut, _) = RunCli("completion", "bash");
        Assert.Equal(0, bashCode);
        Assert.Contains("_jis_degradation_completions", bashOut);

        var (zshCode, zshOut, _) = RunCli("completion", "zsh");
        Assert.Equal(0, zshCode);
        Assert.Contains("#compdef JisDegradation.Cli", zshOut);

        string outFile = PathOf("comp.ps1");
        Assert.Equal(0, RunCli("completion", "powershell", "--output", outFile).Code);
        Assert.Equal(psOut, File.ReadAllText(outFile, new UTF8Encoding(false)));

        Assert.Equal(2, RunCli("completion", "fish").Code);
    }
}
