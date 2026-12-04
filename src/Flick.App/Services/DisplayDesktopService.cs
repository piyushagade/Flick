using System.Runtime.InteropServices;
using Flick.Core.Actions;
using Microsoft.Win32;

namespace Flick.App.Services;

/// <summary>
/// Executes multi-display window/cursor movement and virtual desktop window placement actions.
/// </summary>
internal static class DisplayDesktopService
{
    private static readonly Guid ClsidVirtualDesktopManager = new("aa509086-5ca9-4c25-8f95-589d3c07b48a");

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b")]
    private interface IVirtualDesktopManager
    {
        [PreserveSig]
        int IsWindowOnCurrentVirtualDesktop(nint topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool onCurrentDesktop);

        [PreserveSig]
        int GetWindowDesktopId(nint topLevelWindow, out Guid desktopId);

        [PreserveSig]
        int MoveWindowToDesktop(nint topLevelWindow, [MarshalAs(UnmanagedType.LPStruct)] Guid desktopId);
    }

    public static void MoveWindowToAdjacentMonitor(nint hwnd, int delta, bool maximizeAfter = false)
    {
        if (hwnd == 0)
        {
            return;
        }

        var monitors = GetSortedMonitors();
        nint currentMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        int targetIdx = DisplayDesktopMath.GetWrappedMonitorIndex(monitors, currentMonitor, delta);
        if (targetIdx < 0)
        {
            return;
        }

        MonitorBounds? source = FindMonitor(monitors, currentMonitor);
        if (source is null)
        {
            return;
        }

        MoveWindowToMonitor(hwnd, source.Value, monitors[targetIdx], maximizeAfter);
    }

    public static void MoveWindowToPrimaryMonitor(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        var monitors = GetSortedMonitors();
        MonitorBounds? primary = null;
        foreach (var m in monitors)
        {
            if (m.IsPrimary)
            {
                primary = m;
                break;
            }
        }

        if (primary is null)
        {
            return;
        }

        nint currentMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (currentMonitor == primary.Value.Handle)
        {
            return;
        }

        MonitorBounds? source = FindMonitor(monitors, currentMonitor);
        if (source is null)
        {
            return;
        }

        MoveWindowToMonitor(hwnd, source.Value, primary.Value, maximizeAfter: false);
    }

    public static void CenterWindowOnMonitor(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        nint hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var mi = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(hMonitor, ref mi))
        {
            return;
        }

        if (NativeMethods.IsIconic(hwnd) || NativeMethods.IsZoomed(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        if (!NativeMethods.GetWindowRect(hwnd, out var winRect))
        {
            return;
        }

        int width = Math.Max(1, winRect.Right - winRect.Left);
        int height = Math.Max(1, winRect.Bottom - winRect.Top);
        var work = ToIntRect(mi.rcWork);
        var (x, y) = DisplayDesktopMath.CenterInRect(width, height, work);

        NativeMethods.SetWindowPos(
            hwnd,
            0,
            x,
            y,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    public static void MoveCursorToAdjacentMonitor(int delta)
    {
        if (!NativeMethods.GetCursorPos(out var pt))
        {
            return;
        }

        var monitors = GetSortedMonitors();
        nint currentMonitor = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
        int targetIdx = DisplayDesktopMath.GetWrappedMonitorIndex(monitors, currentMonitor, delta);
        if (targetIdx < 0)
        {
            return;
        }

        MonitorBounds? source = FindMonitor(monitors, currentMonitor);
        if (source is null)
        {
            return;
        }

        var (newX, newY) = DisplayDesktopMath.MapPointToMonitor(
            pt.X,
            pt.Y,
            source.Value.MonitorRect,
            monitors[targetIdx].MonitorRect);

        NativeMethods.SetCursorPos(newX, newY);
    }

    public static bool MoveWindowToAdjacentDesktop(nint hwnd, int delta, bool follow)
    {
        if (hwnd == 0)
        {
            return false;
        }

        try
        {
            var desktopIds = ReadVirtualDesktopIds();
            if (desktopIds.Count < 2)
            {
                return false;
            }

            var vdmType = Type.GetTypeFromCLSID(ClsidVirtualDesktopManager);
            if (vdmType is null)
            {
                return false;
            }

            if (Activator.CreateInstance(vdmType) is not IVirtualDesktopManager vdm)
            {
                return false;
            }

            int hr = vdm.GetWindowDesktopId(hwnd, out Guid currentId);
            if (hr != 0 || currentId == Guid.Empty)
            {
                return false;
            }

            Guid? targetId = DisplayDesktopMath.GetAdjacentDesktopId(desktopIds, currentId, delta);
            if (targetId is null)
            {
                return false;
            }

            hr = vdm.MoveWindowToDesktop(hwnd, targetId.Value);
            if (hr != 0)
            {
                return false;
            }

            if (follow)
            {
                ActionExecutor.SendHotkey(delta > 0 ? "Ctrl+Win+Right" : "Ctrl+Win+Left");
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void MoveWindowToMonitor(nint hwnd, MonitorBounds source, MonitorBounds target, bool maximizeAfter)
    {
        bool wasMaximized = NativeMethods.IsZoomed(hwnd);
        if (NativeMethods.IsIconic(hwnd) || wasMaximized)
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        if (wasMaximized || maximizeAfter)
        {
            NativeMethods.SetWindowPos(
                hwnd,
                0,
                target.WorkRect.Left,
                target.WorkRect.Top,
                target.WorkRect.Width,
                target.WorkRect.Height,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_MAXIMIZE);
            return;
        }

        if (!NativeMethods.GetWindowRect(hwnd, out var winRect))
        {
            return;
        }

        var mapped = DisplayDesktopMath.MapWindowToMonitor(
            ToIntRect(winRect),
            source.WorkRect,
            target.WorkRect);

        NativeMethods.SetWindowPos(
            hwnd,
            0,
            mapped.Left,
            mapped.Top,
            mapped.Width,
            mapped.Height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    private static IReadOnlyList<MonitorBounds> GetSortedMonitors()
    {
        var list = new List<MonitorBounds>();
        NativeMethods.EnumDisplayMonitors(
            0,
            0,
            (nint hMonitor, nint _, ref NativeMethods.RECT _, nint _) =>
            {
                var mi = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
                if (NativeMethods.GetMonitorInfo(hMonitor, ref mi))
                {
                    list.Add(new MonitorBounds(
                        hMonitor,
                        ToIntRect(mi.rcMonitor),
                        ToIntRect(mi.rcWork),
                        (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0));
                }
                return true;
            },
            0);

        return DisplayDesktopMath.SortMonitors(list);
    }

    private static MonitorBounds? FindMonitor(IReadOnlyList<MonitorBounds> monitors, nint hMonitor)
    {
        foreach (var m in monitors)
        {
            if (m.Handle == hMonitor)
            {
                return m;
            }
        }
        return null;
    }

    private static IntRect ToIntRect(NativeMethods.RECT r) => new(r.Left, r.Top, r.Right, r.Bottom);

    private static IReadOnlyList<Guid> ReadVirtualDesktopIds()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops");
        byte[]? raw = key?.GetValue("VirtualDesktopIDs") as byte[];
        return DisplayDesktopMath.ParseVirtualDesktopIds(raw);
    }
}
