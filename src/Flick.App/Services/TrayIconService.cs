using System.Runtime.InteropServices;
using Flick.Core.Localization;

namespace Flick.App.Services;

/// <summary>
/// Manages the Windows system tray icon and context menu for background operation.
/// </summary>
public sealed unsafe class TrayIconService : IDisposable
{
    private const uint WmTrayCallback = NativeMethods.WM_USER + 201;
    private const uint WmUpdateIcon = NativeMethods.WM_USER + 202;
    private const uint TrayIconId = 1;
    private const uint CmdOpen = 1001;
    private const uint CmdToggle = 1002;
    private const uint CmdExit = 1003;

    private Thread? _thread;
    private uint _threadId;
    private nint _hwnd;
    private nint _activeIcon;
    private nint _pausedIcon;
    private NativeMethods.WndProcDelegate? _wndProc;
    private bool _disposed;

    public Func<bool> IsEngineEnabled { get; set; } = () => true;
    public event Action? OpenRequested;
    public event Action<int, int>? MenuRequested;
    public event Action? ToggleEnabledRequested;
    public event Action? ExitRequested;

    public void UpdateIcon()
    {
        if (_hwnd != 0 && !_disposed)
        {
            NativeMethods.PostMessage(_hwnd, WmUpdateIcon, 0, 0);
        }
    }

    public void Start()
    {
        if (_thread is not null)
        {
            return;
        }

        _thread = new Thread(TrayThreadLoop)
        {
            IsBackground = true,
            Name = "Flick.TrayIcon"
        };
        _thread.Start();
    }

    private void TrayThreadLoop()
    {
        _threadId = NativeMethods.GetCurrentThreadId();
        _wndProc = WndProc;

        string className = "FlickTrayWindowClass";
        nint hInstance = NativeMethods.GetModuleHandle(null);

        var wc = new NativeMethods.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInstance,
            lpszClassName = className
        };

        NativeMethods.RegisterClassEx(ref wc);

        _hwnd = NativeMethods.CreateWindowEx(
            0, className, "FlickTray", 0,
            0, 0, 0, 0,
            0, 0, hInstance, 0);

        AddTrayIcon();

        while (NativeMethods.GetMessage(out var msg, 0, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessage(ref msg);
        }

        RemoveTrayIcon();

        if (_hwnd != 0)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = 0;
        }
    }

    private void AddTrayIcon()
    {
        string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "flick.ico");
        _activeIcon = File.Exists(icoPath)
            ? NativeMethods.LoadImage(0, icoPath, NativeMethods.IMAGE_ICON, 32, 32, NativeMethods.LR_LOADFROMFILE)
            : 0;
        if (_activeIcon == 0)
        {
            _activeIcon = NativeMethods.LoadIcon(0, 32512); // IDI_APPLICATION
        }

        _pausedIcon = CreatePausedIcon(_activeIcon);

        var nid = BuildNotifyIconData(IsEngineEnabled());
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref nid);
    }

    private NativeMethods.NOTIFYICONDATA BuildNotifyIconData(bool enabled)
    {
        nint icon = enabled ? _activeIcon : (_pausedIcon != 0 ? _pausedIcon : _activeIcon);
        var nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = WmTrayCallback,
            hIcon = icon
        };

        string tip = enabled
            ? LocalizationService.Instance.Get("App.TrayTipActive")
            : LocalizationService.Instance.Get("App.TrayTipPaused");
        for (int i = 0; i < tip.Length && i < 127; i++)
        {
            nid.szTip[i] = tip[i];
        }
        return nid;
    }

    private static nint CreatePausedIcon(nint sourceIcon)
    {
        if (sourceIcon == 0 || !GetIconInfo(sourceIcon, out var info))
        {
            return 0;
        }

        try
        {
            if (info.hbmColor == 0) return 0;

            nint screenDc = NativeMethods.GetDC(0);
            nint memDc = NativeMethods.CreateCompatibleDC(screenDc);
            try
            {
                var bmi = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = 32,
                    biHeight = -32,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                };

                uint[] pixels = new uint[32 * 32];
                fixed (uint* p = pixels)
                {
                    if (GetDIBits(memDc, info.hbmColor, 0, 32, (nint)p, ref bmi, 0) == 0)
                    {
                        return 0;
                    }

                    for (int i = 0; i < pixels.Length; i++)
                    {
                        uint px = pixels[i];
                        byte a = (byte)(px >> 24);
                        if (a == 0) continue;

                        byte r = (byte)((px >> 16) & 0xFF);
                        byte g = (byte)((px >> 8) & 0xFF);
                        byte b = (byte)(px & 0xFF);
                        float lum = 0.299f * r + 0.587f * g + 0.114f * b;

                        // Warm muted amber/gray tint so paused state is unmistakable in the tray.
                        byte nr = (byte)Math.Clamp((int)(lum * 1.12f), 0, 255);
                        byte ng = (byte)Math.Clamp((int)(lum * 0.78f), 0, 255);
                        byte nb = (byte)Math.Clamp((int)(lum * 0.35f), 0, 255);
                        pixels[i] = ((uint)a << 24) | ((uint)nr << 16) | ((uint)ng << 8) | nb;
                    }

                    _ = SetDIBits(memDc, info.hbmColor, 0, 32, (nint)p, ref bmi, 0);
                }

                return CreateIconIndirect(ref info);
            }
            finally
            {
                NativeMethods.DeleteDC(memDc);
                NativeMethods.ReleaseDC(0, screenDc);
            }
        }
        finally
        {
            if (info.hbmColor != 0) NativeMethods.DeleteObject(info.hbmColor);
            if (info.hbmMask != 0) NativeMethods.DeleteObject(info.hbmMask);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public int fIcon;
        public int xHotspot;
        public int yHotspot;
        public nint hbmMask;
        public nint hbmColor;
    }

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll")]
    private static extern nint CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, nint lpvBits, ref NativeMethods.BITMAPINFOHEADER lpbmi, uint usage);

    [DllImport("gdi32.dll")]
    private static extern int SetDIBits(nint hdc, nint hbm, uint start, uint cLines, nint lpBits, ref NativeMethods.BITMAPINFOHEADER lpbmi, uint usage);

    private void RemoveTrayIcon()
    {
        if (_hwnd == 0)
        {
            return;
        }

        var nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = TrayIconId
        };
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref nid);
    }

    private nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmUpdateIcon)
        {
            var nid = BuildNotifyIconData(IsEngineEnabled());
            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref nid);
            return 0;
        }

        if (msg == WmTrayCallback)
        {
            uint mouseMsg = (uint)lParam;
            if (mouseMsg == NativeMethods.WM_LBUTTONDBLCLK)
            {
                OpenRequested?.Invoke();
            }
            else if (mouseMsg == NativeMethods.WM_RBUTTONUP_TRAY)
            {
                if (MenuRequested is { } handler)
                {
                    NativeMethods.GetCursorPos(out var pt);
                    handler(pt.X, pt.Y);
                }
                else
                {
                    ShowContextMenu(hWnd);
                }
            }
            return 0;
        }

        return NativeMethods.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private void ShowContextMenu(nint hWnd)
    {
        nint menu = NativeMethods.CreatePopupMenu();
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, CmdOpen, "Open Flick");
        string toggleLabel = IsEngineEnabled() ? "Pause Gestures" : "Resume Gestures";
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, CmdToggle, toggleLabel);
        NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, 0, string.Empty);
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, CmdExit, "Exit Flick");

        NativeMethods.GetCursorPos(out var pt);
        NativeMethods.SetForegroundWindow(hWnd);

        uint cmd = NativeMethods.TrackPopupMenu(
            menu,
            NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_RIGHTBUTTON,
            pt.X, pt.Y, 0, hWnd, 0);

        NativeMethods.DestroyMenu(menu);

        switch (cmd)
        {
            case CmdOpen:
                OpenRequested?.Invoke();
                break;
            case CmdToggle:
                ToggleEnabledRequested?.Invoke();
                break;
            case CmdExit:
                ExitRequested?.Invoke();
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_threadId != 0)
        {
            NativeMethods.PostThreadMessage(_threadId, NativeMethods.WM_QUIT, 0, 0);
        }
    }
}
