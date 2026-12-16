using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using JisDegradation.Core;

namespace JisDegradation.CommandLine;

internal static class SummaryJson
{
    internal sealed class FileEntry
    {
        public string Path { get; set; }
        public string Destination { get; set; }
        public string Result { get; set; }
        public bool Success { get; set; }
        public long ElapsedMs { get; set; }
        public DegradationStatistics Statistics { get; set; }
    }

    public static void Write(
        Stream stream,
        string command,
        int exitCode,
        bool dryRun,
        DegradationMap map,
        string conditions,
        IReadOnlyList<FileEntry> files,
        CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        long tokens = 0, unchanged = 0, mapped = 0, converted = 0, replaced = 0, removed = 0;
        int succeeded = 0, failed = 0, skipped = 0;
        foreach (var f in files)
        {
            if (f.Result == "Skip") skipped++;
            else if (f.Success) succeeded++;
            else failed++;
            var s = f.Statistics;
            if (s != null)
            {
                tokens += s.Tokens;
                unchanged += s.Unchanged;
                mapped += s.Mapped;
                converted += s.Converted;
                replaced += s.Replaced;
                removed += s.Removed;
            }
        }

        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"version\": 1,\n");
        sb.Append("  \"command\": ").Append(JsonMini.Quote(command)).Append(",\n");
        sb.Append("  \"exitCode\": ").Append(exitCode.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("  \"dryRun\": ").Append(dryRun ? "true" : "false").Append(",\n");
        sb.Append("  \"map\": {\n");
        sb.Append("    \"version\": ").Append(JsonMini.Quote(map?.Version ?? "")).Append(",\n");
        sb.Append("    \"sha256\": ").Append(JsonMini.Quote(map?.Sha256 ?? "")).Append("\n");
        sb.Append("  },\n");
        sb.Append("  \"conditions\": ").Append(JsonMini.Quote(conditions ?? "")).Append(",\n");
        sb.Append("  \"totals\": {\n");
        sb.Append("    \"files\": ").Append(files.Count.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("    \"succeeded\": ").Append(succeeded.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("    \"failed\": ").Append(failed.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("    \"skipped\": ").Append(skipped.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("    \"tokens\": ").Append(tokens.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("    \"unchanged\": ").Append(unchanged.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("    \"mapped\": ").Append(mapped.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("    \"converted\": ").Append(converted.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("    \"replaced\": ").Append(replaced.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("    \"removed\": ").Append(removed.ToString(CultureInfo.InvariantCulture)).Append("\n");
        sb.Append("  },\n");
        sb.Append("  \"files\": [\n");
        for (int i = 0; i < files.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var f = files[i];
            var s = f.Statistics ?? new DegradationStatistics();
            sb.Append("    {\n");
            sb.Append("      \"path\": ").Append(JsonMini.Quote(f.Path ?? "")).Append(",\n");
            sb.Append("      \"destination\": ").Append(JsonMini.Quote(f.Destination ?? "")).Append(",\n");
            sb.Append("      \"result\": ").Append(JsonMini.Quote(f.Result ?? "")).Append(",\n");
            sb.Append("      \"success\": ").Append(f.Success ? "true" : "false").Append(",\n");
            sb.Append("      \"elapsedMs\": ").Append(f.ElapsedMs.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"tokens\": ").Append(s.Tokens.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"unchanged\": ").Append(s.Unchanged.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"mapped\": ").Append(s.Mapped.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"converted\": ").Append(s.Converted.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"replaced\": ").Append(s.Replaced.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"removed\": ").Append(s.Removed.ToString(CultureInfo.InvariantCulture)).Append("\n");
            sb.Append(i + 1 < files.Count ? "    },\n" : "    }\n");
        }
        sb.Append("  ]\n");
        sb.Append("}\n");

        byte[] bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
        stream.Write(bytes, 0, bytes.Length);
    }

    public sealed class FailedFileEntry
    {
        public string Path { get; }
        public string Destination { get; }
        public FailedFileEntry(string path, string destination)
        {
            Path = path;
            Destination = destination;
        }
    }

    public static string[] ReadFailedPaths(string jsonPath)
        => ReadFailedEntries(jsonPath).Select(x => x.Path).ToArray();

    public static FailedFileEntry[] ReadFailedEntries(string jsonPath)
    {
        string safe = BatchPlanner.Safe(jsonPath);
        if (!File.Exists(safe)) throw new ConversionException(4, "サマリー JSON が見つかりません: " + jsonPath);
        string json = File.ReadAllText(safe, new UTF8Encoding(false, true));
        return ParseFailedEntries(json);
    }

    internal static string[] ParseFailedPaths(string json)
        => ParseFailedEntries(json).Select(x => x.Path).ToArray();

    internal static FailedFileEntry[] ParseFailedEntries(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("サマリー JSON が空です");
        int i = 0;
        JsonMini.SkipWs(json, ref i);
        if (i >= json.Length || json[i] != '{') throw new ArgumentException("サマリー JSON の形式が不正です");
        i++;
        bool foundFiles = false;
        var failed = new List<FailedFileEntry>();
        while (true)
        {
            JsonMini.SkipWs(json, ref i);
            if (i >= json.Length) throw new ArgumentException("サマリー JSON の形式が不正です");
            if (json[i] == '}') break;
            string key = JsonMini.ReadString(json, ref i, strict: false, context: "サマリー JSON");
            JsonMini.SkipWs(json, ref i);
            if (i >= json.Length || json[i] != ':') throw new ArgumentException("サマリー JSON の形式が不正です");
            i++;
            JsonMini.SkipWs(json, ref i);
            if (key == "files")
            {
                foundFiles = true;
                ReadFilesArray(json, ref i, failed);
            }
            else
            {
                JsonMini.SkipValue(json, ref i, "サマリー JSON");
            }
            JsonMini.SkipWs(json, ref i);
            if (i < json.Length && json[i] == ',') i++;
        }
        if (!foundFiles) throw new ArgumentException("サマリー JSON に files 配列がありません");
        return failed.ToArray();
    }

    private static void ReadFilesArray(string json, ref int i, List<FailedFileEntry> failed)
    {
        if (i >= json.Length || json[i] != '[') throw new ArgumentException("サマリー JSON の files が配列ではありません");
        i++;
        while (true)
        {
            JsonMini.SkipWs(json, ref i);
            if (i >= json.Length) throw new ArgumentException("サマリー JSON の形式が不正です");
            if (json[i] == ']') { i++; break; }
            if (json[i] != '{') throw new ArgumentException("サマリー JSON の形式が不正です");
            i++;
            string path = null, destination = null, result = null;
            bool? success = null;
            while (true)
            {
                JsonMini.SkipWs(json, ref i);
                if (i >= json.Length) throw new ArgumentException("サマリー JSON の形式が不正です");
                if (json[i] == '}') { i++; break; }
                string k = JsonMini.ReadString(json, ref i, strict: false, context: "サマリー JSON");
                JsonMini.SkipWs(json, ref i);
                if (i >= json.Length || json[i] != ':') throw new ArgumentException("サマリー JSON の形式が不正です");
                i++;
                JsonMini.SkipWs(json, ref i);
                if (k == "path") path = JsonMini.ReadString(json, ref i, strict: false, context: "サマリー JSON");
                else if (k == "destination") destination = JsonMini.ReadString(json, ref i, strict: false, context: "サマリー JSON");
                else if (k == "result") result = JsonMini.ReadString(json, ref i, strict: false, context: "サマリー JSON");
                else if (k == "success") success = JsonMini.ReadBool(json, ref i, "サマリー JSON");
                else JsonMini.SkipValue(json, ref i, "サマリー JSON");
                JsonMini.SkipWs(json, ref i);
                if (i < json.Length && json[i] == ',') i++;
            }
            if (success == false && !string.Equals(result, "Skip", StringComparison.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(path) || path == "<stdin>" || path == "<text>" || path.StartsWith("#", StringComparison.Ordinal))
                    throw new ArgumentException("匿名化または非ファイル入力のサマリー JSON は --rerun-failed に使用できません");
                failed.Add(new FailedFileEntry(path, destination));
            }
            JsonMini.SkipWs(json, ref i);
            if (i < json.Length && json[i] == ',') i++;
        }
    }

    private static void ValidatePathSegments(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("サマリー JSON のパスが空です");
        foreach (string seg in path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == "." || seg == "..")
                throw new ArgumentException("サマリー JSON のパスに不正な相対セグメント（. / ..）が含まれています");
        }
    }

    private static string EnsureSafeRelative(string rel)
    {
        if (string.IsNullOrWhiteSpace(rel) || Path.IsPathRooted(rel) || rel.IndexOf(':') >= 0)
            throw new ArgumentException("サマリー JSON から安全な相対パスを生成できません");
        foreach (string seg in rel.Split(new[] { '\\', '/' }, StringSplitOptions.None))
        {
            if (string.IsNullOrEmpty(seg) || seg == "." || seg == "..")
                throw new ArgumentException("サマリー JSON から生成された相対パスに不正なセグメントが含まれています");
        }
        return rel;
    }

    internal static string[] ComputeRelativePaths(FailedFileEntry[] entries)
    {
        if (entries == null || entries.Length == 0) return Array.Empty<string>();
        foreach (var entry in entries)
        {
            ValidatePathSegments(entry.Path);
            if (!string.IsNullOrWhiteSpace(entry.Destination) && entry.Destination != "(scan)" &&
                entry.Destination != "-" && !entry.Destination.StartsWith("#", StringComparison.Ordinal))
            {
                ValidatePathSegments(entry.Destination);
            }
        }
        var result = new string[entries.Length];
        bool allHaveDestSuffix = true;
        char[] seps = new[] { '\\', '/' };

        for (int idx = 0; idx < entries.Length; idx++)
        {
            var e = entries[idx];
            if (string.IsNullOrWhiteSpace(e.Destination) || e.Destination == "(scan)" || e.Destination == "-" ||
                e.Destination.StartsWith("#", StringComparison.Ordinal) ||
                string.Equals(e.Path, e.Destination, StringComparison.OrdinalIgnoreCase))
            {
                allHaveDestSuffix = false;
                break;
            }
            string[] pSegs = e.Path.Split(seps, StringSplitOptions.RemoveEmptyEntries);
            string[] dSegs = e.Destination.Split(seps, StringSplitOptions.RemoveEmptyEntries);
            int commonTail = 0;
            while (commonTail < pSegs.Length && commonTail < dSegs.Length &&
                   string.Equals(pSegs[pSegs.Length - 1 - commonTail], dSegs[dSegs.Length - 1 - commonTail], StringComparison.OrdinalIgnoreCase))
            {
                commonTail++;
            }
            // Exclude full-path match (e.g. drive root or identical path segments)
            if (commonTail == 0 || commonTail == pSegs.Length || commonTail == dSegs.Length)
            {
                allHaveDestSuffix = false;
                break;
            }
            var tailSegs = new string[commonTail];
            Array.Copy(pSegs, pSegs.Length - commonTail, tailSegs, 0, commonTail);
            result[idx] = EnsureSafeRelative(string.Join(Path.DirectorySeparatorChar.ToString(), tailSegs));
        }

        if (allHaveDestSuffix)
        {
            // Check if destination-derived relative paths are distinct (otherwise fall back to common input ancestor)
            var unique = new HashSet<string>(result, StringComparer.OrdinalIgnoreCase);
            if (unique.Count == result.Length) return result;
        }

        // Fallback (e.g. scan summary where destination is "(scan)"): use common directory ancestor across failed paths
        if (entries.Length > 1)
        {
            string[][] dirs = entries.Select(e =>
            {
                string dir = Path.GetDirectoryName(e.Path) ?? "";
                return dir.Split(seps, StringSplitOptions.RemoveEmptyEntries);
            }).ToArray();
            int commonHead = dirs[0].Length;
            for (int k = 1; k < dirs.Length; k++)
            {
                int m = 0;
                while (m < commonHead && m < dirs[k].Length &&
                       string.Equals(dirs[0][m], dirs[k][m], StringComparison.OrdinalIgnoreCase))
                    m++;
                commonHead = m;
            }
            if (commonHead > 0)
            {
                for (int idx = 0; idx < entries.Length; idx++)
                {
                    string[] dirSegs = dirs[idx];
                    string name = Path.GetFileName(entries[idx].Path);
                    if (dirSegs.Length > commonHead)
                    {
                        var relSegs = new string[dirSegs.Length - commonHead + 1];
                        Array.Copy(dirSegs, commonHead, relSegs, 0, dirSegs.Length - commonHead);
                        relSegs[relSegs.Length - 1] = name;
                        result[idx] = EnsureSafeRelative(string.Join(Path.DirectorySeparatorChar.ToString(), relSegs));
                    }
                    else
                    {
                        result[idx] = name;
                    }
                }
                return result;
            }
        }

        for (int idx = 0; idx < entries.Length; idx++)
            result[idx] = EnsureSafeRelative(Path.GetFileName(entries[idx].Path));
        return result;
    }
}
