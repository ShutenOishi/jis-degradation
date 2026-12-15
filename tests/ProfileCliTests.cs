using System;
using System.IO;
using System.Text;
using JisDegradation.CommandLine;
using Xunit;

namespace JisDegradation.Tests;

public class ProfileCliTests
{
    private static (int Code, string Out, string Err) RunCli(string baseDir, params string[] args)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var error = new StringWriter();
        int code = Runner.Run(args, input, output, error, baseDirectory: baseDir);
        return (code, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }

    [Fact]
    public void ProfileInit_FullAndMinimal_CreatesValidFilesAndRespectsOverwrite()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_prof_init_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string fullPath = Path.Combine(dir, "full.profile.json");
            string minPath = Path.Combine(dir, "min.profile.json");

            var r1 = RunCli(dir, "profile", "init", "--output", fullPath);
            Assert.Equal(0, r1.Code);
            Assert.True(File.Exists(fullPath));
            var full = ConversionProfile.LoadFile(fullPath);
            Assert.Equal(2, full.Version);
            Assert.Contains("\"charset\"", File.ReadAllText(fullPath));

            // Without --overwrite, second init fails with exit code 6
            Assert.Equal(6, RunCli(dir, "profile", "init", "--output", fullPath).Code);
            // With --overwrite, succeeds
            Assert.Equal(0, RunCli(dir, "profile", "init", "--output", fullPath, "--overwrite").Code);

            var r2 = RunCli(dir, "profile", "init", "--output", minPath, "--minimal");
            Assert.Equal(0, r2.Code);
            string minJson = File.ReadAllText(minPath);
            Assert.Contains("\"version\": 2", minJson);
            Assert.DoesNotContain("\"charset\"", minJson);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ProfileValidate_ValidInvalidAndMissing_ReturnExpectedExitCodes()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_prof_val_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string validPath = Path.Combine(dir, "valid.json");
            string badPath = Path.Combine(dir, "bad.json");
            File.WriteAllText(validPath, "{\"version\": 2, \"charset\": \"jis0208\"}", Encoding.UTF8);
            File.WriteAllText(badPath, "{\"version\": 2, \"unknownKey\": true}", Encoding.UTF8);

            var ok = RunCli(dir, "profile", "validate", validPath);
            Assert.Equal(0, ok.Code);
            Assert.Contains("OK version=2", ok.Out);
            Assert.Contains("差分 1件", ok.Out);

            var bad = RunCli(dir, "profile", "validate", badPath);
            Assert.Equal(2, bad.Code);
            Assert.Contains("unknownKey", bad.Err);

            var missing = RunCli(dir, "profile", "validate", Path.Combine(dir, "missing.json"));
            Assert.Equal(6, missing.Code);

            // Unknown profile subcommand
            Assert.Equal(2, RunCli(dir, "profile", "unknown").Code);
            Assert.Equal(2, RunCli(dir, "profile").Code);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ProfileShow_ResolvesDefaultExplicitAndNoProfile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_prof_show_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string defPath = Path.Combine(dir, ConversionProfile.DefaultFileName);
            string expPath = Path.Combine(dir, "override.json");
            File.WriteAllText(defPath, "{\"version\": 2, \"charset\": \"jis0208\", \"jobs\": 4}", Encoding.UTF8);
            File.WriteAllText(expPath, "{\"version\": 2, \"jobs\": 8}", Encoding.UTF8);

            var rDef = RunCli(dir, "profile", "show", "--minimal");
            Assert.Equal(0, rDef.Code);
            Assert.Contains("\"charset\": \"jis0208\"", rDef.Out);
            Assert.Contains("\"jobs\": 4", rDef.Out);
            Assert.Contains("(既定)", rDef.Err);

            var rExp = RunCli(dir, "profile", "show", "--profile", expPath, "--minimal");
            Assert.Equal(0, rExp.Code);
            Assert.Contains("\"charset\": \"jis0208\"", rExp.Out);
            Assert.Contains("\"jobs\": 8", rExp.Out);

            var rNo = RunCli(dir, "profile", "show", "--no-profile", "--minimal");
            Assert.Equal(0, rNo.Code);
            Assert.DoesNotContain("\"charset\"", rNo.Out);
            Assert.Contains("組み込み既定値のみ", rNo.Err);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void FormatGroupedChanges_GroupsConversionAndMapChanges()
    {
        var before = new ConversionProfile();
        var after = before.Clone();
        after.Charset = "jis0208";
        after.ExcludeSelfRef = false;

        string summary = ConversionProfile.FormatGroupedChanges(before, after, out int changed, out int unchanged);
        Assert.Equal(2, changed);
        Assert.Equal(25, unchanged);
        Assert.Contains("変更: 2件 / 維持: 25件", summary);
        Assert.Contains("[変換設定]", summary);
        Assert.Contains("出力文字集合: jis0213 → jis0208", summary);
        Assert.Contains("[マップ設定]", summary);
        Assert.Contains("自己参照を除外する: ON → OFF", summary);

        string none = ConversionProfile.FormatGroupedChanges(before, before.Clone(), out int c0, out int u0);
        Assert.Equal(0, c0);
        Assert.Equal(27, u0);
        Assert.Contains("変更: 0件 / 維持: 27件", none);
    }
}
