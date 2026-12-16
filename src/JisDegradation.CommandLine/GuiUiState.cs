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
        JsonMini.SkipWs(json, ref idx);
        if (idx >= json.Length || json[idx] != '{') return state;
        idx++;
        while (true)
        {
            JsonMini.SkipWs(json, ref idx);
            if (idx >= json.Length || json[idx] == '}') break;
            string key = JsonMini.ReadString(json, ref idx, strict: false);
            JsonMini.SkipWs(json, ref idx);
            if (idx >= json.Length || json[idx] != ':') break;
            idx++;
            JsonMini.SkipWs(json, ref idx);
            switch (key)
            {
                case "fontSize":
                    int fs = JsonMini.ReadIntOrFallback(json, ref idx, 11);
                    state.FontSize = Math.Max(8, Math.Min(28, fs));
                    break;
                case "windowWidth":
                    state.WindowWidth = Math.Max(0, JsonMini.ReadIntOrFallback(json, ref idx, 0));
                    break;
                case "windowHeight":
                    state.WindowHeight = Math.Max(0, JsonMini.ReadIntOrFallback(json, ref idx, 0));
                    break;
                case "recentMaps":
                    state.RecentMaps = JsonMini.ReadStringArray(json, ref idx, MaxRecentItems);
                    break;
                case "recentInputFolders":
                    state.RecentInputFolders = JsonMini.ReadStringArray(json, ref idx, MaxRecentItems);
                    break;
                case "recentOutputFolders":
                    state.RecentOutputFolders = JsonMini.ReadStringArray(json, ref idx, MaxRecentItems);
                    break;
                case "recentProfiles":
                    state.RecentProfiles = JsonMini.ReadStringArray(json, ref idx, MaxRecentItems);
                    break;
                default:
                    JsonMini.SkipValue(json, ref idx);
                    break;
            }
            JsonMini.SkipWs(json, ref idx);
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
                JsonMini.AppendQuoted(sb, values[i] ?? "");
                sb.Append(i + 1 < values.Count ? ",\r\n" : "\r\n");
            }
            sb.Append("  ]");
        }
        else
        {
            sb.Append(']');
        }
    }

}
