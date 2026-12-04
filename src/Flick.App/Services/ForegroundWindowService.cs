using System.Diagnostics;
using System.Runtime.InteropServices;
using Flick.Core.Models;

namespace Flick.App.Services;

public sealed record ForegroundAppInfo(nint WindowHandle, string ProcessName, string WindowTitle);

/// <summary>
/// Inspects the active foreground window, fullscreen state, modifier keys, and running desktop processes.
/// </summary>
public sealed class ForegroundWindowService
{
    private const long CacheTtlMs = 150;

    [ThreadStatic]
    private static char[]? t_titleBuffer;

    private readonly object _cacheGate = new();
    private nint _cachedHwnd;
    private long _cachedAtMs;
    private ForegroundAppInfo? _cachedApp;

    public static ModifierKeyFilter GetActiveModifiers()
    {
        var mods = ModifierKeyFilter.None;
        if ((NativeMethods.GetAsyncKeyState(0x11) & 0x8000) != 0) mods |= ModifierKeyFilter.Ctrl;
        if ((NativeMethods.GetAsyncKeyState(0x12) & 0x8000) != 0) mods |= ModifierKeyFilter.Alt;
        if ((NativeMethods.GetAsyncKeyState(0x10) & 0x8000) != 0) mods |= ModifierKeyFilter.Shift;
        return mods;
    }

    public bool IsForegroundFullscreen(ForegroundAppInfo? app = null)
    {
        app ??= GetForegroundApp();
        if (app.WindowHandle == 0 ||
            string.Equals(app.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // A normal maximized desktop window (with a titlebar/caption) on a monitor without a taskbar
        // has GetWindowRect >= rcMonitor due to invisible resize borders; do not treat it as fullscreen.
        if (NativeMethods.IsZoomed(app.WindowHandle) &&
            (NativeMethods.GetWindowLongPtr(app.WindowHandle, NativeMethods.GWL_STYLE) & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION)
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(app.WindowHandle, out var rect))
        {
            return false;
        }

        nint monitor = NativeMethods.MonitorFromWindow(app.WindowHandle, 2); // MONITOR_DEFAULTTONEAREST
        if (monitor == 0) return false;

        var mi = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref mi))
        {
            return false;
        }

        return rect.Left <= mi.rcMonitor.Left &&
               rect.Top <= mi.rcMonitor.Top &&
               rect.Right >= mi.rcMonitor.Right &&
               rect.Bottom >= mi.rcMonitor.Bottom;
    }

    public ForegroundAppInfo GetForegroundApp()
    {
        nint hwnd = NativeMethods.GetForegroundWindow();
        long nowMs = Environment.TickCount64;

        lock (_cacheGate)
        {
            if (_cachedApp is not null && hwnd == _cachedHwnd && nowMs - _cachedAtMs < CacheTtlMs)
            {
                return _cachedApp;
            }
        }

        var info = GetAppInfoForWindow(hwnd);

        lock (_cacheGate)
        {
            _cachedHwnd = hwnd;
            _cachedAtMs = nowMs;
            _cachedApp = info;
        }

        return info;
    }

    public ForegroundAppInfo GetWindowAtPoint(int x, int y)
    {
        nint hwnd = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = x, Y = y });
        if (hwnd == 0)
        {
            return new ForegroundAppInfo(0, string.Empty, string.Empty);
        }

        nint root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        return GetAppInfoForWindow(root != 0 ? root : hwnd);
    }

    private static ForegroundAppInfo GetAppInfoForWindow(nint hwnd)
    {
        if (hwnd == 0)
        {
            return new ForegroundAppInfo(0, string.Empty, string.Empty);
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        string processName = string.Empty;

        if (pid != 0)
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                processName = proc.ProcessName;
            }
            catch
            {
                // Process may have exited or require elevation.
            }
        }

        char[] buffer = t_titleBuffer ??= new char[256];
        int len = NativeMethods.GetWindowText(hwnd, buffer, buffer.Length);
        string title = len > 0 ? new string(buffer, 0, len) : string.Empty;

        return new ForegroundAppInfo(hwnd, processName, title);
    }

    public IReadOnlyList<string> GetRunningWindowedProcesses()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.MainWindowHandle != 0 && !string.IsNullOrWhiteSpace(proc.ProcessName))
                {
                    names.Add(proc.ProcessName);
                }
            }
            catch
            {
                // Ignore inaccessible processes.
            }
            finally
            {
                proc.Dispose();
            }
        }

        return [.. names];
    }
}
