using System;
using System.IO;
using System.Text;
using System.Threading;
using JisDegradation.CommandLine;
using Xunit;

namespace Tests;

public sealed class ProfileConfigTests : IDisposable
{
    private readonly string root;

    public ProfileConfigTests()
    {
        root = Path.Combine(Path.GetTempPath(), "jisdeg-profile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private static (int Code, string StdOut, string StdErr) RunCli(string baseDir, params string[] args)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var error = new StringWriter();
        int code = Runner.Run(args, input, output, error, CancellationToken.None, null, baseDir);
        string stdout = Encoding.UTF8.GetString(output.ToArray());
        return (code, stdout, error.ToString());
    }

    [Fact]
    public void Precedence_Builtin_DefaultProfile_ExplicitProfile_CliOverride()
    {
        // Layer 2: EXE-dir default profile sets charset=jis0208, replacement=？, warningsAsSuccess=true
        string defaultPath = Path.Combine(root, ConversionProfile.DefaultFileName);
        File.WriteAllText(defaultPath,
            "{\n  \"version\": 2,\n  \"charset\": \"jis0208\",\n  \"outputEncoding\": \"utf8\",\n  \"replacement\": \"？\",\n  \"warningsAsSuccess\": true\n}\n",
            new UTF8Encoding(false));

        // 1) Default profile alone: 﨑 (JIS0213外・JIS0208外) -> ？, warningsAsSuccess=true -> exit 0
        var r1 = RunCli(root, "convert-text", "--text", "髙😀");
        Assert.Equal(0, r1.Code);
        Assert.Equal("高？", r1.StdOut);
        Assert.Contains("プロファイル読込:", r1.StdErr);
        Assert.Contains("(既定)", r1.StdErr);

        // 2) Layer 3: Explicit --profile layers over default profile (overrides replacement to "*", keeps warningsAsSuccess=true & outputEncoding=utf8)
        string explicitPath = Path.Combine(root, "custom.json");
        File.WriteAllText(explicitPath,
            "{\n  \"version\": 2,\n  \"replacement\": \"*\"\n}\n",
            new UTF8Encoding(false));
        var r2 = RunCli(root, "convert-text", "--text", "髙😀", "--profile", explicitPath);
        Assert.Equal(0, r2.Code);
        Assert.Equal("高*", r2.StdOut);

        // 3) Layer 4: Explicit CLI overrides explicit --profile (replacement -> "!", warningsAsSuccess -> OFF via --no-warnings-as-success)
        var r3 = RunCli(root, "convert-text", "--text", "髙😀", "--profile", explicitPath, "--replacement", "!", "--no-warnings-as-success");
        Assert.Equal(1, r3.Code);
        Assert.Equal("高!", r3.StdOut);

        // 4) --no-profile ignores default profile completely (returns to builtin defaults: utf8-bom, 〓, exit 1)
        var r4 = RunCli(root, "convert-text", "--text", "髙😀", "--no-profile");
        Assert.Equal(1, r4.Code);
        Assert.Equal("\uFEFF高〓", r4.StdOut);
        Assert.DoesNotContain("プロファイル読込:", r4.StdErr);
    }

    [Fact]
    public void BrokenDefaultProfile_ReturnsExitCode2WithHint_AndNoProfileBypassesIt()
    {
        string defaultPath = Path.Combine(root, ConversionProfile.DefaultFileName);
        File.WriteAllText(defaultPath, "{ broken json", new UTF8Encoding(false));

        var failed = RunCli(root, "convert-text", "--text", "あ");
        Assert.Equal(2, failed.Code);
        Assert.Contains("--no-profile", failed.StdErr);
        Assert.Contains(ConversionProfile.DefaultFileName, failed.StdErr);

        var bypassed = RunCli(root, "convert-text", "--text", "あ", "--no-profile");
        Assert.Equal(0, bypassed.Code);
        Assert.Equal("\uFEFFあ", bypassed.StdOut);
    }

    [Fact]
    public void ExplicitProfile_RejectsVersion1UnknownKeyMissingFileAndConflictingNoProfile()
    {
        string v1Path = Path.Combine(root, "v1.json");
        File.WriteAllText(v1Path, "{\"version\": 1, \"charset\": \"jis0208\"}", new UTF8Encoding(false));
        Assert.Equal(2, RunCli(root, "convert-text", "--text", "あ", "--profile", v1Path).Code);

        string badKeyPath = Path.Combine(root, "badkey.json");
        File.WriteAllText(badKeyPath, "{\"version\": 2, \"unknownOpt\": true}", new UTF8Encoding(false));
        var badKey = RunCli(root, "convert-text", "--text", "あ", "--profile", badKeyPath);
        Assert.Equal(2, badKey.Code);
        Assert.Contains("unknownOpt", badKey.StdErr);

        Assert.Equal(2, RunCli(root, "convert-text", "--text", "あ", "--profile", Path.Combine(root, "missing.json")).Code);
        Assert.Equal(2, RunCli(root, "convert-text", "--text", "あ", "--profile", v1Path, "--no-profile").Code);
    }

    [Fact]
    public void BidirectionalBooleanOverrides_WorkInBothDirections()
    {
        // Map with self-ref (甲→甲) so --strict triggers exit 1 unless --no-strict or --hide-excluded-self-ref
        string mapPath = Path.Combine(root, "selfref.csv");
        File.WriteAllText(mapPath, "縮退元,縮退先\r\n甲,甲\r\n髙,高\r\n", new UTF8Encoding(true));

        string profPath = Path.Combine(root, "map-strict.json");
        File.WriteAllText(profPath,
            "{\n  \"version\": 2,\n  \"map\": \"selfref.csv\",\n  \"strictValidate\": true,\n  \"diagnosticsLevel\": \"quiet\"\n}\n",
            new UTF8Encoding(false));

        // Relative map path resolved from profile directory; strictValidate=true -> exit 1
        var r1 = RunCli(root, "validate-map", "--profile", profPath);
        Assert.Equal(1, r1.Code);
        Assert.Equal("", r1.StdErr); // quiet from profile

        // Override strictValidate OFF (--no-strict) and diagnosticsLevel back to summary (--summary)
        var r2 = RunCli(root, "validate-map", "--profile", profPath, "--no-strict", "--summary");
        Assert.Equal(0, r2.Code);
        Assert.Contains("プロファイル読込:", r2.StdErr);
    }

    [Fact]
    public void ProfileOverwriteTrue_RequiresNoOverwriteWhenOutputDirSpecified()
    {
        string inFile = Path.Combine(root, "in.txt");
        string outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(outDir);
        File.WriteAllText(inFile, "髙", new UTF8Encoding(false));

        string profPath = Path.Combine(root, "overwrite.json");
        File.WriteAllText(profPath, "{\"version\": 2, \"overwrite\": true, \"outputEncoding\": \"utf8\"}", new UTF8Encoding(false));

        // Conflict without --no-overwrite
        var conflict = RunCli(root, "convert", "--input", inFile, "--output-dir", outDir, "--profile", profPath);
        Assert.Equal(2, conflict.Code);
        Assert.Contains("--no-overwrite", conflict.StdErr);

        // Clean override with --no-overwrite
        var ok = RunCli(root, "convert", "--input", inFile, "--output-dir", outDir, "--profile", profPath, "--no-overwrite");
        Assert.Equal(0, ok.Code);
        Assert.Equal("高", File.ReadAllText(Path.Combine(outDir, "in.txt"), new UTF8Encoding(false)));
    }

    [Fact]
    public void GuiSavedProfile_WorksInCli_AndCompactCliProfile_LoadsInGui()
    {
        // GUI-style full export -> CLI filter-map and convert-text
        var guiProfile = new ConversionProfile
        {
            OutputEncoding = "utf8",
            Charset = "jis0208",
            Replacement = "?",
            WarningsAsSuccess = true,
            MapFilterSourceRange = "cp932",
            MapFilterTargetRange = "jis0208",
            MapFilterSort = "conversion"
        };
        string guiPath = Path.Combine(root, "gui-exported.json");
        File.WriteAllText(guiPath, guiProfile.ToJson(), new UTF8Encoding(false));

        var conv = RunCli(root, "convert-text", "--text", "髙😀", "--profile", guiPath);
        Assert.Equal(0, conv.Code);
        Assert.Equal("高?", conv.StdOut);

        // filter-map using profile without repeating --source-range/--target-range/--sort
        var filt = RunCli(root, "filter-map", "--profile", guiPath, "--dry-run");
        Assert.Equal(0, filt.Code);
        Assert.Contains("元:cp932 先:jis0208 順:conversion", filt.StdErr);

        // Compact CLI profile -> Parse back (same as GUI LoadProfile)
        string compactJson = guiProfile.ToJson(compact: true);
        Assert.DoesNotContain("\"pdfLimit\"", compactJson);
        var loaded = ConversionProfile.Parse(compactJson);
        Assert.Empty(ConversionProfile.DescribeChanges(guiProfile, loaded));
    }

    [Fact]
    public void InspectChar_UsesProfileCharsetEncodingAndMap()
    {
        string mapPath = Path.Combine(root, "custom-map.csv");
        File.WriteAllText(mapPath, "縮退元,縮退先\r\n髙,山\r\n", new UTF8Encoding(true));

        string profPath = Path.Combine(root, "inspect.json");
        File.WriteAllText(profPath,
            "{\n  \"version\": 2,\n  \"map\": \"custom-map.csv\",\n  \"charset\": \"jis0208\",\n  \"outputEncoding\": \"cp932\"\n}\n",
            new UTF8Encoding(false));

        var r = RunCli(root, "inspect-char", "--char", "髙", "--profile", profPath);
        Assert.Equal(0, r.Code);
        Assert.Contains("マップ 山 候補出力可 True", r.StdOut);
    }
}
