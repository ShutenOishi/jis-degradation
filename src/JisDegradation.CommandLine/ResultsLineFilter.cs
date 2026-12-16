using System;
using System.Collections.Generic;

namespace JisDegradation.CommandLine;

/// <summary>GUI 処理結果タブ向けの表示フィルタ種別（A2）。</summary>
public enum ResultsFilterMode
{
    /// <summary>すべての行を表示する。</summary>
    All = 0,

    /// <summary>変更・置換・注意・エラー行を中心に表示する。</summary>
    ChangesAndIssues = 1,

    /// <summary>警告・エラー行のみを表示する。</summary>
    WarningsAndErrors = 2
}

/// <summary>GUI 処理結果タブの行分類・フィルタリング補助（A2）。</summary>
public static class ResultsLineFilter
{
    public static bool IsWarningOrErrorLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        string trimmed = line.TrimStart();
        if (trimmed.Contains("エラー") || trimmed.Contains("失敗") || trimmed.Contains("警告") ||
            trimmed.Contains("縮退不能") || trimmed.Contains("中断") || trimmed.Contains("循環") ||
            trimmed.Contains("不正") || trimmed.Contains("競合") ||
            trimmed.Contains(" Failed ") || trimmed.StartsWith("Failed ", StringComparison.Ordinal) ||
            trimmed.Contains(" Replaced ") || trimmed.Contains(" Removed ") || trimmed.Contains(" Aborted "))
            return true;
        if (trimmed.Length >= 2 && char.IsDigit(trimmed[0]) && trimmed[1] == ' ' && trimmed[0] != '0')
            return true;
        return false;
    }

    public static bool IsChangeOrSummaryLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        if (IsWarningOrErrorLine(line)) return true;
        return line.Contains("→") || line.Contains("変更") || line.Contains("置換") ||
               line.Contains("削除") || line.Contains("代替") ||
               line.Contains("合計") || line.Contains("完了") || line.Contains("スキャン") ||
               line.Contains("追加") || line.Contains("上書き") || line.Contains("除外") ||
               line.Contains("連鎖");
    }

    public static string Filter(string rawText, ResultsFilterMode mode, out int totalLines, out int changeLines, out int issueLines)
    {
        string normalized = rawText ?? "";
        string[] lines = normalized.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
        int nonEmpty = 0;
        int changes = 0;
        int issues = 0;
        var kept = new List<string>();
        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            nonEmpty++;
            bool isIssue = IsWarningOrErrorLine(line);
            bool isChange = IsChangeOrSummaryLine(line);
            if (isIssue) issues++;
            if (isChange) changes++;
            if (mode == ResultsFilterMode.ChangesAndIssues && isChange)
                kept.Add(line);
            else if (mode == ResultsFilterMode.WarningsAndErrors && isIssue)
                kept.Add(line);
        }
        totalLines = nonEmpty;
        changeLines = changes;
        issueLines = issues;
        if (mode == ResultsFilterMode.All) return normalized;
        if (kept.Count == 0) return nonEmpty == 0 ? "" : "（該当する行はありません）";
        return string.Join("\r\n", kept);
    }
}
