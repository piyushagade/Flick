using Flick.App.Localization;
using Flick.App.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace Flick.App.Views;

public sealed partial class TrayPopupWindow : Window
{
    private const double PopupWidthDip = 288;

    private static readonly SolidColorBrush GreenDot = new(Color.FromArgb(255, 34, 197, 94));
    private static readonly SolidColorBrush AmberDot = new(Color.FromArgb(255, 245, 158, 11));
    private static readonly SolidColorBrush BlueDot = new(Color.FromArgb(255, 59, 130, 246));
    private static readonly SolidColorBrush PurpleDot = new(Color.FromArgb(255, 168, 85, 247));
    private static readonly SolidColorBrush EmeraldDot = new(Color.FromArgb(255, 16, 185, 129));
    private static readonly SolidColorBrush MutedDot = new(Color.FromArgb(140, 156, 163, 175));

    public event Action<string>? NavigateAndOpenRequested;
    public event Action? ExitRequested;

    public TrayPopupWindow()
    {
        InitializeComponent();

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
        }
        ExtendsContentIntoTitleBar = true;
        AppWindow.IsShownInSwitchers = false;
        AppWindow.Hide();

        nint hwnd = WindowNative.GetWindowHandle(this);
        nint style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE);
        style &= ~(NativeMethods.WS_CAPTION | NativeMethods.WS_THICKFRAME | NativeMethods.WS_BORDER | NativeMethods.WS_DLGFRAME);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE, style);

        nint exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle &= ~(NativeMethods.WS_EX_DLGMODALFRAME | NativeMethods.WS_EX_WINDOWEDGE | NativeMethods.WS_EX_CLIENTEDGE);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);

        NativeMethods.SetWindowPos(
            hwnd,
            0,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);

        uint corner = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(uint));
        uint noBorder = NativeMethods.DWMWA_COLOR_NONE;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref noBorder, sizeof(uint));

        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated)
            {
                AppWindow.Hide();
            }
        };
    }

    public void ShowAt(int screenX, int screenY)
    {
        RefreshState();

        nint hwnd = WindowNative.GetWindowHandle(this);
        uint dpi = NativeMethods.GetDpiForWindow(hwnd);
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;

        RootBorder.Measure(new Windows.Foundation.Size(PopupWidthDip, double.PositiveInfinity));
        double heightDip = Math.Max(320, Math.Ceiling(RootBorder.DesiredSize.Height));

        int widthPx = (int)Math.Ceiling(PopupWidthDip * scale);
        int heightPx = (int)Math.Ceiling(heightDip * scale);

        var display = DisplayArea.GetFromPoint(new PointInt32(screenX, screenY), DisplayAreaFallback.Primary);
        var work = display.WorkArea;

        int x = Math.Clamp(screenX - widthPx + (int)(16 * scale), work.X + 8, work.X + work.Width - widthPx - 8);
        int y = Math.Clamp(screenY - heightPx - (int)(10 * scale), work.Y + 8, work.Y + work.Height - heightPx - 8);

        AppWindow.MoveAndResize(new RectInt32(x, y, widthPx, heightPx));
        AppWindow.Show();

        NativeMethods.SetForegroundWindow(hwnd);
        Activate();
    }

    public void RefreshState()
    {
        var s = App.Engine.Profile.Settings;
        if (Content is FrameworkElement root)
        {
            root.RequestedTheme = s.ThemePreference switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }

        bool masterOn = s.IsEnabled;
        StatusPillDot.Fill = masterOn ? GreenDot : AmberDot;
        StatusPillText.Text = masterOn ? L.T("Common.Active") : L.T("Common.Paused");

        MasterDot.Fill = masterOn ? GreenDot : AmberDot;
        MasterText.Text = masterOn ? L.T("Tray.AllGesturesActive") : L.T("Tray.ActivateFlick");
        MasterCheck.Visibility = masterOn ? Visibility.Visible : Visibility.Collapsed;

        TouchpadDot.Fill = (masterOn && s.EnableTouchpadGestures) ? BlueDot : MutedDot;
        TouchpadCheck.Visibility = s.EnableTouchpadGestures ? Visibility.Visible : Visibility.Collapsed;

        ChordDot.Fill = (masterOn && s.EnableKeyboardChords) ? PurpleDot : MutedDot;
        ChordCheck.Visibility = s.EnableKeyboardChords ? Visibility.Visible : Visibility.Collapsed;

        KnockDot.Fill = (masterOn && s.EnableKnockDetection) ? AmberDot : MutedDot;
        KnockCheck.Visibility = s.EnableKnockDetection ? Visibility.Visible : Visibility.Collapsed;

        EventDot.Fill = (masterOn && s.EnableSystemEvents) ? EmeraldDot : MutedDot;
        EventCheck.Visibility = s.EnableSystemEvents ? Visibility.Visible : Visibility.Collapsed;

        CatLockDot.Fill = (masterOn && s.CatLock.Enabled) ? new SolidColorBrush(Color.FromArgb(255, 236, 72, 153)) : MutedDot;
        CatLockCheck.Visibility = s.CatLock.Enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleMaster_Click(object sender, RoutedEventArgs e)
    {
        App.Engine.Profile.Settings.IsEnabled = !App.Engine.Profile.Settings.IsEnabled;
        App.Engine.SaveProfile();
        RefreshState();
    }

    private void ToggleTouchpad_Click(object sender, RoutedEventArgs e)
    {
        App.Engine.Profile.Settings.EnableTouchpadGestures = !App.Engine.Profile.Settings.EnableTouchpadGestures;
        App.Engine.SaveProfile();
        RefreshState();
    }

    private void ToggleChords_Click(object sender, RoutedEventArgs e)
    {
        App.Engine.Profile.Settings.EnableKeyboardChords = !App.Engine.Profile.Settings.EnableKeyboardChords;
        App.Engine.SaveProfile();
        RefreshState();
    }

    private void ToggleKnock_Click(object sender, RoutedEventArgs e)
    {
        App.Engine.Profile.Settings.EnableKnockDetection = !App.Engine.Profile.Settings.EnableKnockDetection;
        App.Engine.SaveProfile();
        RefreshState();
    }

    private void ToggleEvents_Click(object sender, RoutedEventArgs e)
    {
        App.Engine.Profile.Settings.EnableSystemEvents = !App.Engine.Profile.Settings.EnableSystemEvents;
        App.Engine.SaveProfile();
        RefreshState();
    }

    private void ToggleCatLock_Click(object sender, RoutedEventArgs e)
    {
        App.Engine.Profile.Settings.CatLock.Enabled = !App.Engine.Profile.Settings.CatLock.Enabled;
        App.Engine.SaveProfile();
        RefreshState();
    }

    private void ManualCatLock_Click(object sender, RoutedEventArgs e)
    {
        AppWindow.Hide();
        App.Engine.CatLock.TriggerManualLock("Manual lock from system tray.");
    }

    private void GoGlobal_Click(object sender, RoutedEventArgs e)
    {
        AppWindow.Hide();
        NavigateAndOpenRequested?.Invoke("global");
    }

    private void GoSettings_Click(object sender, RoutedEventArgs e)
    {
        AppWindow.Hide();
        NavigateAndOpenRequested?.Invoke("settings");
    }

    private void OpenFlick_Click(object sender, RoutedEventArgs e)
    {
        AppWindow.Hide();
        NavigateAndOpenRequested?.Invoke("home");
    }

    private void ExitFlick_Click(object sender, RoutedEventArgs e)
    {
        AppWindow.Hide();
        ExitRequested?.Invoke();
    }
}
