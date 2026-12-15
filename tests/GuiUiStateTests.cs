using System;
using System.IO;
using System.Text;
using JisDegradation.CommandLine;
using Xunit;

namespace JisDegradation.Tests;

public class GuiUiStateTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsFontWindowAndRecentLists()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_uistate_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "ui-state.json");
        try
        {
            var state = new GuiUiState
            {
                FontSize = 14,
                WindowWidth = 960,
                WindowHeight = 720
            };
            GuiUiState.AddRecent(state.RecentMaps, Path.Combine(dir, "a.csv"));
            GuiUiState.AddRecent(state.RecentMaps, Path.Combine(dir, "b.csv"));
            GuiUiState.AddRecent(state.RecentMaps, Path.Combine(dir, "a.csv")); // moves a.csv to front
            GuiUiState.AddRecent(state.RecentProfiles, Path.Combine(dir, "p.json"));
            state.Save(path);

            var loaded = GuiUiState.Load(path);
            Assert.Equal(14, loaded.FontSize);
            Assert.Equal(960, loaded.WindowWidth);
            Assert.Equal(720, loaded.WindowHeight);
            Assert.Equal(2, loaded.RecentMaps.Count);
            Assert.EndsWith("a.csv", loaded.RecentMaps[0]);
            Assert.EndsWith("b.csv", loaded.RecentMaps[1]);
            Assert.Single(loaded.RecentProfiles);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Load_CorruptOrMissing_ReturnsDefaultsWithoutThrowing()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jisdeg_uistate_bad_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "broken.json");
        try
        {
            var missing = GuiUiState.Load(Path.Combine(dir, "none.json"));
            Assert.Equal(11, missing.FontSize);

            File.WriteAllText(path, "{broken json", Encoding.UTF8);
            var broken = GuiUiState.Load(path);
            Assert.Equal(11, broken.FontSize);
            Assert.Empty(broken.RecentMaps);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AddRecent_CapsAtMaxItems()
    {
        var list = new System.Collections.Generic.List<string>();
        for (int i = 0; i < 12; i++)
            GuiUiState.AddRecent(list, $"/tmp/file_{i}.csv");
        Assert.Equal(GuiUiState.MaxRecentItems, list.Count);
        Assert.EndsWith("file_11.csv", list[0]);
    }
}
