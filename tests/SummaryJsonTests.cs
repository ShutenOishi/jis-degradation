using System;
using System.IO;
using System.Text;
#if !NETFRAMEWORK
using System.Text.Json;
#endif
using System.Threading;
using JisDegradation.CommandLine;
using Xunit;

namespace Tests;

public sealed class SummaryJsonTests
{
    private static (int Code, string StdOut, string StdErr) RunCli(params string[] args)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var error = new StringWriter();
        int code = Runner.Run(args, input, output, error, CancellationToken.None);
        return (code, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }

    [Fact]
    public void SummaryJson_ConvertTextAndScan_ProduceValidSchema()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jis-sumjson-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string sum1 = Path.Combine(dir, "text-summary.json");
            var (c1, _, _) = RunCli("convert-text", "--no-profile", "--text", "髙😀あ", "--summary-json", sum1, "--warnings-as-success");
            Assert.Equal(0, c1);
            string raw1 = File.ReadAllText(sum1, Encoding.UTF8);
            Assert.Contains("\"version\": 1", raw1);
            Assert.Contains("\"command\": \"convert-text\"", raw1);
#if !NETFRAMEWORK
            using (var doc = JsonDocument.Parse(File.ReadAllText(sum1, Encoding.UTF8)))
            {
                var root = doc.RootElement;
                Assert.Equal(1, root.GetProperty("version").GetInt32());
                Assert.Equal("convert-text", root.GetProperty("command").GetString());
                Assert.Equal(0, root.GetProperty("exitCode").GetInt32());
                var totals = root.GetProperty("totals");
                Assert.Equal(1, totals.GetProperty("files").GetInt32());
                Assert.Equal(1, totals.GetProperty("converted").GetInt32());
                Assert.Equal(1, totals.GetProperty("replaced").GetInt32());
                Assert.Equal(1, totals.GetProperty("unchanged").GetInt32());
            }
#endif

            string inFile = Path.Combine(dir, "in.txt");
            File.WriteAllText(inFile, "髙", new UTF8Encoding(false));
            string sum2 = Path.Combine(dir, "scan-summary.json");
            var (c2, _, _) = RunCli("scan", "--no-profile", "--input", inFile, "--fail-on-changes", "--anonymous", "--summary-json", sum2);
            Assert.Equal(1, c2);
            string raw2 = File.ReadAllText(sum2, Encoding.UTF8);
            Assert.Contains("\"command\": \"scan\"", raw2);
            Assert.Contains("\"result\": \"Scan\"", raw2);
#if !NETFRAMEWORK
            using (var doc2 = JsonDocument.Parse(File.ReadAllText(sum2, Encoding.UTF8)))
            {
                var root = doc2.RootElement;
                Assert.Equal("scan", root.GetProperty("command").GetString());
                Assert.Equal(1, root.GetProperty("exitCode").GetInt32());
                Assert.True(root.GetProperty("dryRun").GetBoolean());
                var file = root.GetProperty("files")[0];
                Assert.Equal("#1", file.GetProperty("path").GetString());
                Assert.Equal("Scan", file.GetProperty("result").GetString());
            }
#endif
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SummaryJson_ExistingFile_And_ReservedOverlap_FailSafely()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jis-sumjson-err-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string existing = Path.Combine(dir, "exists.json");
            File.WriteAllText(existing, "{}", Encoding.UTF8);
            var (c1, _, stderr1) = RunCli("convert-text", "--no-profile", "--text", "あ", "--summary-json", existing);
            Assert.Equal(8, c1);
            Assert.Contains("JSONサマリー作成失敗", stderr1);

            string logPath = Path.Combine(dir, "dup.txt");
            var (c2, _, _) = RunCli("convert-text", "--no-profile", "--text", "あ", "--log", logPath, "--summary-json", logPath);
            Assert.Equal(2, c2);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
