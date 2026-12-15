using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using JisDegradation.CommandLine;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public sealed class SearchAndMapFeaturesTests
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static byte[] Csv(string body) => Encoding.UTF8.GetBytes("\uFEFF" + body);

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jis-sm-" + Guid.NewGuid().ToString("N"));
        public TempDir() => Directory.CreateDirectory(Path);
        public string File(string name, string content)
        {
            string p = System.IO.Path.Combine(Path, name);
            System.IO.File.WriteAllBytes(p, Csv(content));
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

    [Fact]
    public void SelfReferenceExcludedByDefaultAndOptOutRestoresLegacy()
    {
        byte[] data = Csv("縮退元,縮退先\r\n高,高\r\n髙,高\r\n");

        // Default ON (U1=B): 高->高 is excluded
        var def = DegradationMap.Validate(data, true);
        Assert.Empty(def.Errors);
        Assert.NotNull(def.Map);
        Assert.Equal(1, def.ExcludedSelfReferenceCount);
        Assert.Equal(1, def.Map.ExcludedSelfReferenceCount);
        Assert.Single(def.Map.Entries);
        Assert.False(def.Map.Entries.ContainsKey("高"));
        Assert.Contains(def.Warnings, w => w.Contains("自己参照（除外）"));
        Assert.Contains(def.Diagnostics, d => d.Kind == MapDiagnosticKind.SelfReference && d.Source == "高");

        var convDef = new DegradationEngine(def.Map).Convert("高髙", new DegradationOptions());
        Assert.Equal("高高", convDef.OutputText);
        Assert.Equal(1, convDef.Statistics.Unchanged);
        Assert.Equal(1, convDef.Statistics.Mapped);
        Assert.Equal(1, convDef.Statistics.Converted);

        // Opt-out (keep-self-ref): 高->高 is kept
        var kept = DegradationMap.Validate(data, true, new MapLoadOptions { ExcludeSelfReferences = false, ResolveChains = true });
        Assert.Empty(kept.Errors);
        Assert.NotNull(kept.Map);
        Assert.Equal(0, kept.ExcludedSelfReferenceCount);
        Assert.Equal(2, kept.Map.Entries.Count);
        Assert.Equal("高", kept.Map.Entries["高"]);
        var convKept = new DegradationEngine(kept.Map).Convert("高髙", new DegradationOptions());
        Assert.Equal("高高", convKept.OutputText);
        Assert.Equal(0, convKept.Statistics.Unchanged);
        Assert.Equal(2, convKept.Statistics.Mapped);
        Assert.Equal(2, convKept.Statistics.Converted);
    }

    [Fact]
    public void AllSelfReferencesExcludedFailsValidation()
    {
        var r = DegradationMap.Validate(Csv("縮退元,縮退先\r\n高,高\r\n吉,吉\r\n"), true);
        Assert.Null(r.Map);
        Assert.Contains(r.Errors, e => e.Contains("有効なデータ行がありません"));
        Assert.Equal(2, r.ExcludedSelfReferenceCount);
    }

    [Fact]
    public void NonCyclicChainsResolvedByDefaultAndOptOutUsesSingleHop()
    {
        // Linear chain + diamond + self-ref interacting with chain
        byte[] data = Csv("縮退元,縮退先\r\n甲,乙\r\n乙,丙\r\n丁,乙\r\n戊,己\r\n己,己\r\n");

        // Default ON (U1=B, U2=B): 己->己 excluded first, so 戊->己 terminates cleanly; 甲->丙, 丁->丙
        var def = DegradationMap.Validate(data, true);
        Assert.Empty(def.Errors);
        Assert.NotNull(def.Map);
        Assert.Equal(1, def.ExcludedSelfReferenceCount);
        Assert.Equal(2, def.ResolvedChainCount);
        Assert.Equal("丙", def.Map.Entries["甲"]);
        Assert.Equal("丙", def.Map.Entries["乙"]);
        Assert.Equal("丙", def.Map.Entries["丁"]);
        Assert.Equal("己", def.Map.Entries["戊"]);
        Assert.Equal("甲 → 乙 → 丙", def.Map.ChainPaths["甲"]);

        var outDef = new DegradationEngine(def.Map).Convert("甲乙丁戊", new DegradationOptions());
        Assert.Equal("丙丙丙己", outDef.OutputText);
        Assert.Equal(4, outDef.Statistics.Mapped);
        Assert.Equal(4, outDef.Statistics.Converted);

        // Opt-out (--no-resolve-chains): single-hop applied
        var noChain = DegradationMap.Validate(data, true, new MapLoadOptions { ExcludeSelfReferences = true, ResolveChains = false });
        Assert.Empty(noChain.Errors);
        Assert.Equal(0, noChain.ResolvedChainCount);
        Assert.Equal("乙", noChain.Map.Entries["甲"]);
        Assert.Equal("丙", noChain.Map.Entries["乙"]);
        Assert.Equal("乙", noChain.Map.Entries["丁"]);
        Assert.Equal("乙丙乙己", new DegradationEngine(noChain.Map).Convert("甲乙丁戊", new DegradationOptions()).OutputText);
    }

    [Fact]
    public void CycleAndCycleEntryAreErrorsWhenResolvingChainsAndWarningsWhenDisabled()
    {
        byte[] data = Csv("縮退元,縮退先\r\nＡ,Ｂ\r\nＢ,Ａ\r\nＸ,Ａ\r\n甲,乙\r\n乙,丙\r\n");

        // U3=A: cycle and cycle-entry are validation errors when ResolveChains = true
        var def = DegradationMap.Validate(data, true);
        Assert.Null(def.Map);
        Assert.Equal(3, def.Errors.Count);
        Assert.Equal(2, def.Diagnostics.Count(d => d.Kind == MapDiagnosticKind.Cycle));
        Assert.Equal(1, def.Diagnostics.Count(d => d.Kind == MapDiagnosticKind.CycleEntry && d.Source == "Ｘ"));
        Assert.Equal(1, def.Diagnostics.Count(d => d.Kind == MapDiagnosticKind.Chain && d.Source == "甲"));

        // Opt-out (--no-resolve-chains): cycle and cycle-entry are warnings, map loads
        var optOut = DegradationMap.Validate(data, true, new MapLoadOptions { ResolveChains = false });
        Assert.Empty(optOut.Errors);
        Assert.NotNull(optOut.Map);
        Assert.Contains(optOut.Warnings, w => w.Contains("循環 ("));
        Assert.Contains(optOut.Warnings, w => w.Contains("循環合流 ("));
    }

    [Fact]
    public void MultiScalarExactChainResolvedButPartialRedecompositionIsNeverPerformed()
    {
        byte[] data = Csv("縮退元,縮退先\r\n㈱,(株)\r\n(株),株\r\n㈲,(有)\r\n有,ﾕｳ\r\n");
        var r = DegradationMap.Validate(data, true);
        Assert.Empty(r.Errors);
        Assert.NotNull(r.Map);
        // Exact match chain: ㈱ -> (株) -> 株
        Assert.Equal("株", r.Map.Entries["㈱"]);
        // Partial re-decomposition MUST NOT happen: ㈲ -> (有), even though 有 -> ﾕｳ exists
        Assert.Equal("(有)", r.Map.Entries["㈲"]);
        Assert.Equal("株(有)", new DegradationEngine(r.Map).Convert("㈱㈲", new DegradationOptions()).OutputText);
    }

    [Fact]
    public void LongChainDisplayIsTruncatedWithoutStackOverflow()
    {
        var sb = new StringBuilder("縮退元,縮退先\r\n");
        for (int i = 0; i < 25; i++)
            sb.Append((char)('A' + i)).Append(',').Append((char)('A' + i + 1)).Append("\r\n");
        var r = DegradationMap.Validate(Csv(sb.ToString()), true);
        Assert.Empty(r.Errors);
        Assert.NotNull(r.Map);
        Assert.Equal("Z", r.Map.Entries["A"]);
        Assert.Contains("（全25段）", r.Map.ChainPaths["A"]);
    }

    [Fact]
    public void InspectCharSupportsMultiScalarFixesCanOutputAndSeparatesMapWarnings()
    {
        using var dir = new TempDir();
        string mapPath = dir.File("map.csv", "縮退元,縮退先\r\n高,高\r\n甲,乙\r\n乙,丙\r\n㈱,(株)\r\nｶﾞ,ガ\r\n");

        // Bug 2: inspect-char stdout & stderr must NOT contain map warnings
        var rChain = Run("inspect-char", "--char", "甲", "--map", mapPath);
        Assert.Equal(0, rChain.Code);
        Assert.Contains("マップ 丙 (連鎖解決: 甲 → 乙 → 丙) 候補出力可 True", rChain.Output);
        Assert.DoesNotContain("自己参照", rChain.Output);
        Assert.DoesNotContain("自己参照", rChain.Error);

        // Bug B-03: multi-scalar target (株) must report 候補出力可 True
        var rTarget = Run("inspect-char", "--char", "㈱", "--map", mapPath);
        Assert.Equal(0, rTarget.Code);
        Assert.Contains("マップ (株) 候補出力可 True", rTarget.Output);

        // Bug 1 / U5=A: multi-scalar sources and non-0213 sequences (IVS, emoji+VS16, NFD, ｶﾞ)
        var rMulti = Run("inspect-char", "--char", "ｶﾞ", "--map", mapPath);
        Assert.Equal(0, rMulti.Code);
        Assert.Contains("複数スカラー: 2個", rMulti.Output);
        Assert.Contains("マップ ガ 候補出力可 True", rMulti.Output);

        var rEmoji = Run("inspect-char", "--char", "⁉️", "--map", mapPath);
        Assert.Equal(0, rEmoji.Code);
        Assert.Contains("U+2049 U+FE0F", rEmoji.Output);
        Assert.Contains("[1/2]", rEmoji.Output);
        Assert.Contains("[2/2]", rEmoji.Output);

        var rIvs = Run("inspect-char", "--codepoint", "U+845B U+E0100", "--map", mapPath);
        Assert.Equal(0, rIvs.Code);
        Assert.Contains("U+845B U+E0100", rIvs.Output);

        // U6=A: broken or missing external map still displays character attributes + explicit map error
        string brokenPath = dir.File("broken.csv", "縮退元,縮退先\r\nＡ,Ｂ\r\nＢ,Ａ\r\n");
        var rBroken = Run("inspect-char", "--char", "😀", "--map", brokenPath);
        Assert.Equal(0, rBroken.Code);
        Assert.Contains("U+1F600", rBroken.Output);
        Assert.Contains("マップ 読込エラー", rBroken.Output);

        // B-05: invalid codepoints return Japanese error
        var rSurrogate = Run("inspect-char", "--codepoint", "U+D800");
        Assert.Equal(2, rSurrogate.Code);
        Assert.Contains("サロゲート不可", rSurrogate.Error);
    }

    [Fact]
    public void ValidateMapDiagnosticsCsvFilterSearchAndOverwriteProtection()
    {
        using var dir = new TempDir();
        string mapPath = dir.File("diag.csv", "縮退元,縮退先\r\n高,高\r\n甲,乙\r\n乙,丙\r\n髙,高\r\n髙,高\r\n");
        string diagCsv = Path.Combine(dir.Path, "out-diag.csv");
        string filteredCsv = Path.Combine(dir.Path, "out-chain.csv");

        var r1 = Run("validate-map", "--map", mapPath, "--diagnostics-csv", diagCsv, "--search", "U+7532");
        Assert.Equal(0, r1.Code);
        Assert.Contains("診断: エラー 0 / 自己参照 1 / 連鎖 1 / 循環 0 / 循環合流 0 / 重複 1 / JIS0213外 0", r1.Output);
        Assert.Contains("自己参照除外 1件 / 連鎖解決 1件", r1.Output);
        Assert.Contains("検索 \"U+7532\" 一致 1件", r1.Output);
        Assert.True(File.Exists(diagCsv));
        byte[] csvBytes = File.ReadAllBytes(diagCsv);
        Assert.True(csvBytes.Length >= 3 && csvBytes[0] == 0xEF && csvBytes[1] == 0xBB && csvBytes[2] == 0xBF);
        string csvText = Utf8.GetString(csvBytes, 3, csvBytes.Length - 3);
        Assert.Contains("行番号,種別,縮退元,縮退元コードポイント,縮退先,縮退先コードポイント,終端縮退先,連鎖段数,詳細", csvText);
        Assert.Contains("自己参照", csvText);
        Assert.Contains("連鎖", csvText);
        Assert.Contains("重複", csvText);

        // No silent overwrite (exit 6)
        var rOverwrite = Run("validate-map", "--map", mapPath, "--diagnostics-csv", diagCsv);
        Assert.Equal(6, rOverwrite.Code);

        // Filter by kind
        var rKind = Run("validate-map", "--map", mapPath, "--diagnostics-csv", filteredCsv, "--diagnostics-kind", "chain");
        Assert.Equal(0, rKind.Code);
        var lines = File.ReadAllLines(filteredCsv, Encoding.UTF8);
        Assert.Equal(2, lines.Length); // header + 1 chain row
        Assert.Contains("甲 → 乙 → 丙", lines[1]);

        // B-06 & B-07: search starting with "--" and 0 matches
        var rDash = Run("validate-map", "--map", mapPath, "--search", "--none");
        Assert.Equal(0, rDash.Code);
        Assert.Contains("検索 \"--none\" 一致 0件", rDash.Output);

        // Diagnostics CSV is STILL written even when cycle causes exit code 3
        string cyclePath = dir.File("cycle.csv", "縮退元,縮退先\r\nＡ,Ｂ\r\nＢ,Ａ\r\nＸ,Ａ\r\n");
        string cycleDiag = Path.Combine(dir.Path, "cycle-diag.csv");
        var rCycle = Run("validate-map", "--map", cyclePath, "--diagnostics-csv", cycleDiag);
        Assert.Equal(3, rCycle.Code);
        Assert.True(File.Exists(cycleDiag));
        string cycleText = File.ReadAllText(cycleDiag, Encoding.UTF8);
        Assert.Contains("循環", cycleText);
        Assert.Contains("循環合流", cycleText);
    }

    [Fact]
    public void CliConvertAndFilterMapSupportDefaultAndOptOutFlags()
    {
        using var dir = new TempDir();
        string mapPath = dir.File("cm.csv", "縮退元,縮退先\r\n高,高\r\n甲,乙\r\n乙,丙\r\n");
        string outFiltered = Path.Combine(dir.Path, "filtered.csv");

        // convert-text default (self-ref excluded, chain flattened)
        var cDef = Run("convert-text", "--text", "甲高", "--map", mapPath, "--output-encoding", "utf8");
        Assert.Equal(0, cDef.Code);
        Assert.Equal("丙高", cDef.Output);
        Assert.Contains("自己参照除外 1件 / 連鎖解決 1件", cDef.Error);

        // convert-text opt-out
        var cOpt = Run("convert-text", "--text", "甲高", "--map", mapPath, "--keep-self-ref", "--no-resolve-chains", "--output-encoding", "utf8");
        Assert.Equal(0, cOpt.Code);
        Assert.Equal("乙高", cOpt.Output);
        Assert.DoesNotContain("自己参照除外", cOpt.Error);

        // filter-map default outputs flattened and self-ref-free CSV
        var fDef = Run("filter-map", "--source-range", "unicode", "--map", mapPath, "--output", outFiltered);
        Assert.Equal(0, fDef.Code);
        Assert.Contains("自己参照除外 1件 / 連鎖解決 1件", fDef.Error);
        var fLines = File.ReadAllLines(outFiltered, Encoding.UTF8);
        Assert.Equal(new[] { "縮退元,縮退先", "甲,丙", "乙,丙" }, fLines);

        // Conflicting flags rejected with exit 2
        Assert.Equal(2, Run("validate-map", "--exclude-self-ref", "--keep-self-ref").Code);
        Assert.Equal(2, Run("validate-map", "--resolve-chains", "--no-resolve-chains").Code);
    }

    [Fact]
    public void SelfReferenceExclusionInteractionWithChainDiagnostics()
    {
        // 甲->乙, 乙->乙
        byte[] data = Csv("縮退元,縮退先\r\n甲,乙\r\n乙,乙\r\n");

        // 自己参照除外 ON: 乙->乙 は診断に「自己参照（除外）」として残り、甲->乙 は連鎖にならず正常扱い
        var exclOn = DegradationMap.Validate(data, true, new MapLoadOptions { ExcludeSelfReferences = true, ResolveChains = true });
        Assert.Empty(exclOn.Errors);
        Assert.NotNull(exclOn.Map);
        Assert.Equal(1, exclOn.ExcludedSelfReferenceCount);
        Assert.Equal(0, exclOn.ResolvedChainCount);
        Assert.Single(exclOn.Diagnostics, d => d.Kind == MapDiagnosticKind.SelfReference && d.Source == "乙" && d.Detail.Contains("除外"));
        Assert.DoesNotContain(exclOn.Diagnostics, d => d.Kind == MapDiagnosticKind.Chain);
        Assert.DoesNotContain(exclOn.Warnings, w => w.Contains("連鎖"));
        Assert.Equal("乙", exclOn.Map.Entries["甲"]);
        Assert.False(exclOn.Map.Entries.ContainsKey("乙"));

        // 自己参照除外 OFF: 乙->乙（自己参照）も、それに合流する 甲->乙（連鎖）も両方診断に出る
        var exclOff = DegradationMap.Validate(data, true, new MapLoadOptions { ExcludeSelfReferences = false, ResolveChains = false });
        Assert.Empty(exclOff.Errors);
        Assert.NotNull(exclOff.Map);
        Assert.Equal(0, exclOff.ExcludedSelfReferenceCount);
        Assert.Single(exclOff.Diagnostics, d => d.Kind == MapDiagnosticKind.SelfReference && d.Source == "乙");
        Assert.Single(exclOff.Diagnostics, d => d.Kind == MapDiagnosticKind.Chain && d.Source == "甲");
        Assert.Contains(exclOff.Warnings, w => w.Contains("自己参照"));
        Assert.Contains(exclOff.Warnings, w => w.Contains("連鎖"));

        // 自己参照除外 OFF + 連鎖解決 ON でも同様に自己参照と合流連鎖が診断に出る（無限ループしない）
        var exclOffResolve = DegradationMap.Validate(data, true, new MapLoadOptions { ExcludeSelfReferences = false, ResolveChains = true });
        Assert.Empty(exclOffResolve.Errors);
        Assert.NotNull(exclOffResolve.Map);
        Assert.Single(exclOffResolve.Diagnostics, d => d.Kind == MapDiagnosticKind.SelfReference && d.Source == "乙");
        Assert.Single(exclOffResolve.Diagnostics, d => d.Kind == MapDiagnosticKind.Chain && d.Source == "甲");
        Assert.Equal("乙", exclOffResolve.Map.Entries["甲"]);
        Assert.Equal("乙", exclOffResolve.Map.Entries["乙"]);
    }

    [Fact]
    public void DiagnosticsKindValidatesAllTokensEvenWithAll()
    {
        using var dir = new TempDir();
        string unusedCsv = Path.Combine(dir.Path, "unused.csv");
        var allFirst = Run(new[] { "validate-map", "--map", "builtin", "--diagnostics-csv", unusedCsv, "--diagnostics-kind", "all,bogus" });
        Assert.Equal(2, allFirst.Code);
        Assert.Contains("bogus", allFirst.Error);

        var bogusFirst = Run(new[] { "validate-map", "--map", "builtin", "--diagnostics-csv", unusedCsv, "--diagnostics-kind", "bogus,all" });
        Assert.Equal(2, bogusFirst.Code);
        Assert.Contains("bogus", bogusFirst.Error);
        string mapPath = dir.File("diag_all_chain.csv", "縮退元,縮退先\r\n甲,甲\r\n乙,丙\r\n丙,丁\r\n");
        string csvPath = Path.Combine(dir.Path, "diag_all_chain_out.csv");
        var validCombo = Run(new[] { "validate-map", "--map", mapPath, "--diagnostics-csv", csvPath, "--diagnostics-kind", "all,chain" });
        Assert.Equal(0, validCombo.Code);
        string csv = File.ReadAllText(csvPath, Encoding.UTF8);
        Assert.Contains("自己参照", csv);
        Assert.Contains("連鎖", csv);
    }

    [Fact]
    public void InspectCharShowsAttributesEvenWithInvalidMapPath()
    {
        // 空白パス（BatchPlanner.Safe が ArgumentException を投げるケース）でも文字属性と読込エラーを表示する
        var blankPath = Run(new[] { "inspect-char", "--char", "髙", "--map", "   " });
        Assert.Equal(0, blankPath.Code);
        Assert.Contains("U+9AD9", blankPath.Output);
        Assert.Contains("マップ 読込エラー", blankPath.Output);
        Assert.Contains("候補出力可", blankPath.Output);
        Assert.Equal("", blankPath.Error);
    }
}
