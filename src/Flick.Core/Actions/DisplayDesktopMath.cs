namespace Flick.Core.Actions;

public readonly record struct IntRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
}

public readonly record struct MonitorBounds(nint Handle, IntRect MonitorRect, IntRect WorkRect, bool IsPrimary);

/// <summary>
/// Pure geometry and layout helpers for multi-display and virtual desktop actions.
/// </summary>
public static class DisplayDesktopMath
{
    /// <summary>
    /// Sorts monitors deterministically from left-to-right, then top-to-bottom.
    /// </summary>
    public static IReadOnlyList<MonitorBounds> SortMonitors(IEnumerable<MonitorBounds> monitors)
    {
        return monitors
            .OrderBy(m => m.MonitorRect.Left)
            .ThenBy(m => m.MonitorRect.Top)
            .ThenBy(m => m.Handle)
            .ToArray();
    }

    /// <summary>
    /// Returns the index of the target monitor when stepping by <paramref name="delta"/> (wrapping around).
    /// Returns -1 if fewer than 2 monitors exist or the current monitor is not found.
    /// </summary>
    public static int GetWrappedMonitorIndex(IReadOnlyList<MonitorBounds> sortedMonitors, nint currentHandle, int delta)
    {
        if (sortedMonitors.Count < 2)
        {
            return -1;
        }

        int currentIdx = -1;
        for (int i = 0; i < sortedMonitors.Count; i++)
        {
            if (sortedMonitors[i].Handle == currentHandle)
            {
                currentIdx = i;
                break;
            }
        }

        if (currentIdx < 0)
        {
            return -1;
        }

        int count = sortedMonitors.Count;
        return ((currentIdx + delta) % count + count) % count;
    }

    /// <summary>
    /// Maps a window rectangle proportionally from <paramref name="sourceWork"/> to <paramref name="targetWork"/>,
    /// clamping size and position so the window stays within <paramref name="targetWork"/>.
    /// </summary>
    public static IntRect MapWindowToMonitor(IntRect windowRect, IntRect sourceWork, IntRect targetWork)
    {
        int width = Math.Clamp(windowRect.Width, 1, Math.Max(1, targetWork.Width));
        int height = Math.Clamp(windowRect.Height, 1, Math.Max(1, targetWork.Height));

        int sourceSlackX = Math.Max(0, sourceWork.Width - windowRect.Width);
        int targetSlackX = Math.Max(0, targetWork.Width - width);
        int offsetX = sourceSlackX > 0
            ? (int)Math.Round((double)(windowRect.Left - sourceWork.Left) / sourceSlackX * targetSlackX)
            : 0;

        int sourceSlackY = Math.Max(0, sourceWork.Height - windowRect.Height);
        int targetSlackY = Math.Max(0, targetWork.Height - height);
        int offsetY = sourceSlackY > 0
            ? (int)Math.Round((double)(windowRect.Top - sourceWork.Top) / sourceSlackY * targetSlackY)
            : 0;

        int newLeft = Math.Clamp(targetWork.Left + offsetX, targetWork.Left, Math.Max(targetWork.Left, targetWork.Right - width));
        int newTop = Math.Clamp(targetWork.Top + offsetY, targetWork.Top, Math.Max(targetWork.Top, targetWork.Bottom - height));

        return new IntRect(newLeft, newTop, newLeft + width, newTop + height);
    }

    /// <summary>
    /// Computes centered coordinates for a window of size (<paramref name="width"/>, <paramref name="height"/>)
    /// within <paramref name="workArea"/>.
    /// </summary>
    public static (int X, int Y) CenterInRect(int width, int height, IntRect workArea)
    {
        int clampedW = Math.Clamp(width, 1, Math.Max(1, workArea.Width));
        int clampedH = Math.Clamp(height, 1, Math.Max(1, workArea.Height));
        int x = workArea.Left + (workArea.Width - clampedW) / 2;
        int y = workArea.Top + (workArea.Height - clampedH) / 2;
        return (x, y);
    }

    /// <summary>
    /// Maps a cursor point proportionally from <paramref name="sourceMonitor"/> to <paramref name="targetMonitor"/>.
    /// </summary>
    public static (int X, int Y) MapPointToMonitor(int x, int y, IntRect sourceMonitor, IntRect targetMonitor)
    {
        double rx = sourceMonitor.Width > 1
            ? Math.Clamp((double)(x - sourceMonitor.Left) / (sourceMonitor.Width - 1), 0.0, 1.0)
            : 0.5;
        double ry = sourceMonitor.Height > 1
            ? Math.Clamp((double)(y - sourceMonitor.Top) / (sourceMonitor.Height - 1), 0.0, 1.0)
            : 0.5;

        int newX = targetMonitor.Left + (int)Math.Round(rx * Math.Max(0, targetMonitor.Width - 1));
        int newY = targetMonitor.Top + (int)Math.Round(ry * Math.Max(0, targetMonitor.Height - 1));
        return (newX, newY);
    }

    /// <summary>
    /// Parses the REG_BINARY VirtualDesktopIDs registry value (sequence of 16-byte GUIDs).
    /// </summary>
    public static IReadOnlyList<Guid> ParseVirtualDesktopIds(byte[]? rawBytes)
    {
        if (rawBytes is null || rawBytes.Length < 16)
        {
            return [];
        }

        int count = rawBytes.Length / 16;
        var ids = new Guid[count];
        for (int i = 0; i < count; i++)
        {
            ids[i] = new Guid(rawBytes.AsSpan(i * 16, 16));
        }

        return ids;
    }

    /// <summary>
    /// Returns the adjacent virtual desktop ID when stepping by <paramref name="delta"/> (clamped, no wrap),
    /// or <see langword="null"/> if no adjacent desktop exists.
    /// </summary>
    public static Guid? GetAdjacentDesktopId(IReadOnlyList<Guid> desktopIds, Guid currentId, int delta)
    {
        for (int i = 0; i < desktopIds.Count; i++)
        {
            if (desktopIds[i] == currentId)
            {
                int targetIdx = i + delta;
                if (targetIdx >= 0 && targetIdx < desktopIds.Count)
                {
                    return desktopIds[targetIdx];
                }
                return null;
            }
        }

        return null;
    }
}
