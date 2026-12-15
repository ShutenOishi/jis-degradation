using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JisDegradation.CommandLine;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public class MjMapDataTests
{
    private const string ExpectedSha256 = "f3c97033499c3356dc774bf9615766148b4b8c247b4ee84984c91d13e1075581";

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "data", "mappings", "mj-degradation-1.2.0.csv")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root containing data/mappings/mj-degradation-1.2.0.csv");
    }

    private static string ComputeSha256Hex(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }

    private static int[] ToCodePoints(string text)
    {
        var list = new List<int>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                list.Add(char.ConvertToUtf32(text[i], text[i + 1]));
                i++;
            }
            else
            {
                Assert.False(char.IsSurrogate(text[i]), "Unexpected lone surrogate in map entry.");
                list.Add(text[i]);
            }
        }
        return list.ToArray();
    }

    private static int CompareCodePointArrays(int[] a, int[] b)
    {
        int len = Math.Min(a.Length, b.Length);
        for (int i = 0; i < len; i++)
        {
            int cmp = a[i].CompareTo(b[i]);
            if (cmp != 0) return cmp;
        }
        return a.Length.CompareTo(b.Length);
    }

    private static (int Code, string Output, string Error) RunCli(params string[] args)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var error = new StringWriter();
        int code = Runner.Run(args, input, output, error);
        return (code, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }

    [Fact]
    public void MjMapCsvByteFormatOrderingAndReportHashAreValid()
    {
        string root = FindRepoRoot();
        string csvPath = Path.Combine(root, "data", "mappings", "mj-degradation-1.2.0.csv");
        string reportPath = Path.Combine(root, "data", "mappings", "mj-1.2.0", "validation-report.md");

        Assert.True(File.Exists(csvPath));
        Assert.True(File.Exists(reportPath));

        byte[] raw = File.ReadAllBytes(csvPath);
        Assert.True(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF, "CSV must start with UTF-8 BOM.");

        // Enforce strict CRLF (no lone LF or lone CR)
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == (byte)'\n')
            {
                Assert.True(i > 0 && raw[i - 1] == (byte)'\r', "Found bare LF in MJ map CSV.");
            }
            else if (raw[i] == (byte)'\r')
            {
                Assert.True(i + 1 < raw.Length && raw[i + 1] == (byte)'\n', "Found bare CR in MJ map CSV.");
            }
        }

        string text = new UTF8Encoding(false, true).GetString(raw, 3, raw.Length - 3);
        string[] lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
        Assert.True(lines.Length >= 2);
        Assert.Equal(string.Empty, lines[lines.Length - 1]);
        Assert.Equal("縮退元,縮退先", lines[0]);

        int dataRowCount = lines.Length - 2;
        Assert.Equal(21623, dataRowCount);

        var seenSources = new HashSet<string>(StringComparer.Ordinal);
        int[] prevSrc = null;
        int ivsCount = 0;
        int svsCount = 0;
        int suppSrcCount = 0;
        int suppDstCount = 0;

        for (int i = 1; i <= dataRowCount; i++)
        {
            string[] cols = lines[i].Split(',');
            Assert.Equal(2, cols.Length);
            string src = cols[0];
            string dst = cols[1];

            Assert.NotEmpty(src);
            Assert.NotEmpty(dst);
            Assert.NotEqual(src, dst);
            Assert.True(seenSources.Add(src), "Duplicate source found at line " + (i + 1));

            int[] srcCps = ToCodePoints(src);
            int[] dstCps = ToCodePoints(dst);
            if (prevSrc != null)
            {
                Assert.True(CompareCodePointArrays(prevSrc, srcCps) < 0, "Out-of-order source at line " + (i + 1));
            }
            prevSrc = srcCps;

            if (srcCps.Length == 2 && srcCps[1] >= 0xE0100 && srcCps[1] <= 0xE01EF) ivsCount++;
            if (srcCps.Length == 2 && srcCps[1] >= 0xFE00 && srcCps[1] <= 0xFE0F) svsCount++;
            foreach (int cp in srcCps)
            {
                if (cp > 0xFFFF) { suppSrcCount++; break; }
            }
            foreach (int cp in dstCps)
            {
                if (cp > 0xFFFF) { suppDstCount++; break; }
            }
        }

        Assert.Equal(8973, ivsCount);
        Assert.Equal(89, svsCount);
        Assert.Equal(17316, suppSrcCount);
        Assert.Equal(142, suppDstCount);

        string actualSha = ComputeSha256Hex(raw);
        Assert.Equal(ExpectedSha256, actualSha);
        string reportText = File.ReadAllText(reportPath, Encoding.UTF8);
        Match m = Regex.Match(reportText, @"SHA-256: `([0-9a-f]{64})`");
        Assert.True(m.Success, "validation-report.md must contain CSV SHA-256.");
        Assert.Equal(m.Groups[1].Value, actualSha);
    }

    [Fact]
    public void BuiltinMapMatchesMjCsvBytesAndPassesCliValidateAndExport()
    {
        string root = FindRepoRoot();
        string csvPath = Path.Combine(root, "data", "mappings", "mj-degradation-1.2.0.csv");
        byte[] expectedBytes = File.ReadAllBytes(csvPath);

        // Builtin API checks
        Assert.Equal(DegradationMap.BuiltinVersion, DegradationMap.Builtin.Version);
        Assert.Equal(21623, DegradationMap.Builtin.Entries.Count);
        Assert.Equal(ExpectedSha256, DegradationMap.Builtin.Sha256);
        Assert.Equal(expectedBytes, DegradationMap.BuiltinBytes());

        // Returned BuiltinBytes() must be an isolated copy
        byte[] copy = DegradationMap.BuiltinBytes();
        copy[0] ^= 0xFF;
        Assert.Equal(expectedBytes[0], DegradationMap.BuiltinBytes()[0]);

        // Core validation with both default and raw options -> 0 diagnostics
        DegradationMapValidationResult defaultResult = DegradationMap.Validate(expectedBytes, true, new MapLoadOptions());
        Assert.NotNull(defaultResult.Map);
        Assert.Empty(defaultResult.Errors);
        Assert.Empty(defaultResult.Warnings);
        Assert.Empty(defaultResult.Diagnostics);
        Assert.Equal(0, defaultResult.ExcludedSelfReferenceCount);
        Assert.Equal(0, defaultResult.ResolvedChainCount);

        var rawOptions = new MapLoadOptions { ExcludeSelfReferences = false, ResolveChains = false };
        DegradationMapValidationResult rawResult = DegradationMap.Validate(expectedBytes, true, rawOptions);
        Assert.NotNull(rawResult.Map);
        Assert.Empty(rawResult.Errors);
        Assert.Empty(rawResult.Warnings);
        Assert.Empty(rawResult.Diagnostics);

        foreach (var entry in defaultResult.Map.Entries)
        {
            Assert.True(
                CharacterData.Contains(CharacterSet.JisX0213, entry.Value),
                "Target outside JIS X 0213: " + entry.Key + " -> " + entry.Value);
        }

        // CLI validate-map --map builtin --strict must exit 0 with 0 diagnostics
        var val = RunCli("validate-map", "--map", "builtin", "--strict");
        Assert.Equal(0, val.Code);
        Assert.Contains("builtin MJ縮退マップ 1.2.0 21623件 SHA-256 " + ExpectedSha256, val.Output);
        Assert.Contains("診断: エラー 0 / 自己参照 0 / 連鎖 0 / 循環 0 / 循環合流 0 / 重複 0 / JIS0213外 0", val.Output);

        // CLI export-map must export byte-identical MJ CSV
        string tempDir = Path.Combine(Path.GetTempPath(), "jis-mj-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string exported = Path.Combine(tempDir, "exported.csv");
            var exp = RunCli("export-map", "--output", exported);
            Assert.Equal(0, exp.Code);
            Assert.Equal(expectedBytes, File.ReadAllBytes(exported));
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void BuiltinMjMapConvertsRepresentativeEntriesAndPreservesUnregisteredVariationSequences()
    {
        var engine = new DegradationEngine(DegradationMap.Builtin);
        var jis0213Opts = new DegradationOptions
        {
            TargetCharacterSet = CharacterSet.JisX0213,
            OutputEncoding = TextEncoding.Utf8,
            UnmappableAction = UnmappableCharacterAction.Replace,
            ReplacementCharacter = "〓",
        };
        var unicodeOpts = new DegradationOptions
        {
            TargetCharacterSet = CharacterSet.Unicode,
            OutputEncoding = TextEncoding.Utf8,
            UnmappableAction = UnmappableCharacterAction.Replace,
            ReplacementCharacter = "〓",
        };

        // 1. BMP, compatibility ideograph, supplementary plane (source & target)
        Assert.Equal("高", engine.Convert("髙", jis0213Opts).OutputText);
        Assert.Equal("晴", engine.Convert("晴", jis0213Opts).OutputText);
        Assert.Equal("吉", engine.Convert("𠮷", jis0213Opts).OutputText);
        Assert.Equal("呵", engine.Convert("𠀀", jis0213Opts).OutputText);
        Assert.Equal("𠠇", engine.Convert("㓸", jis0213Opts).OutputText);

        // 2. 﨑 is JIS X 0213 and NOT artificially mapped to 崎; official IVS forms map to 﨑
        Assert.Equal("﨑", engine.Convert("﨑", jis0213Opts).OutputText);
        Assert.Equal("﨑", engine.Convert("﨑\U000E0102", jis0213Opts).OutputText);
        Assert.Equal("﨑", engine.Convert("﨑\U000E0103", jis0213Opts).OutputText);

        // 3. Same base with different IVS produces different targets: 㔰+E0100->恒, 㔰+E0101->恆
        Assert.Equal("恒", engine.Convert("㔰\U000E0100", jis0213Opts).OutputText);
        Assert.Equal("恆", engine.Convert("㔰\U000E0101", jis0213Opts).OutputText);

        // 4. Official SVS entry: 侮+U+FE00 -> 侮 (U+FA30)
        Assert.Equal("侮", engine.Convert("侮\uFE00", jis0213Opts).OutputText);

        // 5. Unregistered IVS/SVS MUST NOT consume base and leave variation selector dangling
        DegradationResult unregIvsJis = engine.Convert("髙\U000E010F", jis0213Opts);
        Assert.Equal("〓", unregIvsJis.OutputText);
        Assert.Equal(0, unregIvsJis.Statistics.Converted);
        Assert.Equal(1, unregIvsJis.Statistics.Replaced);
        Assert.Equal(1, unregIvsJis.Statistics.Tokens);
        Assert.Equal(2, unregIvsJis.Statistics.Scalars);

        DegradationResult unregIvsUni = engine.Convert("髙\U000E010F", unicodeOpts);
        Assert.Equal("髙\U000E010F", unregIvsUni.OutputText);
        Assert.Equal(0, unregIvsUni.Statistics.Converted);
        Assert.Equal(0, unregIvsUni.Statistics.Replaced);
        Assert.Equal(1, unregIvsUni.Statistics.Tokens);
        Assert.Equal(2, unregIvsUni.Statistics.Scalars);

        DegradationResult unregSvsJis = engine.Convert("侮\uFE01", jis0213Opts);
        Assert.Equal("〓", unregSvsJis.OutputText);
        Assert.Equal(0, unregSvsJis.Statistics.Converted);
        Assert.Equal(1, unregSvsJis.Statistics.Replaced);
        Assert.Equal(1, unregSvsJis.Statistics.Tokens);
        Assert.Equal(2, unregSvsJis.Statistics.Scalars);

        // Also test unregistered IVS on a mapped base in a 1-scalar-only external map
        var singleOnlyMap = DegradationMap.Validate(
            Encoding.UTF8.GetBytes("\uFEFF縮退元,縮退先\r\n髙,高\r\n"), true).Map;
        Assert.Equal(1, singleOnlyMap.MaxSourceScalars);
        DegradationResult singleUnregIvs = new DegradationEngine(singleOnlyMap).Convert("髙\U000E010F", jis0213Opts);
        Assert.Equal("〓", singleUnregIvs.OutputText);
        Assert.Equal(0, singleUnregIvs.Statistics.Converted);
        Assert.Equal(1, singleUnregIvs.Statistics.Replaced);

        // 6. Target outside JIS X 0208 (㓸 -> 𠠇 is JIS X 0213 only): does NOT re-degrade; triggers unmappable action
        var jis0208Replace = new DegradationOptions
        {
            TargetCharacterSet = CharacterSet.JisX0208,
            OutputEncoding = TextEncoding.Utf8,
            UnmappableAction = UnmappableCharacterAction.Replace,
            ReplacementCharacter = "〓",
        };
        DegradationResult out0208 = engine.Convert("㓸", jis0208Replace);
        Assert.Equal("〓", out0208.OutputText);
        Assert.Equal(1, out0208.Statistics.Mapped);
        Assert.Equal(0, out0208.Statistics.Converted);
        Assert.Equal(1, out0208.Statistics.Replaced);

        var jis0208Abort = new DegradationOptions
        {
            TargetCharacterSet = CharacterSet.JisX0208,
            OutputEncoding = TextEncoding.Utf8,
            UnmappableAction = UnmappableCharacterAction.Abort,
        };
        var abortEx = Assert.Throws<ConversionException>(() => engine.Convert("㓸", jis0208Abort));
        Assert.Equal(5, abortEx.Code);

        // 7. External map replaces builtin completely (never mixes with builtin MJ entries)
        var extMap = DegradationMap.Validate(
            Encoding.UTF8.GetBytes("\uFEFF縮退元,縮退先\r\n髙,山\r\n"), true).Map;
        var extEngine = new DegradationEngine(extMap);
        DegradationResult extRes = extEngine.Convert("髙𠮷", jis0213Opts);
        Assert.Equal("山〓", extRes.OutputText);
        Assert.Equal(1, extRes.Statistics.Converted);
        Assert.Equal(1, extRes.Statistics.Replaced);
    }
}
