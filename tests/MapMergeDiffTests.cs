using System;
using System.IO;
using System.Linq;
using System.Text;
using JisDegradation.CommandLine;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public class MapMergeDiffTests
{
    private static (int Code, string Out, string Err) RunCli(params string[] args)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var error = new StringWriter();
        int code = Runner.Run(args, input, output, error);
        return (code, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }

    [Fact]
    public void MergeMap_OverrideAndAdd_SucceedsAndResolvesChains()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_merge_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string basePath = Path.Combine(dir, "base.csv");
            string ov1Path = Path.Combine(dir, "ov1.csv");
            string ov2Path = Path.Combine(dir, "ov2.csv");
            string outPath = Path.Combine(dir, "merged.csv");

            File.WriteAllText(basePath, "縮退元,縮退先\r\n髙,高\r\n﨑,崎\r\n", new UTF8Encoding(true));
            File.WriteAllText(ov1Path, "縮退元,縮退先\r\n髙,髙2\r\n㈱,(株)\r\n", new UTF8Encoding(true));
            File.WriteAllText(ov2Path, "縮退元,縮退先\r\n髙2,高3\r\n", new UTF8Encoding(true));

            var res = RunCli("merge-map", "--base", basePath, "--override", ov1Path, "--override", ov2Path, "--output", outPath);
            Assert.Equal(0, res.Code);
            Assert.Contains("追加 2 / 上書き 1", res.Err);
            Assert.True(File.Exists(outPath));

            var merged = DegradationMap.Validate(File.ReadAllBytes(outPath), true);
            Assert.NotNull(merged.Map);
            // 髙 -> 髙2 -> 高3 resolved by ResolveChains
            Assert.Equal("高3", merged.Map.Entries["髙"]);
            Assert.Equal("崎", merged.Map.Entries["﨑"]);
            Assert.Equal("(株)", merged.Map.Entries["㈱"]);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void MergeMap_OnConflictError_FailsWithExitCode3()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_merge_err_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string basePath = Path.Combine(dir, "base.csv");
            string ovPath = Path.Combine(dir, "ov.csv");
            string outPath = Path.Combine(dir, "merged.csv");

            File.WriteAllText(basePath, "縮退元,縮退先\r\n髙,高\r\n", new UTF8Encoding(true));
            File.WriteAllText(ovPath, "縮退元,縮退先\r\n髙,ハシゴ高\r\n", new UTF8Encoding(true));

            var res = RunCli("merge-map", "--base", basePath, "--override", ovPath, "--on-conflict", "error", "--output", outPath);
            Assert.Equal(3, res.Code);
            Assert.Contains("競合", res.Err);
            Assert.False(File.Exists(outPath));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void MergeMap_BuiltinBaseAndDryRun_DoesNotWriteOutput()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_merge_dry_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string ovPath = Path.Combine(dir, "ov.csv");
            string outPath = Path.Combine(dir, "merged.csv");
            File.WriteAllText(ovPath, "縮退元,縮退先\r\n𠮟,叱\r\n", new UTF8Encoding(true));

            var res = RunCli("merge-map", "--base", "builtin", "--override", ovPath, "--sort", "conversion", "--dry-run");
            Assert.Equal(0, res.Code);
            Assert.Contains("(Dry Run)", res.Err);
            Assert.False(File.Exists(outPath));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void MergeMap_ExistingOutputAndInvalidArgs_ReturnExpectedExitCodes()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_merge_arg_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string ovPath = Path.Combine(dir, "ov.csv");
            string outPath = Path.Combine(dir, "merged.csv");
            File.WriteAllText(ovPath, "縮退元,縮退先\r\n髙,高\r\n", new UTF8Encoding(true));
            File.WriteAllText(outPath, "existing", new UTF8Encoding(true));

            Assert.Equal(2, RunCli("merge-map").Code);
            Assert.Equal(2, RunCli("merge-map", "--override", ovPath).Code);
            Assert.Equal(2, RunCli("merge-map", "--override", ovPath, "--on-conflict", "invalid", "--output", outPath + ".new").Code);
            Assert.Equal(6, RunCli("merge-map", "--override", ovPath, "--output", outPath).Code);
            Assert.Equal(3, RunCli("merge-map", "--override", Path.Combine(dir, "missing.csv"), "--output", outPath + ".new").Code);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DiffMap_TextAndCsv_OutputsAddedRemovedModified()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_diff_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string oldPath = Path.Combine(dir, "old.csv");
            string newPath = Path.Combine(dir, "new.csv");
            string csvOut = Path.Combine(dir, "diff.csv");

            File.WriteAllText(oldPath, "縮退元,縮退先\r\n髙,高\r\n﨑,崎\r\n①,(1)\r\n", new UTF8Encoding(true));
            File.WriteAllText(newPath, "縮退元,縮退先\r\n髙,高\r\n﨑,山崎\r\n㈱,=SUM(1)\r\n", new UTF8Encoding(true));

            var txtRes = RunCli("diff-map", "--old", oldPath, "--new", newPath);
            Assert.Equal(0, txtRes.Code);
            Assert.Contains("追加 1件 / 削除 1件 / 変更 1件 / 同一 1件", txtRes.Out);
            Assert.Contains("+ ㈱", txtRes.Out);
            Assert.Contains("- ①", txtRes.Out);
            Assert.Contains("~ 﨑", txtRes.Out);

            var csvRes = RunCli("diff-map", "--old", oldPath, "--new", newPath, "--format", "csv", "--excel-safe", "--output", csvOut);
            Assert.Equal(0, csvRes.Code);
            string csv = File.ReadAllText(csvOut, Encoding.UTF8);
            Assert.Contains("kind,source,source_codepoints,old_target,old_target_codepoints,new_target,new_target_codepoints", csv);
            Assert.Contains("removed,①", csv);
            Assert.Contains("modified,﨑", csv);
            Assert.Contains("added,㈱", csv);
            Assert.Contains("'=SUM(1)", csv);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DiffMap_InvalidArgsAndMissingFile_ReturnExpectedExitCodes()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_diff_err_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string valid = Path.Combine(dir, "valid.csv");
            File.WriteAllText(valid, "縮退元,縮退先\r\n髙,高\r\n", new UTF8Encoding(true));

            Assert.Equal(2, RunCli("diff-map").Code);
            Assert.Equal(2, RunCli("diff-map", "--old", valid, "--new", valid, "--format", "json").Code);
            Assert.Equal(3, RunCli("diff-map", "--old", valid, "--new", Path.Combine(dir, "missing.csv")).Code);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
