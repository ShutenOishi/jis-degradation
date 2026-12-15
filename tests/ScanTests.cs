using System;
using System.IO;
using System.Text;
using System.Threading;
using JisDegradation.CommandLine;
using Xunit;

namespace Tests;

public sealed class ScanTests
{
    private static (int Code, string StdOut, string StdErr) RunCli(string stdinText, params string[] args)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdinText ?? ""));
        using var output = new MemoryStream();
        using var error = new StringWriter();
        int code = Runner.Run(args, input, output, error, CancellationToken.None);
        return (code, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }

    [Fact]
    public void Scan_Text_DetectsChangesWithoutWritingOutput()
    {
        var (code, stdout, stderr) = RunCli("", "scan", "--no-profile", "--text", "髙😀あ");
        Assert.Equal(1, code); // 代替文字 😀 があるため既定で終了コード 1（--warnings-as-success で 0）
        Assert.Equal("", stdout);
        Assert.Contains("Scan", stderr);
        Assert.Contains("縮退 1", stderr);
        Assert.Contains("代替 1", stderr);

        var (okCode, _, _) = RunCli("", "scan", "--no-profile", "--text", "髙あ", "--warnings-as-success");
        Assert.Equal(0, okCode);

        var (failCode, _, _) = RunCli("", "scan", "--no-profile", "--text", "髙あ", "--fail-on-changes");
        Assert.Equal(1, failCode);

        var (cleanCode, _, _) = RunCli("", "scan", "--no-profile", "--text", "あいう", "--fail-on-changes");
        Assert.Equal(0, cleanCode);
    }

    [Fact]
    public void Scan_Stdin_Works()
    {
        var (code, stdout, stderr) = RunCli("髙", "scan", "--no-profile", "--input", "-", "--fail-on-changes");
        Assert.Equal(1, code);
        Assert.Equal("", stdout);
        Assert.Contains("<stdin> Scan", stderr);
        Assert.Contains("縮退 1", stderr);
    }

    [Fact]
    public void Scan_Directory_ParallelMatchesSequential_AndWritesNoOutputFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jis-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string f1 = Path.Combine(dir, "a.txt");
            string f2 = Path.Combine(dir, "b.txt");
            string f3 = Path.Combine(dir, "skip.tmp");
            File.WriteAllText(f1, "髙", new UTF8Encoding(false));
            File.WriteAllText(f2, "あ", new UTF8Encoding(false));
            File.WriteAllText(f3, "😀", new UTF8Encoding(false));

            var (c1, _, e1) = RunCli("", "scan", "--no-profile", "--input-dir", dir, "--pattern", "*.txt", "--fail-on-changes", "--jobs", "1");
            var (c2, _, e2) = RunCli("", "scan", "--no-profile", "--input-dir", dir, "--pattern", "*.txt", "--fail-on-changes", "--jobs", "2");
            Assert.Equal(1, c1);
            Assert.Equal(c1, c2);
            Assert.Equal(e1, e2);
            Assert.Equal("髙", File.ReadAllText(f1, Encoding.UTF8));
            Assert.Equal("あ", File.ReadAllText(f2, Encoding.UTF8));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Scan_WithProfileContainingOverwrite_DoesNotConflict()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jis-scan-prof-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string prof = Path.Combine(dir, "p.json");
            File.WriteAllText(prof, """{"version":2,"overwrite":true,"charset":"jis0208","unmappableAction":"remove"}""", new UTF8Encoding(false));
            var (code, _, stderr) = RunCli("", "scan", "--profile", prof, "--text", "髙😀", "--warnings-as-success");
            Assert.Equal(0, code);
            Assert.Contains("削除 1", stderr);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Scan_InvalidOptions_ReturnExitCode2Or4()
    {
        var (cOutput, _, _) = RunCli("", "scan", "--no-profile", "--text", "あ", "--output", "out.txt");
        Assert.Equal(2, cOutput);

        var (cMix, _, _) = RunCli("", "scan", "--no-profile", "--text", "あ", "--input", "a.txt");
        Assert.Equal(2, cMix);

        var (cMissing, _, _) = RunCli("", "scan", "--no-profile", "--input", Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid() + ".txt"));
        Assert.Equal(4, cMissing);
    }
}
