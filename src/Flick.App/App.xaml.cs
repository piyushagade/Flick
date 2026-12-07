using Flick.App.Services;
using Flick.App.Views;
using Flick.Core.Localization;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Flick.App;

public partial class App : Application
{
    private MainWindow? _window;
    private TrayPopupWindow? _trayPopup;
    private bool _isExiting;
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;

    public static GestureEngineService Engine { get; } = new();
    public static TrayIconService Tray { get; } = new();
    public static nint MainWindowHandle { get; private set; }
    public static MainWindow? MainWindowInstance { get; private set; }
    private static Action? _exitHandler;

    public static void RequestExit() => _exitHandler?.Invoke();

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cmdArgs = Environment.GetCommandLineArgs();
        bool startMinimized = cmdArgs.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        // If relaunched for elevation, wait briefly for the previous instance to release the mutex.
        for (int i = 0; i < cmdArgs.Length - 1; i++)
        {
            if (string.Equals(cmdArgs[i], "--replace-pid", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(cmdArgs[i + 1], out int oldPid))
            {
                try
                {
                    using var oldProc = System.Diagnostics.Process.GetProcessById(oldPid);
                    oldProc.WaitForExit(5000);
                }
                catch { }
                break;
            }
        }

        _singleInstanceMutex = new Mutex(true, @"Local\Flick.SingleInstance.Mutex", out bool createdNew);
        if (!createdNew)
        {
            for (int attempt = 0; attempt < 20 && !createdNew; attempt++)
            {
                Thread.Sleep(100);
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = new Mutex(true, @"Local\Flick.SingleInstance.Mutex", out createdNew);
                if (createdNew) break;
            }
        }
        if (!createdNew)
        {
            try
            {
                using var existingEv = EventWaitHandle.OpenExisting(@"Local\Flick.SingleInstance.Activate");
                existingEv.Set();
            }
            catch { }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Exit();
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Flick.SingleInstance.Activate");

        if (Engine.Profile.Settings.RunAsAdministrator &&
            !ElevationService.IsRunningAsAdministrator() &&
            !cmdArgs.Any(a => string.Equals(a, "--no-elevate", StringComparison.OrdinalIgnoreCase)))
        {
            _singleInstanceMutex.ReleaseMutex();
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            _activateEvent.Dispose();
            _activateEvent = null;

            if (ElevationService.RestartAsAdministrator(startMinimized))
            {
                Exit();
                return;
            }

            _singleInstanceMutex = new Mutex(true, @"Local\Flick.SingleInstance.Mutex", out _);
            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Flick.SingleInstance.Activate");
        }

        ApplyLanguage(Engine.Profile.Settings.Language);

        _window = new MainWindow(startMinimized);
        MainWindowInstance = _window;
        if (startMinimized)
        {
            _window.AppWindow.Hide();
        }

        nint hwnd = WindowNative.GetWindowHandle(_window);
        MainWindowHandle = hwnd;
        _window.AppWindow.Closing += (_, e) =>
        {
            _window.PersistWindowBoundsNow();
            if (!_isExiting && Engine.Profile.Settings.MinimizeToTray)
            {
                e.Cancel = true;
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
            }
        };

        ApplyTheme(Engine.Profile.Settings.ThemePreference);
        Engine.Start(_window.DispatcherQueue);

        void ShowMainWindow()
        {
            int cmd = NativeMethods.IsIconic(hwnd) ? NativeMethods.SW_RESTORE : NativeMethods.SW_SHOW;
            NativeMethods.ShowWindow(hwnd, cmd);
            if (Engine.Profile.Settings.WindowMaximized &&
                _window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p &&
                p.State != Microsoft.UI.Windowing.OverlappedPresenterState.Maximized)
            {
                p.Maximize();
            }
            NativeMethods.SetForegroundWindow(hwnd);
            _window.Activate();
        }

        void ExitApplication()
        {
            _window.DispatcherQueue.TryEnqueue(() =>
            {
                _isExiting = true;
                _window.PersistWindowBoundsNow();
                try { _activateEvent?.Set(); } catch { }
                _activateEvent?.Dispose();
                _activateEvent = null;
                Tray.Dispose();
                Engine.Dispose();
                try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
                _singleInstanceMutex?.Dispose();
                _singleInstanceMutex = null;
                _trayPopup?.Close();
                _window.Close();
                Exit();
            });
        }

        _ = Task.Run(() =>
        {
            while (!_isExiting && _activateEvent is { } ev)
            {
                try
                {
                    if (ev.WaitOne() && !_isExiting)
                    {
                        _window.DispatcherQueue.TryEnqueue(ShowMainWindow);
                    }
                }
                catch
                {
                    break;
                }
            }
        });

        _trayPopup = new TrayPopupWindow();
        _trayPopup.NavigateAndOpenRequested += tag =>
        {
            _window.DispatcherQueue.TryEnqueue(() =>
            {
                ShowMainWindow();
                _window.NavigateTo(tag);
            });
        };
        _trayPopup.ExitRequested += ExitApplication;
        _exitHandler = ExitApplication;

        Engine.ProfileChanged += () => Tray.UpdateIcon();
        LocalizationService.Instance.LanguageChanged += _ => Tray.UpdateIcon();

        Tray.IsEngineEnabled = () => Engine.Profile.Settings.IsEnabled;
        Tray.OpenRequested += () => _window.DispatcherQueue.TryEnqueue(ShowMainWindow);
        Tray.MenuRequested += (x, y) => _window.DispatcherQueue.TryEnqueue(() => _trayPopup.ShowAt(x, y));
        Tray.ToggleEnabledRequested += () =>
        {
            _window.DispatcherQueue.TryEnqueue(() =>
            {
                Engine.Profile.Settings.IsEnabled = !Engine.Profile.Settings.IsEnabled;
                Engine.SaveProfile();
            });
        };
        Tray.ExitRequested += ExitApplication;
        Tray.Start();

        if (!startMinimized)
        {
            _window.Activate();
        }
    }

    public void ApplyTheme(string themePreference)
    {
        if (_window?.Content is FrameworkElement root)
        {
            root.RequestedTheme = themePreference switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
    }

    public void ApplyLanguage(string? languageCode)
    {
        LocalizationService.Instance.SetLanguage(languageCode);
    }
}
