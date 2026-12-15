using JisDegradation.CommandLine;
using Xunit;

namespace JisDegradation.Tests;

public class ResultsFilterTests
{
    [Fact]
    public void Filter_CountsAndFiltersLinesAccurately()
    {
        string raw = string.Join("\r\n", new[]
        {
            "プロファイル読込: JisDegradation.profile.json (既定)",
            "MJ縮退マップ 1.2.0 3472件 SHA-256 abc",
            "髙 (U+9AD9) → 高 (U+9AD8) 置換",
            "警告: 縮退不能文字 😀 が含まれます",
            "合計 1 件 / 置換 1 件",
            "4 縮退不能文字エラー"
        });

        string all = ResultsLineFilter.Filter(raw, ResultsFilterMode.All, out int total, out int changes, out int issues);
        Assert.Equal(raw, all);
        Assert.Equal(6, total);
        Assert.Equal(4, changes);
        Assert.Equal(2, issues);

        string onlyChanges = ResultsLineFilter.Filter(raw, ResultsFilterMode.ChangesAndIssues, out _, out _, out _);
        Assert.Contains("髙 (U+9AD9) → 高 (U+9AD8) 置換", onlyChanges);
        Assert.Contains("警告:", onlyChanges);
        Assert.Contains("合計 1 件", onlyChanges);
        Assert.DoesNotContain("MJ縮退マップ", onlyChanges);

        string onlyIssues = ResultsLineFilter.Filter(raw, ResultsFilterMode.WarningsAndErrors, out _, out _, out _);
        Assert.Contains("警告:", onlyIssues);
        Assert.Contains("4 縮退不能文字エラー", onlyIssues);
        Assert.DoesNotContain("髙 (U+9AD9) → 高 (U+9AD8)", onlyIssues);
    }

    [Fact]
    public void Filter_EmptyOrNoMatches_HandledCleanly()
    {
        string empty = ResultsLineFilter.Filter("", ResultsFilterMode.WarningsAndErrors, out int t0, out int c0, out int i0);
        Assert.Equal("", empty);
        Assert.Equal(0, t0);
        Assert.Equal(0, c0);
        Assert.Equal(0, i0);

        string none = ResultsLineFilter.Filter("プロファイル読込: test.json", ResultsFilterMode.WarningsAndErrors, out int t1, out _, out int i1);
        Assert.Equal(1, t1);
        Assert.Equal(0, i1);
        Assert.Equal("（該当する行はありません）", none);
    }
}
