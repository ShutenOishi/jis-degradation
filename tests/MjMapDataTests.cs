using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JisDegradation.Core;
using Xunit;

namespace JisDegradation.Tests;

public class MjMapDataTests
{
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
        string reportText = File.ReadAllText(reportPath, Encoding.UTF8);
        Match m = Regex.Match(reportText, @"SHA-256: `([0-9a-f]{64})`");
        Assert.True(m.Success, "validation-report.md must contain CSV SHA-256.");
        Assert.Equal(m.Groups[1].Value, actualSha);
    }

    [Fact]
    public void MjMapPassesCoreValidationWithZeroDiagnosticsAndAllTargetsInJis0213()
    {
        string root = FindRepoRoot();
        string csvPath = Path.Combine(root, "data", "mappings", "mj-degradation-1.2.0.csv");
        byte[] raw = File.ReadAllBytes(csvPath);

        // Validate with both default options and strict legacy options (no self-ref exclusion / no chain resolution)
        DegradationMapValidationResult defaultResult = DegradationMap.Validate(raw, true, new MapLoadOptions());
        Assert.NotNull(defaultResult.Map);
        Assert.Empty(defaultResult.Errors);
        Assert.Empty(defaultResult.Warnings);
        Assert.Empty(defaultResult.Diagnostics);
        Assert.Equal(0, defaultResult.ExcludedSelfReferenceCount);
        Assert.Equal(0, defaultResult.ResolvedChainCount);
        Assert.Equal(21623, defaultResult.Map.Entries.Count);

        var rawOptions = new MapLoadOptions { ExcludeSelfReferences = false, ResolveChains = false };
        DegradationMapValidationResult rawResult = DegradationMap.Validate(raw, true, rawOptions);
        Assert.NotNull(rawResult.Map);
        Assert.Empty(rawResult.Errors);
        Assert.Empty(rawResult.Warnings);
        Assert.Empty(rawResult.Diagnostics);
        Assert.Equal(21623, rawResult.Map.Entries.Count);

        // Verify every target is strictly inside JIS X 0213
        foreach (var entry in defaultResult.Map.Entries)
        {
            Assert.True(
                CharacterData.Contains(CharacterSet.JisX0213, entry.Value),
                "Target outside JIS X 0213: " + entry.Key + " -> " + entry.Value);
        }
    }

    [Fact]
    public void MjMapConvertsOfficialRepresentativeEntriesIncludingIvsSvsAndSupplementary()
    {
        string root = FindRepoRoot();
        string csvPath = Path.Combine(root, "data", "mappings", "mj-degradation-1.2.0.csv");
        DegradationMap map = DegradationMap.LoadCsv(csvPath, true);
        var engine = new DegradationEngine(map);
        var options = new DegradationOptions
        {
            TargetCharacterSet = CharacterSet.JisX0213,
            OutputEncoding = TextEncoding.Utf8,
            UnmappableAction = UnmappableCharacterAction.Replace,
            ReplacementCharacter = "〓",
        };

        // 1. Official single-scalar entries (髙->高, 𠮷->吉, CJK Ext B 𠀀->呵, supplementary target 㓸->𠠇)
        Assert.Equal("高", engine.Convert("髙", options).OutputText);
        Assert.Equal("吉", engine.Convert("𠮷", options).OutputText);
        Assert.Equal("呵", engine.Convert("𠀀", options).OutputText);
        Assert.Equal("𠠇", engine.Convert("㓸", options).OutputText);

        // 2. 﨑 is JIS X 0213 and NOT artificially mapped to 崎; its official IVS forms map to 﨑
        Assert.Equal("﨑", engine.Convert("﨑", options).OutputText);
        Assert.Equal("﨑", engine.Convert("﨑\U000E0102", options).OutputText);
        Assert.Equal("﨑", engine.Convert("﨑\U000E0103", options).OutputText);

        // 3. Official SVS entry: 侮+U+FE00 -> 侮 (U+FA30)
        Assert.Equal("侮", engine.Convert("侮\uFE00", options).OutputText);

        // 4. Unregistered IVS on a mapped base (e.g. 髙 + U+E010F): longest-match consumes 髙->高 and
        //    leaves the unregistered variation selector U+E010F as unmappable (replaced with 〓 in JIS X 0213).
        DegradationResult unregIvs = engine.Convert("髙\U000E010F", options);
        Assert.Equal("高〓", unregIvs.OutputText);
        Assert.Equal(1, unregIvs.Statistics.Converted);
        Assert.Equal(1, unregIvs.Statistics.Replaced);
    }
}
