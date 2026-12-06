using Flick.Core.Actions;
using Xunit;

namespace Flick.Core.Tests;

public class TaskSwitcherFilterTests
{
    private static readonly IReadOnlyList<TaskSwitcherCandidate> SampleWindows =
    [
        new(1, "Inbox - Outlook", "OUTLOOK", 1, true, false, false),
        new(2, "Flick - Visual Studio Code", "Code", 1, true, false, true),
        new(3, "Facebook - Microsoft Edge", "msedge", 2, false, false, false),
        new(4, "notes.txt - Notepad", "notepad", 2, false, true, false),
        new(5, "Code Review Checklist", "winword", 1, true, false, false)
    ];

    [Fact]
    public void FilterAndRank_EmptyQuery_PreservesOriginalOrder()
    {
        var result = TaskSwitcherFilter.FilterAndRank(SampleWindows, "", currentMonitorOnly: false, x => x);

        Assert.Equal(5, result.Count);
        Assert.Equal(new nint[] { 1, 2, 3, 4, 5 }, result.Select(w => w.Hwnd).ToArray());
    }

    [Fact]
    public void FilterAndRank_CurrentMonitorOnly_FiltersOtherMonitors()
    {
        var result = TaskSwitcherFilter.FilterAndRank(SampleWindows, "", currentMonitorOnly: true, x => x);

        Assert.Equal(3, result.Count);
        Assert.All(result, w => Assert.True(w.IsCurrentMonitor));
    }

    [Fact]
    public void FilterAndRank_MultiTokenQuery_MatchesAcrossTitleAndProcess()
    {
        var result = TaskSwitcherFilter.FilterAndRank(SampleWindows, "code flick", currentMonitorOnly: false, x => x);

        Assert.Single(result);
        Assert.Equal((nint)2, result[0].Hwnd);
    }

    [Fact]
    public void FilterAndRank_RanksExactProcessMatchAboveTitleSubstring()
    {
        var result = TaskSwitcherFilter.FilterAndRank(SampleWindows, "code", currentMonitorOnly: false, x => x);

        Assert.Equal(2, result.Count);
        Assert.Equal((nint)2, result[0].Hwnd); // Exact process "Code" beats title prefix "Code Review..."
        Assert.Equal((nint)5, result[1].Hwnd);
    }

    [Fact]
    public void FilterAndRank_PinnedProcesses_FloatToTopPreservingRelativeOrder()
    {
        var result = TaskSwitcherFilter.FilterAndRank(
            SampleWindows,
            "",
            currentMonitorOnly: false,
            x => x,
            pinnedProcesses: ["notepad", "msedge"]);

        Assert.Equal(new nint[] { 3, 4, 1, 2, 5 }, result.Select(w => w.Hwnd).ToArray());
    }

    [Fact]
    public void FilterAndRank_GroupByApp_GroupsSameProcessTogether()
    {
        IReadOnlyList<TaskSwitcherCandidate> windows =
        [
            new(1, "Tab A", "msedge", 1, true, false, false),
            new(2, "Main.cs", "Code", 1, true, false, false),
            new(3, "Tab B", "msedge", 1, true, false, false),
            new(4, "Mail", "OUTLOOK", 1, true, false, false)
        ];

        var result = TaskSwitcherFilter.FilterAndRank(
            windows,
            "",
            currentMonitorOnly: false,
            x => x,
            groupByApp: true);

        Assert.Equal(new nint[] { 1, 3, 2, 4 }, result.Select(w => w.Hwnd).ToArray());
    }

    [Fact]
    public void FilterAndRank_AppAliases_MatchesAndRanksAliasedProcess()
    {
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["msedge"] = "browser, web",
            ["OUTLOOK"] = "mail, email"
        };

        var browserResult = TaskSwitcherFilter.FilterAndRank(
            SampleWindows,
            "browser",
            currentMonitorOnly: false,
            x => x,
            appAliases: aliases);

        Assert.Single(browserResult);
        Assert.Equal((nint)3, browserResult[0].Hwnd);

        var mailResult = TaskSwitcherFilter.FilterAndRank(
            SampleWindows,
            "email",
            currentMonitorOnly: false,
            x => x,
            appAliases: aliases);

        Assert.Single(mailResult);
        Assert.Equal((nint)1, mailResult[0].Hwnd);
    }
}
