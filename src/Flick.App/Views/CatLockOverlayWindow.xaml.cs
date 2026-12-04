using Flick.App.Services;
using Flick.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace Flick.App.Views;

public sealed partial class CatLockOverlayWindow : Window
{
    private readonly Action<string> _onUnlock;
    private readonly Random _rng = new();
    private readonly DispatcherTimer _countdownTimer;
    private readonly DispatcherTimer _effectTimer;
    private readonly List<Border> _sequenceTiles = [];

    private CatLockSettings _settings = new();
    private bool _isCinema;
    private bool _isCleaner;
    private long _countdownStartMs;
    private double _countdownDurationSec = 10;

    // Animated theme state
    private CatLockTheme _activeTheme = CatLockTheme.Synthwave;
    private double[]? _matrixDrops;
    private TextBlock[]? _matrixChars;
    private double _gridOffset;
    private readonly List<(Ellipse Dot, double Speed)> _stars = [];
    private int _effectWidth = 1920;
    private int _effectHeight = 1080;

    public CatLockOverlayWindow(Action<string> onUnlock)
    {
        _onUnlock = onUnlock;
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

        nint hwnd = WindowNative.GetWindowHandle(this);
        nint style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE);
        style &= ~(NativeMethods.WS_CAPTION | NativeMethods.WS_THICKFRAME | NativeMethods.WS_BORDER | NativeMethods.WS_DLGFRAME);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE, style);

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _countdownTimer.Tick += OnCountdownTick;

        _effectTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _effectTimer.Tick += OnEffectTick;

        Activated += (_, e) =>
        {
            if (AppWindow.IsVisible && !_isCinema && e.WindowActivationState == WindowActivationState.Deactivated)
            {
                nint h = WindowNative.GetWindowHandle(this);
                NativeMethods.SetForegroundWindow(h);
            }
        };

        AppWindow.Hide();
    }

    public void ShowLock(CatLockSettings settings, bool isCinema, bool isCleaner)
    {
        _settings = settings;
        _isCinema = isCinema;
        _isCleaner = isCleaner;

        nint hwnd = WindowNative.GetWindowHandle(this);
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var bounds = display.OuterBounds;
        _effectWidth = Math.Max(800, bounds.Width);
        _effectHeight = Math.Max(600, bounds.Height);

        if (isCinema)
        {
            FullLockLayer.Visibility = Visibility.Collapsed;
            CinemaPillLayer.Visibility = Visibility.Visible;
            CinemaUnlockHintText.Text = settings.UnlockMethod == CatLockUnlockMethod.Sequence
                ? $"Type \"{(string.IsNullOrWhiteSpace(settings.UnlockSequence) ? "cat" : settings.UnlockSequence)}\" to unlock"
                : $"Press {settings.UnlockShortcut} to unlock";

            SetClickThrough(hwnd, true);

            uint dpi = NativeMethods.GetDpiForWindow(hwnd);
            double scale = dpi > 0 ? dpi / 96.0 : 1.0;
            int pillW = (int)(500 * scale);
            int pillH = (int)(68 * scale);
            int x = bounds.X + (bounds.Width - pillW) / 2;
            int y = bounds.Y + (int)(16 * scale);
            AppWindow.MoveAndResize(new RectInt32(x, y, pillW, pillH));
            AppWindow.Show(false);
        }
        else
        {
            CinemaPillLayer.Visibility = Visibility.Collapsed;
            FullLockLayer.Visibility = Visibility.Visible;
            SetClickThrough(hwnd, false);

            if (isCleaner)
            {
                LockTitleText.Text = "🧹 CLEANER MODE ACTIVE 🧹";
                LockSubtitleText.Text = "All keys are safely paused. Wipe down your keyboard now.";
            }
            else
            {
                LockTitleText.Text = "🐾 CAT MODE ACTIVE 🐾";
                LockSubtitleText.Text = "All keyboard inputs are currently paused to protect your work.";
            }

            BlockedCountText.Text = "Mashed keys blocked: 0";
            BubbleArena.Children.Clear();
            SetupUnlockHint(settings);
            ApplyTheme(settings.Theme);

            if (settings.SystemLock)
            {
                AppWindow.MoveAndResize(bounds);
            }
            else
            {
                int w = Math.Min(1024, bounds.Width - 80);
                int h = Math.Min(720, bounds.Height - 80);
                int x = bounds.X + (bounds.Width - w) / 2;
                int y = bounds.Y + (bounds.Height - h) / 2;
                AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
            }

            AppWindow.Show();
            NativeMethods.SetForegroundWindow(hwnd);
            Activate();
        }

        ResetAutoUnlockTimer();
    }

    public void HideLock()
    {
        _countdownTimer.Stop();
        _effectTimer.Stop();
        EffectCanvas.Children.Clear();
        BubbleArena.Children.Clear();
        _stars.Clear();
        _matrixDrops = null;
        _matrixChars = null;
        AppWindow.Hide();
    }

    public void OnBlockedKey(string keyName, int totalBlocked, int unlockProgress)
    {
        BlockedCountText.Text = $"Mashed keys blocked: {totalBlocked}";
        UpdateSequenceProgress(unlockProgress);
        SpawnBubble(keyName);
        ResetAutoUnlockTimer();
    }

    public void ResetAutoUnlockTimer()
    {
        _countdownTimer.Stop();
        if (_isCinema || _isCleaner || !_settings.TimeoutEnabled || _settings.AutoTimeoutSeconds <= 0)
        {
            CountdownContainer.Visibility = Visibility.Collapsed;
            return;
        }

        CountdownContainer.Visibility = Visibility.Visible;
        _countdownDurationSec = _settings.AutoTimeoutSeconds;
        _countdownStartMs = Environment.TickCount64;
        CountdownRing.Value = 100;
        CountdownText.Text = $"{_settings.AutoTimeoutSeconds}s";
        _countdownTimer.Start();
    }

    private void OnCountdownTick(object? sender, object e)
    {
        double elapsed = (Environment.TickCount64 - _countdownStartMs) / 1000.0;
        double remaining = Math.Max(0, _countdownDurationSec - elapsed);
        double pct = Math.Clamp((remaining / _countdownDurationSec) * 100.0, 0, 100);

        CountdownRing.Value = pct;
        CountdownText.Text = $"{Math.Ceiling(remaining)}s";

        if (remaining <= 0)
        {
            _countdownTimer.Stop();
            _onUnlock("Auto-Timeout Completed");
        }
    }

    private void SetupUnlockHint(CatLockSettings settings)
    {
        UnlockTilesPanel.Children.Clear();
        _sequenceTiles.Clear();

        if (settings.UnlockMethod == CatLockUnlockMethod.Sequence)
        {
            UnlockHintPrefix.Text = "Type word sequence:";
            string seq = string.IsNullOrWhiteSpace(settings.UnlockSequence) ? "cat" : settings.UnlockSequence.Trim();
            foreach (char c in seq)
            {
                var tile = new Border
                {
                    Width = 34,
                    Height = 38,
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock
                    {
                        Text = c.ToString(),
                        FontSize = 16,
                        FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                        Foreground = new SolidColorBrush(Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                _sequenceTiles.Add(tile);
                UnlockTilesPanel.Children.Add(tile);
            }
        }
        else
        {
            UnlockHintPrefix.Text = "Press combination:";
            var badge = new Border
            {
                Padding = new Thickness(14, 6, 14, 6),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(50, 56, 189, 248)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(140, 56, 189, 248)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = settings.UnlockShortcut,
                    FontSize = 15,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Colors.White)
                }
            };
            UnlockTilesPanel.Children.Add(badge);
        }
    }

    private void UpdateSequenceProgress(int progress)
    {
        for (int i = 0; i < _sequenceTiles.Count; i++)
        {
            bool active = i < progress;
            _sequenceTiles[i].Background = active
                ? new SolidColorBrush(Color.FromArgb(200, 34, 197, 94))
                : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            _sequenceTiles[i].BorderBrush = active
                ? new SolidColorBrush(Color.FromArgb(255, 74, 222, 128))
                : new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
        }
    }

    private void SpawnBubble(string keyName)
    {
        string label = keyName.Length > 8 ? keyName[..7] + ".." : keyName;
        var pill = new Border
        {
            Padding = new Thickness(10, 4, 10, 4),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(210, 239, 68, 68)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 252, 165, 165)),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Colors.White)
            }
        };

        double x = 20 + _rng.NextDouble() * 360;
        Canvas.SetLeft(pill, x);
        Canvas.SetTop(pill, 46);
        BubbleArena.Children.Add(pill);

        if (_activeTheme == CatLockTheme.Laser)
        {
            Canvas.SetLeft(LaserDot, (_effectWidth - 520) / 2.0 + x);
            Canvas.SetTop(LaserDot, _effectHeight * 0.62);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        int step = 0;
        timer.Tick += (_, _) =>
        {
            step++;
            Canvas.SetTop(pill, 46 - step * 1.4);
            pill.Opacity = Math.Max(0, 1.0 - step / 35.0);
            if (step >= 35)
            {
                timer.Stop();
                BubbleArena.Children.Remove(pill);
            }
        };
        timer.Start();
    }

    private void ApplyTheme(CatLockTheme theme)
    {
        _activeTheme = theme;
        _effectTimer.Stop();
        EffectCanvas.Children.Clear();
        _stars.Clear();
        LaserCanvas.Visibility = Visibility.Collapsed;
        GlowCirclePrimary.Visibility = Visibility.Visible;
        GlowCircleSecondary.Visibility = Visibility.Visible;

        switch (theme)
        {
            case CatLockTheme.Matrix:
                ThemeBackdrop.Background = new SolidColorBrush(Color.FromArgb(255, 2, 10, 4));
                GlowCirclePrimary.Visibility = Visibility.Collapsed;
                GlowCircleSecondary.Visibility = Visibility.Collapsed;
                InitMatrixRain();
                _effectTimer.Start();
                break;

            case CatLockTheme.Laser:
                ThemeBackdrop.Background = new SolidColorBrush(Color.FromArgb(255, 15, 23, 42));
                LaserCanvas.Visibility = Visibility.Visible;
                Canvas.SetLeft(LaserDot, _effectWidth / 2.0);
                Canvas.SetTop(LaserDot, _effectHeight / 2.0);
                break;

            case CatLockTheme.Cyberpunk:
                ThemeBackdrop.Background = new SolidColorBrush(Color.FromArgb(255, 6, 2, 12));
                _gridOffset = 0;
                _effectTimer.Start();
                break;

            case CatLockTheme.Space:
                ThemeBackdrop.Background = new SolidColorBrush(Color.FromArgb(255, 1, 1, 5));
                GlowCirclePrimary.Visibility = Visibility.Collapsed;
                GlowCircleSecondary.Visibility = Visibility.Collapsed;
                InitStarfield();
                _effectTimer.Start();
                break;

            case CatLockTheme.Lofi:
                ThemeBackdrop.Background = new SolidColorBrush(Color.FromArgb(255, 31, 21, 18));
                GlowCirclePrimary.Fill = new SolidColorBrush(Color.FromArgb(45, 245, 158, 11));
                GlowCircleSecondary.Fill = new SolidColorBrush(Color.FromArgb(40, 217, 119, 6));
                break;

            default: // Synthwave
                ThemeBackdrop.Background = new SolidColorBrush(Color.FromArgb(255, 18, 8, 36));
                GlowCirclePrimary.Fill = new SolidColorBrush(Color.FromArgb(40, 236, 72, 153));
                GlowCircleSecondary.Fill = new SolidColorBrush(Color.FromArgb(36, 6, 182, 212));
                break;
        }
    }

    private void InitMatrixRain()
    {
        int cols = Math.Max(20, _effectWidth / 28);
        _matrixDrops = new double[cols];
        _matrixChars = new TextBlock[cols];
        const string glyphs = "ｱｶｻﾀﾅﾊﾏﾔﾗﾜ0123456789CAT";

        for (int i = 0; i < cols; i++)
        {
            _matrixDrops[i] = _rng.Next(-30, 0);
            var tb = new TextBlock
            {
                Text = glyphs[_rng.Next(glyphs.Length)].ToString(),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 18,
                Foreground = new SolidColorBrush(Color.FromArgb(190, 34, 197, 94))
            };
            Canvas.SetLeft(tb, i * 28);
            Canvas.SetTop(tb, _matrixDrops[i] * 22);
            _matrixChars[i] = tb;
            EffectCanvas.Children.Add(tb);
        }
    }

    private void InitStarfield()
    {
        for (int i = 0; i < 90; i++)
        {
            double size = _rng.NextDouble() * 3.0 + 1.0;
            var dot = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(Colors.White),
                Opacity = 0.4 + _rng.NextDouble() * 0.6
            };
            Canvas.SetLeft(dot, _rng.NextDouble() * _effectWidth);
            Canvas.SetTop(dot, _rng.NextDouble() * _effectHeight);
            _stars.Add((dot, _rng.NextDouble() * 4.5 + 1.2));
            EffectCanvas.Children.Add(dot);
        }
    }

    private void OnEffectTick(object? sender, object e)
    {
        if (_activeTheme == CatLockTheme.Matrix && _matrixDrops is not null && _matrixChars is not null)
        {
            const string glyphs = "ｱｶｻﾀﾅﾊﾏﾔﾗﾜ0123456789CAT";
            for (int i = 0; i < _matrixDrops.Length; i++)
            {
                _matrixDrops[i] += 0.85;
                double y = _matrixDrops[i] * 22;
                if (y > _effectHeight && _rng.NextDouble() > 0.92)
                {
                    _matrixDrops[i] = -2;
                }
                _matrixChars[i].Text = glyphs[_rng.Next(glyphs.Length)].ToString();
                Canvas.SetTop(_matrixChars[i], y);
            }
        }
        else if (_activeTheme == CatLockTheme.Space)
        {
            foreach (var (dot, speed) in _stars)
            {
                double y = Canvas.GetTop(dot) + speed;
                if (y > _effectHeight)
                {
                    y = 0;
                    Canvas.SetLeft(dot, _rng.NextDouble() * _effectWidth);
                }
                Canvas.SetTop(dot, y);
            }
        }
        else if (_activeTheme == CatLockTheme.Cyberpunk)
        {
            EffectCanvas.Children.Clear();
            double horizonY = _effectHeight * 0.5;

            var horizon = new Line
            {
                X1 = 0, Y1 = horizonY,
                X2 = _effectWidth, Y2 = horizonY,
                Stroke = new SolidColorBrush(Color.FromArgb(220, 255, 0, 127)),
                StrokeThickness = 2.5
            };
            EffectCanvas.Children.Add(horizon);

            var vBrush = new SolidColorBrush(Color.FromArgb(90, 6, 182, 212));
            for (int i = 0; i <= 18; i++)
            {
                double targetX = (_effectWidth / 18.0) * i;
                EffectCanvas.Children.Add(new Line
                {
                    X1 = _effectWidth / 2.0, Y1 = horizonY,
                    X2 = targetX, Y2 = _effectHeight,
                    Stroke = vBrush,
                    StrokeThickness = 1.2
                });
            }

            _gridOffset = (_gridOffset + 1.8) % 45;
            var hBrush = new SolidColorBrush(Color.FromArgb(130, 255, 0, 127));
            for (double y = horizonY; y < _effectHeight; y += 45)
            {
                double progress = (y + _gridOffset - horizonY) / (_effectHeight - horizonY);
                double projY = horizonY + (_effectHeight - horizonY) * progress * progress;
                EffectCanvas.Children.Add(new Line
                {
                    X1 = 0, Y1 = projY,
                    X2 = _effectWidth, Y2 = projY,
                    Stroke = hBrush,
                    StrokeThickness = 1.2
                });
            }
        }
    }

    private void ManualUnlock_Click(object sender, RoutedEventArgs e)
    {
        _onUnlock("Manual Unlock Button");
    }

    private static void SetClickThrough(nint hwnd, bool clickThrough)
    {
        nint exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        if (clickThrough)
        {
            exStyle |= (nint)(NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        }
        else
        {
            exStyle &= ~(nint)(NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE);
        }
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
    }
}
