using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace JisDegradation.CommandLine;

/// <summary>GUI のウィンドウ・フォント・最近使ったパス履歴を保持する（CLI 共通プロファイルとは分離、U4）。</summary>
public sealed class GuiUiState
{
    public const int MaxRecentItems = 8;

    public int FontSize { get; set; } = 11;
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }
    public List<string> RecentMaps { get; set; } = new List<string>();
    public List<string> RecentInputFolders { get; set; } = new List<string>();
    public List<string> RecentOutputFolders { get; set; } = new List<string>();
    public List<string> RecentProfiles { get; set; } = new List<string>();

    public static string DefaultStatePath()
    {
        string overridePath = Environment.GetEnvironmentVariable("JIS_DEGRADATION_UI_STATE_PATH");
        if (!string.IsNullOrWhiteSpace(overridePath))
            return Path.GetFullPath(overridePath);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
            appData = AppDomain.CurrentDomain.BaseDirectory;
        return Path.Combine(appData, "JisDegradation", "ui-state.json");
    }

    public static void AddRecent(List<string> list, string path, int max = MaxRecentItems)
    {
        if (list == null || string.IsNullOrWhiteSpace(path)) return;
        string full;
        try { full = Path.GetFullPath(path.Trim()); }
        catch { return; }
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (string.Equals(list[i], full, StringComparison.OrdinalIgnoreCase))
                list.RemoveAt(i);
        }
        list.Insert(0, full);
        while (list.Count > max) list.RemoveAt(list.Count - 1);
    }

    public static GuiUiState Load(string path = null)
    {
        string target = path ?? DefaultStatePath();
        try
        {
            if (!File.Exists(target)) return new GuiUiState();
            string json = File.ReadAllText(target, Encoding.UTF8);
            return Parse(json);
        }
        catch
        {
            return new GuiUiState();
        }
    }

    public void Save(string path = null)
    {
        string target = path ?? DefaultStatePath();
        string dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        string tmp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, ToJson(), new UTF8Encoding(false, true));
            if (File.Exists(target))
                File.Replace(tmp, target, null);
            else
                File.Move(tmp, target);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    public string ToJson()
    {
        var sb = new StringBuilder();
        sb.Append("{\r\n");
        sb.Append("  \"fontSize\": ").Append(Math.Max(8, Math.Min(28, FontSize)).ToString(CultureInfo.InvariantCulture)).Append(",\r\n");
        sb.Append("  \"windowWidth\": ").Append(Math.Max(0, WindowWidth).ToString(CultureInfo.InvariantCulture)).Append(",\r\n");
        sb.Append("  \"windowHeight\": ").Append(Math.Max(0, WindowHeight).ToString(CultureInfo.InvariantCulture)).Append(",\r\n");
        AppendArray(sb, "recentMaps", RecentMaps); sb.Append(",\r\n");
        AppendArray(sb, "recentInputFolders", RecentInputFolders); sb.Append(",\r\n");
        AppendArray(sb, "recentOutputFolders", RecentOutputFolders); sb.Append(",\r\n");
        AppendArray(sb, "recentProfiles", RecentProfiles); sb.Append("\r\n");
        sb.Append("}\r\n");
        return sb.ToString();
    }

    public static GuiUiState Parse(string json)
    {
        var state = new GuiUiState();
        if (string.IsNullOrWhiteSpace(json)) return state;
        int idx = 0;
        SkipWs(json, ref idx);
        if (idx >= json.Length || json[idx] != '{') return state;
        idx++;
        while (true)
        {
            SkipWs(json, ref idx);
            if (idx >= json.Length || json[idx] == '}') break;
            string key = ReadString(json, ref idx);
            SkipWs(json, ref idx);
            if (idx >= json.Length || json[idx] != ':') break;
            idx++;
            SkipWs(json, ref idx);
            switch (key)
            {
                case "fontSize":
                    int fs = ReadInt(json, ref idx, 11);
                    state.FontSize = Math.Max(8, Math.Min(28, fs));
                    break;
                case "windowWidth":
                    state.WindowWidth = Math.Max(0, ReadInt(json, ref idx, 0));
                    break;
                case "windowHeight":
                    state.WindowHeight = Math.Max(0, ReadInt(json, ref idx, 0));
                    break;
                case "recentMaps":
                    state.RecentMaps = ReadStringArray(json, ref idx);
                    break;
                case "recentInputFolders":
                    state.RecentInputFolders = ReadStringArray(json, ref idx);
                    break;
                case "recentOutputFolders":
                    state.RecentOutputFolders = ReadStringArray(json, ref idx);
                    break;
                case "recentProfiles":
                    state.RecentProfiles = ReadStringArray(json, ref idx);
                    break;
                default:
                    SkipValue(json, ref idx);
                    break;
            }
            SkipWs(json, ref idx);
            if (idx < json.Length && json[idx] == ',') idx++;
        }
        return state;
    }

    private static void AppendArray(StringBuilder sb, string key, List<string> values)
    {
        sb.Append("  \"").Append(key).Append("\": [");
        if (values != null && values.Count > 0)
        {
            sb.Append("\r\n");
            for (int i = 0; i < values.Count; i++)
            {
                sb.Append("    ");
                AppendJsonString(sb, values[i] ?? "");
                sb.Append(i + 1 < values.Count ? ",\r\n" : "\r\n");
            }
            sb.Append("  ]");
        }
        else
        {
            sb.Append(']');
        }
    }

    private static void AppendJsonString(StringBuilder sb, string value)
    {
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    private static void SkipWs(string s, ref int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
    }

    private static string ReadString(string s, ref int i)
    {
        if (i >= s.Length || s[i] != '"') throw new FormatException();
        i++;
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            char c = s[i++];
            if (c == '"') return sb.ToString();
            if (c == '\\' && i < s.Length)
            {
                char esc = s[i++];
                switch (esc)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 <= s.Length && int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int cp))
                        {
                            sb.Append((char)cp);
                            i += 4;
                        }
                        break;
                    default: sb.Append(esc); break;
                }
            }
            else sb.Append(c);
        }
        throw new FormatException();
    }

    private static int ReadInt(string s, ref int i, int fallback)
    {
        int start = i;
        if (i < s.Length && s[i] == '-') i++;
        while (i < s.Length && char.IsDigit(s[i])) i++;
        return int.TryParse(s.Substring(start, i - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;
    }

    private static List<string> ReadStringArray(string s, ref int i)
    {
        var list = new List<string>();
        if (i >= s.Length || s[i] != '[') { SkipValue(s, ref i); return list; }
        i++;
        while (true)
        {
            SkipWs(s, ref i);
            if (i >= s.Length || s[i] == ']') { if (i < s.Length) i++; break; }
            string item = ReadString(s, ref i);
            if (list.Count < MaxRecentItems && !string.IsNullOrWhiteSpace(item))
                list.Add(item);
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ',') i++;
        }
        return list;
    }

    private static void SkipValue(string s, ref int i)
    {
        SkipWs(s, ref i);
        if (i >= s.Length) return;
        if (s[i] == '"') { ReadString(s, ref i); return; }
        if (s[i] == '{')
        {
            i++;
            int depth = 1;
            while (i < s.Length && depth > 0)
            {
                if (s[i] == '"') ReadString(s, ref i);
                else if (s[i] == '{') { depth++; i++; }
                else if (s[i] == '}') { depth--; i++; }
                else i++;
            }
            return;
        }
        if (s[i] == '[')
        {
            i++;
            int depth = 1;
            while (i < s.Length && depth > 0)
            {
                if (s[i] == '"') ReadString(s, ref i);
                else if (s[i] == '[') { depth++; i++; }
                else if (s[i] == ']') { depth--; i++; }
                else i++;
            }
            return;
        }
        while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']') i++;
    }
}
