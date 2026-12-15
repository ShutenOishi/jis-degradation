using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
        sb.Append("  \"command\": ").Append(JsonString(command)).Append(",\n");
        sb.Append("  \"exitCode\": ").Append(exitCode.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("  \"dryRun\": ").Append(dryRun ? "true" : "false").Append(",\n");
        sb.Append("  \"map\": {\n");
        sb.Append("    \"version\": ").Append(JsonString(map?.Version ?? "")).Append(",\n");
        sb.Append("    \"sha256\": ").Append(JsonString(map?.Sha256 ?? "")).Append("\n");
        sb.Append("  },\n");
        sb.Append("  \"conditions\": ").Append(JsonString(conditions ?? "")).Append(",\n");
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
            sb.Append("      \"path\": ").Append(JsonString(f.Path ?? "")).Append(",\n");
            sb.Append("      \"destination\": ").Append(JsonString(f.Destination ?? "")).Append(",\n");
            sb.Append("      \"result\": ").Append(JsonString(f.Result ?? "")).Append(",\n");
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

    private static string JsonString(string value)
    {
        var sb = new StringBuilder(value.Length + 4);
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }
}
