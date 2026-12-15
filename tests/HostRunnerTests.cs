using System;
using System.IO;
using System.Text;
using System.Threading;
using JisDegradation.CommandLine;
using Xunit;

namespace JisDegradation.Tests;

public class HostRunnerTests : IDisposable
{
    readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "jis " + Guid.NewGuid().ToString("N"))).FullName;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    public void Dispose() => Directory.Delete(root, true);
    string FileName(string name) => Path.Combine(root, name);

    static (int Code, byte[] Output, string Error) Run(string[] args, byte[] input = null, CancellationToken token = default)
    {
        using var source = new MemoryStream(input ?? Array.Empty<byte>());
        using var output = new MemoryStream();
        using var diagnostics = new StringWriter();
        int code = Runner.Run(args, source, output, diagnostics, token);
        return (code, output.ToArray(), diagnostics.ToString());
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("--packed", "ZHVtbXk=")]
    [InlineData("convert", "--recursive")]
    [InlineData("convert", "--charset", "jis")]
    [InlineData("convert", "--output-encoding", "utf-8")]
    [InlineData("convert", "--map-header", "--map-no-header")]
    [InlineData("convert", "--overwrite", "--output", "example.txt")]
    [InlineData("convert", "--backup", "--no-backup")]
    [InlineData("convert", "--quiet", "--verbose")]
    [InlineData("convert", "--pdf-limit", "100001")]
    [InlineData("convert", "--charset", "unicode", "--charset", "jis0208")]
    [InlineData("convert", "--input", "-", "--input", "test")]
    [InlineData("convert", "--replacement", "ab")]
    [InlineData("convert-text", "--input", "test")]
    [InlineData("convert-text", "--text")]
    [InlineData("inspect-char", "--char", "あ", "--codepoint", "U+3042")]
    [InlineData("inspect-char", "--codepoint", "U+D800")]
    [InlineData("inspect-char", "--codepoint", "U+110000")]
    [InlineData("inspect-char", "--codepoint", "U+ZZZZ")]
    [InlineData("inspect-char", "--char", "123456789")]
    [InlineData("inspect-char", "--char", "")]
    public void BadArgumentsDoNotProduceData(params string[] args)
    {
        var result = Run(args);
        Assert.Equal(2, result.Code);
        Assert.Empty(result.Output);
        Assert.NotEmpty(result.Error);
    }

    [Fact]
    public void HelpAndVersionAliases()
    {
        var help = Run(new[] { "help" });
        Assert.Equal(0, help.Code);
        Assert.Equal(help.Output, Run(Array.Empty<string>()).Output);
        Assert.Equal(help.Output, Run(new[] { "convert", "--help" }).Output);
        Assert.Equal(help.Output, Run(new[] { "--help" }).Output);
        Assert.Contains("--map-no-header", Utf8.GetString(help.Output));
        var version = Run(new[] { "--version" });
        Assert.Equal(version.Output, Run(new[] { "version" }).Output);
        Assert.Contains(Runner.Version, Utf8.GetString(version.Output));
        Assert.Contains("builtin MJ縮退マップ 1.2.0", Utf8.GetString(version.Output));
    }

    [Fact]
    public void InspectCompositeCodepointsAndMappedSupplementaryScalar()
    {
        var one = Run(new[] { "inspect-char", "--char", "か゚" });
        var two = Run(new[] { "inspect-char", "--codepoint", "U+304B U+309A" });
        Assert.Equal(0, one.Code);
        Assert.Equal(one.Output, two.Output);
        var inspect = Run(new[] { "inspect-char", "--codepoint", "U+20BB7", "--output-encoding", "cp932" });
        Assert.Contains("マップ 吉", Utf8.GetString(inspect.Output));
    }

    [Fact]
    public void StandardStreamsAndDiagnosticsAreSeparated()
    {
        var args = new[] { "convert", "--input", "-", "--output", "-", "--output-encoding", "utf8", "--verbose" };
        var result = Run(args, Utf8.GetBytes("髙か゚😀\r\n"));
        Assert.Equal(1, result.Code);
        Assert.Equal(Utf8.GetBytes("高か゚〓\r\n"), result.Output);
        Assert.Contains("入力 5 無変換 3 適用 1 縮退 1 代替 1 削除 0", result.Error);
        Assert.Contains("1行 3列", result.Error);
        var quiet = Run(new[] { "convert-text", "--text", "😀", "--quiet", "--warnings-as-success" });
        Assert.Equal(0, quiet.Code);
        Assert.Empty(quiet.Error);
        Assert.Equal(Utf8.GetBytes("\uFEFF〓"), quiet.Output);
    }

    [Fact]
    public void StandardOutputIsNotCommittedOnLateFailure()
    {
        var bytes = Utf8.GetBytes(new string('A', 120000) + "😀");
        var aborted = Run(new[] { "convert", "--on-unmappable", "abort" }, bytes);
        Assert.Equal(5, aborted.Code);
        Assert.Empty(aborted.Output);
        bytes[bytes.Length - 1] = 0;
        var invalid = Run(new[] { "convert", "--on-unmappable", "remove" }, bytes);
        Assert.Equal(4, invalid.Code);
        Assert.Empty(invalid.Output);
        var canceled = Run(new[] { "convert" }, bytes, new CancellationToken(true));
        Assert.Equal(9, canceled.Code);
        Assert.Empty(canceled.Output);
    }

    [Fact]
    public void DiagnosticsAndMapCannotOverwriteData()
    {
        string map = FileName("マップ.csv");
        string output = FileName("出力.txt");
        File.WriteAllText(map, "髙,山\n", new UTF8Encoding(true));
        Assert.Equal(3, Run(new[] { "validate-map", "--map", map, "--map-header" }).Code);
        var converted = Run(new[] { "convert-text", "--text", "髙﨑", "--map", map, "--map-no-header",
            "--output-encoding", "utf8", "--charset", "unicode" });
        Assert.Equal(Utf8.GetBytes("山﨑"), converted.Output);
        Assert.Equal(2, Run(new[] { "convert", "--map", map, "--map-no-header", "--output", map, "--collision", "replace" }).Code);
        Assert.Equal(2, Run(new[] { "convert", "--output", output, "--log", output }).Code);
        Assert.Equal(2, Run(new[] { "convert", "--input", map, "--csv-log", map }).Code);
        Assert.False(File.Exists(output));
        Assert.Equal("髙,山\n", File.ReadAllText(map));
    }

    [Fact]
    public void PreflightValidatesBothSidesOfStandardStreams()
    {
        var list = Run(new[] { "convert", "--input", FileName("absent.txt"), "--output", "-", "--list" });
        Assert.Equal(4, list.Code);
        Assert.Equal(6, Run(new[] { "convert", "--output", root, "--dry-run" }).Code);
        string target = FileName("conflict");
        var conflict = Run(new[] { "convert", "--output", target, "--log", Path.Combine(target, "job.log"), "--dry-run" });
        Assert.Equal(6, conflict.Code);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void ControlCharactersAreVisibleInDiagnosticLines()
    {
        string path = FileName("map.csv");
        File.WriteAllText(path, "\"\n\",山\n", new UTF8Encoding(true));
        var list = Run(new[] { "validate-map", "--map", path, "--map-no-header" });
        Assert.Equal(0, list.Code);
        Assert.Contains("[U+000A]", Utf8.GetString(list.Output));
        var converted = Run(new[] { "convert-text", "--text", "\n", "--map", path, "--map-no-header", "--verbose" });
        Assert.Contains("[U+000A] → 山", converted.Error);
        Assert.Equal(Utf8.GetBytes("\uFEFF山"), converted.Output);
    }

    [Fact]
    public void FailedPdfRetainsCommittedDataAndEarlierFailure()
    {
        string pdf = FileName("existing.pdf");
        string output = FileName("output.txt");
        File.WriteAllText(pdf, "original", Utf8);
        var result = Run(new[] { "convert-text", "--text", "髙", "--output", output, "--pdf", pdf });
        Assert.Equal(8, result.Code);
        Assert.Equal("高", File.ReadAllText(output));
        var abort = Run(new[] { "convert-text", "--text", "😀", "--on-unmappable", "abort", "--pdf", pdf });
        Assert.Equal(5, abort.Code);
        Assert.Equal("original", File.ReadAllText(pdf));
    }

    [Fact]
    public void MixedBatchWritesOnlySuccessfulOutputsAndAnonymizesPaths()
    {
        string bad = FileName("破損.bin"), good = FileName("正常.bin"), logs = FileName("summary.csv");
        File.WriteAllBytes(bad, new byte[] { 0xFF });
        File.WriteAllText(good, "髙", Utf8);
        var result = Run(new[] { "convert", "--input", bad, "--input", good, "--output-dir", FileName("out"),
            "--anonymous", "--csv-log", logs, "--continue-on-error", "--details" });
        Assert.Equal(7, result.Code);
        Assert.Empty(result.Output);
        Assert.DoesNotContain(root, result.Error);
        Assert.False(File.Exists(Path.Combine(root, "out", Path.GetFileName(bad))));
        Assert.Equal("高", File.ReadAllText(Path.Combine(root, "out", Path.GetFileName(good))));
        string csv = File.ReadAllText(logs);
        Assert.DoesNotContain(root, csv);
        Assert.Contains("Failed 4", csv);
        Assert.Contains("U+9AD9", csv);
    }

    [Fact]
    public void ArgumentFileIsExcludedEvenDuringFolderOverwrite()
    {
        string path = FileName("command.txt");
        string file = FileName("対象.txt");
        File.WriteAllText(file, "髙", Utf8);
        var packed = ShellCommand.Pack(new[] { "convert", "--input-dir", root, "--overwrite", "--output-encoding", "utf8" });
        File.WriteAllText(path, packed, Utf8);
        var result = Run(new[] { "--args-file", path });
        Assert.Equal(0, result.Code);
        Assert.Equal("高", File.ReadAllText(file));
        Assert.DoesNotContain(path, result.Error);
        Assert.Equal(packed, File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(root, "*.bak"));
        packed = ShellCommand.Pack(new[] { "convert-text", "--text", "x", "--collision", "replace", "--output", path });
        File.WriteAllText(path, packed, Utf8);
        Assert.Equal(2, Run(new[] { "--args-file", path }).Code);
        Assert.Equal(packed, File.ReadAllText(path));
    }

    [Fact]
    public void ShellPayloadIsNotInterpretedTwice()
    {
        string[] args = { "convert-text", "--text", "あ😀 \"' ! ＆ %TEMP% \r\n $() \\" };
        string argsFile = FileName("test.args");
        File.WriteAllText(argsFile, ShellCommand.Pack(args), Encoding.ASCII);
        Assert.Equal(args, ShellCommand.Expand(new[] { "--args-file", argsFile }));
        foreach (bool ps in new[] { false, true })
        {
            string script = ShellCommand.Format(FileName("host.exe"), args, ps, true);
            Assert.DoesNotContain("--packed", script);
            Assert.DoesNotContain("%TEMP%", script);
            Assert.DoesNotContain("$()", script);
        }
        Assert.Equal(2, Run(new[] { "--packed", ShellCommand.Pack(args) }).Code);
        string nested = FileName("nested.args");
        File.WriteAllText(nested, ShellCommand.Pack(new[] { "--args-file", argsFile }), Encoding.ASCII);
        Assert.Equal(2, Run(new[] { "--args-file", nested }).Code);
        Assert.Throws<ArgumentException>(() => ShellCommand.Pack(new[] { "A\0B" }));
        Assert.Throws<ArgumentException>(() => ShellCommand.Format("file.exe\r\nexit.exe", args, true));
    }

    [Fact]
    public void BrokenOutputReportsFailureWithoutRetry()
    {
        using var output = new FailureStream();
        var code = Runner.Run(new[] { "convert-text", "--text", "髙" }, Stream.Null, output, TextWriter.Null);
        Assert.Equal(6, code);
        Assert.Equal(1, output.Attempts);
    }

    sealed class FailureStream : MemoryStream
    {
        public int Attempts { get; private set; }
        public override void Write(byte[] buffer, int offset, int count)
        {
            Attempts++;
            throw new IOException("closed");
        }
    }
}
