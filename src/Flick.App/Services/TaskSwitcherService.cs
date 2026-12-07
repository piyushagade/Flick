using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Flick.Core.Actions;

namespace Flick.App.Services;

/// <summary>
/// Represents an open, switchable top-level window discovered by <see cref="TaskSwitcherService"/>.
/// </summary>
public sealed record TaskSwitcherWindowInfo(
    nint Hwnd,
    string Title,
    string ProcessName,
    string ExePath,
    int MonitorIndex,
    bool IsCurrentMonitor,
    bool IsMinimized,
    bool IsAlwaysOnTop)
{
    public TaskSwitcherCandidate ToCandidate() =>
        new(Hwnd, Title, ProcessName, MonitorIndex, IsCurrentMonitor, IsMinimized, IsAlwaysOnTop);
}

public sealed record CapturedWindowThumbnail(int Width, int Height, byte[] BgraPixels);

/// <summary>
/// Enumerates switchable desktop windows and executes quick window actions for the Task Switcher.
/// </summary>
public sealed class TaskSwitcherService
{
    private static readonly HashSet<string> ExcludedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland"
    };

    public IReadOnlyList<TaskSwitcherWindowInfo> EnumerateWindows(nint excludeHwnd, nint targetMonitor)
    {
        var monitorOrder = BuildMonitorIndexMap();
        nint shellWindow = NativeMethods.GetShellWindow();
        var results = new List<TaskSwitcherWindowInfo>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (hwnd == 0 || hwnd == excludeHwnd || hwnd == shellWindow)
            {
                return true;
            }

            if (!NativeMethods.IsWindowVisible(hwnd))
            {
                return true;
            }

            // Skip cloaked UWP/other-desktop windows.
            if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 &&
                cloaked != 0)
            {
                return true;
            }

            nint exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
            bool isAppWindow = (exStyle & (nint)NativeMethods.WS_EX_APPWINDOW) != 0;
            bool isToolWindow = (exStyle & (nint)NativeMethods.WS_EX_TOOLWINDOW) != 0;

            if (isToolWindow && !isAppWindow)
            {
                return true;
            }

            // Skip owned popup/dialog windows unless explicitly marked WS_EX_APPWINDOW.
            if (!isAppWindow && NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != 0)
            {
                return true;
            }

            string title = ReadWindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title))
            {
                return true;
            }

            string className = ReadClassName(hwnd);
            if (ExcludedClasses.Contains(className))
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0)
            {
                return true;
            }

            (string processName, string exePath) = ResolveProcessInfo(pid);
            nint winMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            int monitorIndex = monitorOrder.TryGetValue(winMonitor, out int idx) ? idx : 1;
            bool isCurrentMonitor = targetMonitor != 0 && winMonitor == targetMonitor;
            bool isMinimized = NativeMethods.IsIconic(hwnd);
            bool isAlwaysOnTop = (exStyle & (nint)NativeMethods.WS_EX_TOPMOST) != 0;

            results.Add(new TaskSwitcherWindowInfo(
                hwnd,
                title,
                processName,
                exePath,
                monitorIndex,
                isCurrentMonitor,
                isMinimized,
                isAlwaysOnTop));

            return true;
        }, 0);

        return results;
    }

    public static void SwitchToWindow(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        if (NativeMethods.IsIconic(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        nint fgHwnd = NativeMethods.GetForegroundWindow();
        uint curThread = NativeMethods.GetCurrentThreadId();
        uint fgThread = fgHwnd != 0 ? NativeMethods.GetWindowThreadProcessId(fgHwnd, out _) : 0;
        uint targetThread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);

        bool attachedFg = fgThread != 0 && fgThread != curThread && NativeMethods.AttachThreadInput(curThread, fgThread, true);
        bool attachedTarget = targetThread != 0 && targetThread != curThread && targetThread != fgThread && NativeMethods.AttachThreadInput(curThread, targetThread, true);

        try
        {
            NativeMethods.BringWindowToTop(hwnd);
            NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachedTarget) NativeMethods.AttachThreadInput(curThread, targetThread, false);
            if (attachedFg) NativeMethods.AttachThreadInput(curThread, fgThread, false);
        }
    }

    public static void CloseWindow(nint hwnd)
    {
        if (hwnd != 0)
        {
            NativeMethods.PostMessage(hwnd, NativeMethods.WM_CLOSE, 0, 0);
        }
    }

    public static void MinimizeWindow(nint hwnd)
    {
        if (hwnd != 0)
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_MINIMIZE);
        }
    }

    public static void ToggleAlwaysOnTop(nint hwnd, bool currentlyTopmost)
    {
        if (hwnd == 0)
        {
            return;
        }

        nint insertAfter = currentlyTopmost ? NativeMethods.HWND_NOTOPMOST : NativeMethods.HWND_TOPMOST;
        NativeMethods.SetWindowPos(
            hwnd,
            insertAfter,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public static void SnapWindowHalf(nint hwnd, bool leftHalf)
    {
        if (hwnd == 0)
        {
            return;
        }

        if (NativeMethods.IsIconic(hwnd) || NativeMethods.IsZoomed(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        nint monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (monitor == 0)
        {
            return;
        }

        var mi = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref mi))
        {
            return;
        }

        var work = mi.rcWork;
        int totalW = work.Right - work.Left;
        int totalH = work.Bottom - work.Top;
        int halfW = totalW / 2;
        int x = leftHalf ? work.Left : work.Left + halfW;
        int w = leftHalf ? halfW : totalW - halfW;

        NativeMethods.SetWindowPos(
            hwnd,
            0,
            x,
            work.Top,
            w,
            totalH,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        NativeMethods.SetForegroundWindow(hwnd);
    }

    public static CapturedWindowThumbnail? CaptureWindowThumbnail(nint hwnd, int maxWidth = 300, int maxHeight = 188)
    {
        if (hwnd == 0 || NativeMethods.IsIconic(hwnd) || !NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            return null;
        }

        int srcW = rect.Right - rect.Left;
        int srcH = rect.Bottom - rect.Top;
        if (srcW <= 16 || srcH <= 16)
        {
            return null;
        }

        double scale = Math.Min((double)maxWidth / srcW, (double)maxHeight / srcH);
        if (scale > 1.0) scale = 1.0;
        int dstW = Math.Max(1, (int)Math.Round(srcW * scale));
        int dstH = Math.Max(1, (int)Math.Round(srcH * scale));

        nint screenDc = NativeMethods.GetDC(0);
        if (screenDc == 0)
        {
            return null;
        }

        nint srcDc = 0, srcBmp = 0, srcOld = 0;
        nint dstDc = 0, dstBmp = 0, dstOld = 0;

        try
        {
            srcDc = NativeMethods.CreateCompatibleDC(screenDc);
            dstDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (srcDc == 0 || dstDc == 0)
            {
                return null;
            }

            var srcBmi = CreateTopDownBmi(srcW, srcH);
            srcBmp = NativeMethods.CreateDIBSection(srcDc, ref srcBmi, 0, out _, 0, 0);
            if (srcBmp == 0)
            {
                return null;
            }
            srcOld = NativeMethods.SelectObject(srcDc, srcBmp);

            if (!NativeMethods.PrintWindow(hwnd, srcDc, NativeMethods.PW_RENDERFULLCONTENT))
            {
                return null;
            }

            var dstBmi = CreateTopDownBmi(dstW, dstH);
            dstBmp = NativeMethods.CreateDIBSection(dstDc, ref dstBmi, 0, out nint dstBits, 0, 0);
            if (dstBmp == 0 || dstBits == 0)
            {
                return null;
            }
            dstOld = NativeMethods.SelectObject(dstDc, dstBmp);

            NativeMethods.SetStretchBltMode(dstDc, NativeMethods.HALFTONE);
            if (!NativeMethods.StretchBlt(
                    dstDc, 0, 0, dstW, dstH,
                    srcDc, 0, 0, srcW, srcH, NativeMethods.SRCCOPY))
            {
                return null;
            }

            byte[] pixels = new byte[dstW * dstH * 4];
            Marshal.Copy(dstBits, pixels, 0, pixels.Length);

            // Some Win32 windows leave alpha = 0 when rendered via PrintWindow; force opaque.
            for (int i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }

            return new CapturedWindowThumbnail(dstW, dstH, pixels);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (dstOld != 0) NativeMethods.SelectObject(dstDc, dstOld);
            if (dstBmp != 0) NativeMethods.DeleteObject(dstBmp);
            if (dstDc != 0) NativeMethods.DeleteDC(dstDc);

            if (srcOld != 0) NativeMethods.SelectObject(srcDc, srcOld);
            if (srcBmp != 0) NativeMethods.DeleteObject(srcBmp);
            if (srcDc != 0) NativeMethods.DeleteDC(srcDc);

            NativeMethods.ReleaseDC(0, screenDc);
        }
    }

    private static NativeMethods.BITMAPINFOHEADER CreateTopDownBmi(int width, int height) => new()
    {
        biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
        biWidth = width,
        biHeight = -height, // top-down DIB
        biPlanes = 1,
        biBitCount = 32,
        biCompression = 0 // BI_RGB
    };

    private static Dictionary<nint, int> BuildMonitorIndexMap()
    {
        var monitors = new List<(nint Handle, int Left, int Top, bool IsPrimary)>();
        NativeMethods.EnumDisplayMonitors(0, 0, (nint hMon, nint _, ref NativeMethods.RECT _, nint _) =>
        {
            var mi = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (NativeMethods.GetMonitorInfo(hMon, ref mi))
            {
                bool isPrimary = (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;
                monitors.Add((hMon, mi.rcMonitor.Left, mi.rcMonitor.Top, isPrimary));
            }
            return true;
        }, 0);

        monitors.Sort(static (a, b) =>
        {
            int primaryCmp = b.IsPrimary.CompareTo(a.IsPrimary);
            if (primaryCmp != 0) return primaryCmp;
            int xCmp = a.Left.CompareTo(b.Left);
            return xCmp != 0 ? xCmp : a.Top.CompareTo(b.Top);
        });

        var map = new Dictionary<nint, int>(monitors.Count);
        for (int i = 0; i < monitors.Count; i++)
        {
            map[monitors[i].Handle] = i + 1;
        }
        return map;
    }

    private static string ReadWindowTitle(nint hwnd)
    {
        char[] buf = new char[512];
        int len = NativeMethods.GetWindowText(hwnd, buf, buf.Length);
        return len > 0 ? new string(buf, 0, len).Trim() : string.Empty;
    }

    private static string ReadClassName(nint hwnd)
    {
        char[] buf = new char[256];
        int len = NativeMethods.GetClassName(hwnd, buf, buf.Length);
        return len > 0 ? new string(buf, 0, len) : string.Empty;
    }

    private static (string ProcessName, string ExePath) ResolveProcessInfo(uint pid)
    {
        string exePath = string.Empty;
        nint hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc != 0)
        {
            try
            {
                char[] buf = new char[1024];
                uint size = (uint)buf.Length;
                if (NativeMethods.QueryFullProcessImageName(hProc, 0, buf, ref size) && size > 0)
                {
                    exePath = new string(buf, 0, (int)size);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hProc);
            }
        }

        if (!string.IsNullOrEmpty(exePath))
        {
            return (Path.GetFileNameWithoutExtension(exePath), exePath);
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return (proc.ProcessName, string.Empty);
        }
        catch
        {
            return ("Unknown", string.Empty);
        }
    }
}
