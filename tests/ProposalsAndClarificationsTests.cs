using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using JisDegradation.CommandLine;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public sealed class ProposalsAndClarificationsTests
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static byte[] Csv(string body) => Encoding.UTF8.GetBytes("\uFEFF" + body);

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jis-prop-" + Guid.NewGuid().ToString("N"));
        public TempDir() => Directory.CreateDirectory(Path);
        public string File(string name, string content, bool bom = true)
        {
            string p = System.IO.Path.Combine(Path, name);
            string d = System.IO.Path.GetDirectoryName(p);
            if (!string.IsNullOrEmpty(d)) Directory.CreateDirectory(d);
            System.IO.File.WriteAllBytes(p, bom ? Csv(content) : Utf8.GetBytes(content));
            return p;
        }
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, true); }
    }

    private static (int Code, string Output, string Error) Run(params string[] args)
    {
        using var outMs = new MemoryStream();
        using var err = new StringWriter();
        int code = Runner.Run(args, Stream.Null, outMs, err);
        return (code, Utf8.GetString(outMs.ToArray()), err.ToString());
    }

    private static string[] SplitCsvLine(string line)
    {
        var cols = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else inQuotes = false;
                }
                else sb.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { cols.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        cols.Add(sb.ToString());
        return cols.ToArray();
    }

    [Fact]
    public void DiagnosticsKindWithoutDiagnosticsCsvReturnsExit2()
    {
        var res = Run("validate-map", "--map", "builtin", "--diagnostics-kind", "chain");
        Assert.Equal(2, res.Code);
        Assert.Contains("--diagnostics-csv", res.Error);

        var resAll = Run("validate-map", "--map", "builtin", "--diagnostics-kind", "all");
        Assert.Equal(2, resAll.Code);
        Assert.Contains("--diagnostics-csv", resAll.Error);
    }

    [Fact]
    public void HideExcludedSelfRefSuppressesDiagnosticsWhileKeepingCount()
    {
        using var dir = new TempDir();
        // 😀,😀 is a self-ref outside JIS0213; 戊,😀 is a normal entry outside JIS0213; 髙,高 is normal
        string mapPath = dir.File("self_outside.csv", "縮退元,縮退先\r\n😀,😀\r\n戊,😀\r\n髙,高\r\n");
        string csvDefault = Path.Combine(dir.Path, "diag_default.csv");
        string csvHidden = Path.Combine(dir.Path, "diag_hidden.csv");

        // 既定 (--show-excluded-self-ref): 除外自己参照の診断と JIS0213 外の両方が出る
        var def = Run("validate-map", "--map", mapPath, "--diagnostics-csv", csvDefault);
        Assert.Equal(0, def.Code);
        Assert.Contains("自己参照除外 1件", def.Output);
        Assert.Contains("自己参照（除外）", def.Error);
        string defCsv = File.ReadAllText(csvDefault, Encoding.UTF8);
        Assert.Contains("自己参照,😀", defCsv);
        Assert.Contains("JIS0213範囲外,😀", defCsv);
        Assert.Contains("JIS0213範囲外,戊", defCsv);

        // --hide-excluded-self-ref: 除外自己参照行の診断・警告と JIS0213 外を抑止しつつ、件数は概要行に残す
        var hidden = Run("validate-map", "--map", mapPath, "--hide-excluded-self-ref", "--diagnostics-csv", csvHidden);
        Assert.Equal(0, hidden.Code);
        Assert.Contains("自己参照除外 1件", hidden.Output);
        Assert.DoesNotContain("自己参照（除外）", hidden.Error);
        string hidCsv = File.ReadAllText(csvHidden, Encoding.UTF8);
        Assert.DoesNotContain("自己参照,😀", hidCsv);
        Assert.DoesNotContain("JIS0213範囲外,😀", hidCsv);
        // 通常行の JIS0213 範囲外はそのまま残る
        Assert.Contains("JIS0213範囲外,戊", hidCsv);

        // 競合オプションは終了コード 2
        Assert.Equal(2, Run("validate-map", "--map", mapPath, "--keep-self-ref", "--hide-excluded-self-ref").Code);
        Assert.Equal(2, Run("validate-map", "--map", mapPath, "--show-excluded-self-ref", "--hide-excluded-self-ref").Code);
    }

    [Fact]
    public void ValidateMapStrictReturnsExit1OnWarningsAndExit3OnErrors()
    {
        using var dir = new TempDir();

        // 警告なし: 0
        Assert.Equal(0, Run("validate-map", "--map", "builtin", "--strict").Code);

        // 警告あり（重複）: 既定 0 / --strict 1 / --strict --quiet でも 1
        string dupMap = dir.File("dup.csv", "縮退元,縮退先\r\n髙,高\r\n髙,高\r\n");
        string diagCsv = Path.Combine(dir.Path, "dup_diag.csv");
        Assert.Equal(0, Run("validate-map", "--map", dupMap).Code);
        var strictDup = Run("validate-map", "--map", dupMap, "--strict", "--diagnostics-csv", diagCsv);
        Assert.Equal(1, strictDup.Code);
        Assert.True(File.Exists(diagCsv));
        Assert.Contains("重複", File.ReadAllText(diagCsv, Encoding.UTF8));
        Assert.Equal(1, Run("validate-map", "--map", dupMap, "--strict", "--quiet").Code);

        // 除外自己参照のみ: 既定では警告ありなので --strict で 1、--hide-excluded-self-ref 併用で 0
        string selfMap = dir.File("self_only.csv", "縮退元,縮退先\r\n髙,高\r\n甲,甲\r\n");
        Assert.Equal(1, Run("validate-map", "--map", selfMap, "--strict").Code);
        Assert.Equal(0, Run("validate-map", "--map", selfMap, "--strict", "--hide-excluded-self-ref").Code);

        // 検証エラー（循環）: --strict があっても終了コード 3 が優先
        string cycleMap = dir.File("cycle.csv", "縮退元,縮退先\r\n甲,乙\r\n乙,甲\r\n");
        Assert.Equal(3, Run("validate-map", "--map", cycleMap, "--strict").Code);
    }

    [Fact]
    public void ParallelJobsMatchesSequentialDeterministically()
    {
        using var dir = new TempDir();
        string inDir = Path.Combine(dir.Path, "in");
        string out1 = Path.Combine(dir.Path, "out1");
        string out4 = Path.Combine(dir.Path, "out4");
        string csv1 = Path.Combine(dir.Path, "log1.csv");
        string csv4 = Path.Combine(dir.Path, "log4.csv");
        string txt1 = Path.Combine(dir.Path, "log1.txt");
        string txt4 = Path.Combine(dir.Path, "log4.txt");

        // 不正な --jobs は終了コード 2
        Assert.Equal(2, Run("convert", "--input-dir", inDir, "--output-dir", out1, "--jobs", "0").Code);
        Assert.Equal(2, Run("convert", "--input-dir", inDir, "--output-dir", out1, "--jobs", "65").Code);
        Assert.Equal(2, Run("convert", "--input-dir", inDir, "--output-dir", out1, "--jobs", "abc").Code);

        for (int i = 0; i < 16; i++)
        {
            string body = (i % 3 == 0 ? "髙﨑𠮷😀か゚" : i % 3 == 1 ? "通常の日本語テキスト" : "髙と𠮷とテスト") + "_" + i + "\r\n";
            dir.File(Path.Combine("in", $"f{i:D2}.txt"), body, bom: false);
        }

        var r1 = Run("convert", "--input-dir", inDir, "--output-dir", out1, "--input-encoding", "utf8",
            "--output-encoding", "utf8-bom", "--charset", "jis0213", "--map", "builtin",
            "--csv-log", csv1, "--log", txt1, "--details", "--verbose", "--jobs", "1");
        var r4 = Run("convert", "--input-dir", inDir, "--output-dir", out4, "--input-encoding", "utf8",
            "--output-encoding", "utf8-bom", "--charset", "jis0213", "--map", "builtin",
            "--csv-log", csv4, "--log", txt4, "--details", "--verbose", "--jobs", "4");

        Assert.Equal(1, r1.Code);
        Assert.Equal(r1.Code, r4.Code);

        // 全出力ファイルのバイト列が完全一致
        for (int i = 0; i < 16; i++)
        {
            byte[] b1 = File.ReadAllBytes(Path.Combine(out1, $"f{i:D2}.txt"));
            byte[] b4 = File.ReadAllBytes(Path.Combine(out4, $"f{i:D2}.txt"));
            Assert.Equal(b1, b4);
        }

        // 詳細CSVの行順と内容（Time/ElapsedMs/Outputパスを除く）が完全一致
        string[] lines1 = File.ReadAllLines(csv1, Encoding.UTF8);
        string[] lines4 = File.ReadAllLines(csv4, Encoding.UTF8);
        Assert.Equal(lines1.Length, lines4.Length);
        Assert.Equal(lines1[0], lines4[0]);
        string[] headers = SplitCsvLine(lines1[0].TrimStart('﻿'));
        for (int i = 1; i < lines1.Length; i++)
        {
            string[] c1 = SplitCsvLine(lines1[i]);
            string[] c4 = SplitCsvLine(lines4[i]);
            Assert.Equal(c1.Length, c4.Length);
            for (int col = 0; col < c1.Length; col++)
            {
                string h = headers[col];
                if (h == "Time" || h == "Output" || h == "ElapsedMs") continue;
                Assert.Equal(c1[col], c4[col]);
            }
        }

        // stderr の verbose 行・サマリー行順も一致
        Assert.Equal(r1.Error, r4.Error);
    }

    [Fact]
    public void ParallelJobsErrorHandlingContinueAndStop()
    {
        using var dir = new TempDir();
        string inDir = Path.Combine(dir.Path, "in");
        string outCont = Path.Combine(dir.Path, "out_cont");
        string outStop = Path.Combine(dir.Path, "out_stop");

        dir.File(Path.Combine("in", "a_ok.txt"), "髙", bom: false);
        dir.File(Path.Combine("in", "b_bad.txt"), "😀", bom: false);
        dir.File(Path.Combine("in", "c_ok.txt"), "﨑", bom: false);
        dir.File(Path.Combine("in", "d_ok.txt"), "𠮷", bom: false);

        // --continue-on-error ON: 全ファイル処理し、失敗ありで終了コード 7
        var cont = Run("convert", "--input-dir", inDir, "--output-dir", outCont, "--input-encoding", "utf8",
            "--on-unmappable", "abort", "--continue-on-error", "--jobs", "3");
        Assert.Equal(7, cont.Code);
        Assert.True(File.Exists(Path.Combine(outCont, "a_ok.txt")));
        Assert.False(File.Exists(Path.Combine(outCont, "b_bad.txt")));
        Assert.True(File.Exists(Path.Combine(outCont, "c_ok.txt")));
        Assert.True(File.Exists(Path.Combine(outCont, "d_ok.txt")));
        // 出力順はファイル順（a_ok -> b_bad -> c_ok -> d_ok）
        int idxA = cont.Error.IndexOf("a_ok.txt", StringComparison.Ordinal);
        int idxB = cont.Error.IndexOf("b_bad.txt", StringComparison.Ordinal);
        int idxC = cont.Error.IndexOf("c_ok.txt", StringComparison.Ordinal);
        int idxD = cont.Error.IndexOf("d_ok.txt", StringComparison.Ordinal);
        Assert.True(idxA >= 0 && idxA < idxB && idxB < idxC && idxC < idxD);

        // --continue-on-error OFF: 失敗で終了コード 7、失敗ファイルは出力されない
        var stop = Run("convert", "--input-dir", inDir, "--output-dir", outStop, "--input-encoding", "utf8",
            "--on-unmappable", "abort", "--jobs", "2");
        Assert.Equal(7, stop.Code);
        Assert.False(File.Exists(Path.Combine(outStop, "b_bad.txt")));
        Assert.Contains("b_bad.txt", stop.Error);
    }

    [Fact]
    public void ConversionProfileRoundTripValidationAndDiff()
    {
        var def = new ConversionProfile();
        string json = def.ToJson();
        var parsed = ConversionProfile.Parse("\uFEFF" + json);
        Assert.Empty(ConversionProfile.DescribeChanges(def, parsed));

        var custom = new ConversionProfile
        {
            InputEncoding = "cp932",
            OutputEncoding = "utf8",
            Charset = "jis0208",
            UnmappableAction = "abort",
            Replacement = "?",
            Overwrite = true,
            Backup = false,
            ContinueOnError = true,
            Collision = "replace",
            Jobs = 4,
            PdfLimit = 1000,
            Detailed = true,
            Anonymous = true,
            ExcelSafe = true,
            DiagnosticsLevel = "quiet",
            WarningsAsSuccess = true,
            Map = @"C:\maps\custom ""v2"".csv",
            MapHasHeader = false,
            ExcludeSelfRef = true,
            HideExcludedSelfRef = true,
            ResolveChains = false,
            StrictValidate = true,
            DiagnosticsKind = "chain,cycle",
            MapFilterSourceRange = "jis0213",
            MapFilterTargetRange = "jis0208",
            MapFilterIncludeCommon = true,
            MapFilterSort = "conversion"
        };

        string customJson = custom.ToJson();
        var roundTripped = ConversionProfile.Parse(customJson);
        Assert.Empty(ConversionProfile.DescribeChanges(custom, roundTripped));

        var diffs = ConversionProfile.DescribeChanges(def, roundTripped);
        Assert.Contains(diffs, d => d.Contains("入力符号化: utf8 → cp932"));
        Assert.Contains(diffs, d => d.Contains("並列実行数: 1 → 4"));
        Assert.Contains(diffs, d => d.Contains("除外自己参照の診断を抑止: OFF → ON"));
        Assert.Contains(diffs, d => d.Contains("警告もエラー扱い (--strict): OFF → ON"));
        Assert.Contains(diffs, d => d.Contains("診断出力の種別: all → chain,cycle"));

        // 異常系: 壊れたJSON・未知のキー・バージョン違い・値の範囲外・型不正・組合せ不正
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse(""));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{broken"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2} trailing"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2, \"version\": 1}"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"charset\": \"jis0208\"}"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 99}"));
        var unknownEx = Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2, \"futureKey\": true}"));
        Assert.Contains("futureKey", unknownEx.Message);
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2, \"jobs\": 0}"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2, \"jobs\": 65}"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2, \"jobs\": \"4\"}"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2, \"pdfLimit\": -1}"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2, \"charset\": \"sjis\"}"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2, \"diagnosticsKind\": \"bogus\"}"));
        Assert.Throws<ArgumentException>(() => ConversionProfile.Parse("{\"version\": 2, \"excludeSelfRef\": false, \"hideExcludedSelfRef\": true}"));
    }

    [Fact]
    public void ShellCommandRoundTripWithNewOptions()
    {
        string[] args =
        {
            "validate-map", "--map", @"C:\data\my map.csv", "--hide-excluded-self-ref",
            "--diagnostics-csv", @"C:\data\diag.csv", "--diagnostics-kind", "chain,cycle", "--strict"
        };
        string argsFile = Path.Combine(Path.GetTempPath(), "jis-prop-" + Guid.NewGuid().ToString("N") + ".args");
        File.WriteAllText(argsFile, ShellCommand.Pack(args), Encoding.ASCII);
        try
        {
            string[] expanded = ShellCommand.Expand(new[] { "--args-file", argsFile });
            Assert.Equal(args, expanded);
        }
        finally { File.Delete(argsFile); }
        string ps = ShellCommand.Format(@"C:\tools\JisDegradation.Cli.exe", args, powerShell: true, script: false);
        Assert.Contains("--hide-excluded-self-ref", ps);
        Assert.Contains("--diagnostics-kind", ps);
        Assert.Contains("--strict", ps);
    }
}
