using Flick.Core.Actions;
using Xunit;

namespace Flick.Core.Tests;

public sealed class DisplayDesktopMathTests
{
    [Fact]
    public void SortMonitorsOrdersLeftToRightThenTopToBottom()
    {
        var right = new MonitorBounds(3, new IntRect(1920, 0, 3840, 1080), new IntRect(1920, 0, 3840, 1040), false);
        var leftBottom = new MonitorBounds(2, new IntRect(0, 1080, 1920, 2160), new IntRect(0, 1080, 1920, 2120), false);
        var leftTop = new MonitorBounds(1, new IntRect(0, 0, 1920, 1080), new IntRect(0, 0, 1920, 1040), true);

        var sorted = DisplayDesktopMath.SortMonitors([right, leftBottom, leftTop]);

        Assert.Equal([1, 2, 3], sorted.Select(m => (int)m.Handle));
    }

    [Fact]
    public void GetWrappedMonitorIndexWrapsInBothDirections()
    {
        var monitors = DisplayDesktopMath.SortMonitors(
        [
            new MonitorBounds(10, new IntRect(0, 0, 1920, 1080), new IntRect(0, 0, 1920, 1040), true),
            new MonitorBounds(20, new IntRect(1920, 0, 3840, 1080), new IntRect(1920, 0, 3840, 1040), false),
            new MonitorBounds(30, new IntRect(3840, 0, 5760, 1080), new IntRect(3840, 0, 5760, 1040), false)
        ]);

        Assert.Equal(1, DisplayDesktopMath.GetWrappedMonitorIndex(monitors, 10, +1));
        Assert.Equal(2, DisplayDesktopMath.GetWrappedMonitorIndex(monitors, 10, -1));
        Assert.Equal(0, DisplayDesktopMath.GetWrappedMonitorIndex(monitors, 30, +1));
        Assert.Equal(1, DisplayDesktopMath.GetWrappedMonitorIndex(monitors, 30, -1));
        Assert.Equal(-1, DisplayDesktopMath.GetWrappedMonitorIndex(monitors, 999, +1));
        Assert.Equal(-1, DisplayDesktopMath.GetWrappedMonitorIndex([monitors[0]], 10, +1));
    }

    [Fact]
    public void MapWindowToMonitorScalesAndClampsOversizedWindow()
    {
        var sourceWork = new IntRect(0, 0, 2560, 1400);
        var targetWork = new IntRect(2560, 0, 3840, 720); // smaller 1280x720 monitor
        var windowRect = new IntRect(400, 200, 2000, 1200); // 1600x1000 window

        var mapped = DisplayDesktopMath.MapWindowToMonitor(windowRect, sourceWork, targetWork);

        Assert.Equal(1280, mapped.Width);
        Assert.Equal(720, mapped.Height);
        Assert.True(mapped.Left >= targetWork.Left && mapped.Right <= targetWork.Right);
        Assert.True(mapped.Top >= targetWork.Top && mapped.Bottom <= targetWork.Bottom);
    }

    [Fact]
    public void MapWindowToMonitorPreservesRelativeOffset()
    {
        var sourceWork = new IntRect(0, 0, 2000, 1000);
        var targetWork = new IntRect(2000, 0, 4000, 1000);
        var windowRect = new IntRect(500, 250, 1500, 750); // centered 1000x500

        var mapped = DisplayDesktopMath.MapWindowToMonitor(windowRect, sourceWork, targetWork);

        Assert.Equal(new IntRect(2500, 250, 3500, 750), mapped);
    }

    [Fact]
    public void CenterInRectCentersAndClamps()
    {
        var work = new IntRect(1920, 0, 3840, 1040); // 1920x1040
        var (x, y) = DisplayDesktopMath.CenterInRect(800, 600, work);

        Assert.Equal(1920 + (1920 - 800) / 2, x);
        Assert.Equal((1040 - 600) / 2, y);
    }

    [Fact]
    public void MapPointToMonitorMapsCenterToCenter()
    {
        var source = new IntRect(0, 0, 1920, 1080);
        var target = new IntRect(1920, 0, 4480, 1440); // 2560x1440

        var (x, y) = DisplayDesktopMath.MapPointToMonitor(960, 540, source, target);

        Assert.InRange(x, 3198, 3202);
        Assert.InRange(y, 718, 722);
    }

    [Fact]
    public void ParseVirtualDesktopIdsAndGetAdjacentDesktopIdWork()
    {
        var g1 = Guid.NewGuid();
        var g2 = Guid.NewGuid();
        var g3 = Guid.NewGuid();

        byte[] raw = [.. g1.ToByteArray(), .. g2.ToByteArray(), .. g3.ToByteArray()];
        var parsed = DisplayDesktopMath.ParseVirtualDesktopIds(raw);

        Assert.Equal([g1, g2, g3], parsed);
        Assert.Equal(g2, DisplayDesktopMath.GetAdjacentDesktopId(parsed, g1, +1));
        Assert.Null(DisplayDesktopMath.GetAdjacentDesktopId(parsed, g1, -1));
        Assert.Equal(g2, DisplayDesktopMath.GetAdjacentDesktopId(parsed, g3, -1));
        Assert.Null(DisplayDesktopMath.GetAdjacentDesktopId(parsed, g3, +1));
    }
}
