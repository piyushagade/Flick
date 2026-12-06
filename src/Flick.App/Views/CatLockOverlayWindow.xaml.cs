using Flick.App.Services;
using Flick.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace Flick.App.Views;

public sealed partial class CatLockOverlayWindow : Window
{
    private readonly record struct ThemePalette(
        Color Backdrop,
        Color CardBackground,
        Color CardBorder,
        double CardBorderThickness,
        Color TitleColor,
        Color SubtitleColor,
        Color AvatarBorder,
        Color ZzzColor,
        Color TileInactiveBg,
        Color TileInactiveBorder,
        Color TileInactiveText,
        Color TileActiveBg,
        Color TileActiveBorder,
        Color TileActiveText,
        Color RingTrack,
        Color RingFill,
        Color TimerText,
        Color BubbleBg,
        Color BubbleBorder,
        Color BubbleText,
        Color CounterLabel,
        Color CounterNumber,
        Color UnlockBtnBg,
        Color UnlockBtnBorder,
        Color UnlockBtnText,
        bool UseMonospace);

    private static readonly Color[] NyanColors =
    [
        Color.FromArgb(225, 255, 0, 85),
        Color.FromArgb(225, 245, 158, 11),
        Color.FromArgb(225, 16, 185, 129),
        Color.FromArgb(225, 6, 182, 212),
        Color.FromArgb(225, 139, 92, 246)
    ];

    private readonly Action<string> _onUnlock;
    private readonly Random _rng = new();
    private readonly DispatcherTimer _countdownTimer;
    private readonly DispatcherTimer _effectTimer;
    private readonly DispatcherTimer _cinemaHideTimer;
    private readonly List<Border> _sequenceTiles = [];

    private CatLockSettings _settings = new();
    private ThemePalette _palette;
    private bool _isCinema;
    private bool _isCleaner;
    private long _countdownStartMs;
    private double _countdownDurationSec = 10;
    private int _nyanColorIndex;
    private double _animTick;

    // Animated theme state
    private CatLockTheme _activeTheme = CatLockTheme.Synthwave;
    private double[]? _matrixDrops;
    private TextBlock[]? _matrixChars;
    private double _gridOffset;
    private readonly List<Line> _cyberHorizontalLines = [];
    private readonly List<(Ellipse Dot, double Speed)> _stars = [];
    private double _laserX = 960;
    private double _laserY = 540;
    private double _laserTargetX = 960;
    private double _laserTargetY = 540;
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

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _countdownTimer.Tick += OnCountdownTick;

        _effectTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _effectTimer.Tick += OnEffectTick;

        _cinemaHideTimer = new DispatcherTimer();
        _cinemaHideTimer.Tick += (_, _) =>
        {
            _cinemaHideTimer.Stop();
            if (_isCinema)
            {
                AppWindow.Hide();
            }
        };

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
        _animTick = 0;

        nint hwnd = WindowNative.GetWindowHandle(this);
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var bounds = display.OuterBounds;
        _effectWidth = Math.Max(800, bounds.Width);
        _effectHeight = Math.Max(600, bounds.Height);

        if (isCinema)
        {
            _effectTimer.Stop();
            FullLockLayer.Visibility = Visibility.Collapsed;
            CinemaPillLayer.Visibility = Visibility.Visible;
            CinemaPillLayer.RequestedTheme = ElementTheme.Dark;
            CinemaUnlockHintText.Text = settings.UnlockMethod == CatLockUnlockMethod.Sequence
                ? $"Type \"{(string.IsNullOrWhiteSpace(settings.UnlockSequence) ? "cat" : settings.UnlockSequence)}\" to unlock"
                : $"Press {settings.UnlockShortcut} to unlock";
            CinemaBlockedText.Text = "Protected";

            SetClickThrough(hwnd, true);
            uint corner = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(uint));

            uint dpi = NativeMethods.GetDpiForWindow(hwnd);
            double scale = dpi > 0 ? dpi / 96.0 : 1.0;
            int pillW = (int)(380 * scale);
            int pillH = (int)(58 * scale);
            int x = bounds.X + (bounds.Width - pillW) / 2;
            int y = bounds.Y + (int)(16 * scale);
            AppWindow.MoveAndResize(new RectInt32(x, y, pillW, pillH));
            AppWindow.Show(false);
            RestartCinemaHideTimer();
        }
        else
        {
            CinemaPillLayer.Visibility = Visibility.Collapsed;
            FullLockLayer.Visibility = Visibility.Visible;
            SetClickThrough(hwnd, false);
            uint corner = settings.SystemLock ? 1u : NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(uint));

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

            BlockedCountNumber.Text = "0";
            BubbleArena.Children.Clear();
            ApplyTheme(settings.Theme);
            SetupUnlockHint(settings);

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
        _cinemaHideTimer.Stop();
        EffectCanvas.Children.Clear();
        BubbleArena.Children.Clear();
        _cyberHorizontalLines.Clear();
        _stars.Clear();
        _matrixDrops = null;
        _matrixChars = null;
        AppWindow.Hide();
    }

    public void OnBlockedKey(string keyName, int totalBlocked, int unlockProgress)
    {
        if (_isCinema)
        {
            CinemaBlockedText.Text = $"{totalBlocked} blocked";
            if (!AppWindow.IsVisible)
            {
                AppWindow.Show(false);
            }
            RestartCinemaHideTimer();
            return;
        }

        BlockedCountNumber.Text = totalBlocked.ToString();
        UpdateSequenceProgress(unlockProgress);
        SpawnBubble(keyName);
        ResetAutoUnlockTimer();
    }

    private void RestartCinemaHideTimer()
    {
        _cinemaHideTimer.Stop();
        if (_isCinema && _settings.CinemaPillHideDelaySeconds > 0)
        {
            _cinemaHideTimer.Interval = TimeSpan.FromSeconds(_settings.CinemaPillHideDelaySeconds);
            _cinemaHideTimer.Start();
        }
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
        UpdateCountdownArc(1.0);
        CountdownText.Text = $"{_settings.AutoTimeoutSeconds}s";
        _countdownTimer.Start();
    }

    private void OnCountdownTick(object? sender, object e)
    {
        double elapsed = (Environment.TickCount64 - _countdownStartMs) / 1000.0;
        double remaining = Math.Max(0, _countdownDurationSec - elapsed);
        double ratio = Math.Clamp(remaining / _countdownDurationSec, 0, 1.0);

        UpdateCountdownArc(ratio);
        CountdownText.Text = $"{Math.Ceiling(remaining)}s";

        if (remaining <= 0)
        {
            _countdownTimer.Stop();
            _onUnlock("Auto-Timeout Completed");
        }
    }

    private void UpdateCountdownArc(double ratio)
    {
        // Draw circular arc centered at (32, 32) with radius 28 inside 64x64 Path
        const double cx = 32;
        const double cy = 32;
        const double r = 28;

        if (ratio <= 0.005)
        {
            CountdownArc.Data = null;
            return;
        }

        double clamped = Math.Min(ratio, 0.9999);
        double angleRad = clamped * 2.0 * Math.PI - Math.PI / 2.0;
        double startX = cx;
        double startY = cy - r;
        double endX = cx + r * Math.Cos(angleRad);
        double endY = cy + r * Math.Sin(angleRad);

        var figure = new PathFigure
        {
            StartPoint = new Point(startX, startY),
            IsClosed = false
        };
        figure.Segments.Add(new ArcSegment
        {
            Point = new Point(endX, endY),
            Size = new Size(r, r),
            IsLargeArc = clamped > 0.5,
            SweepDirection = SweepDirection.Clockwise
        });

        var geo = new PathGeometry();
        geo.Figures.Add(figure);
        CountdownArc.Data = geo;

        if (_activeTheme is CatLockTheme.Synthwave or CatLockTheme.Laser && ratio < 0.25)
        {
            CountdownArc.Stroke = new SolidColorBrush(Color.FromArgb(255, 244, 63, 94));
        }
        else
        {
            CountdownArc.Stroke = new SolidColorBrush(_palette.RingFill);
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
                    Width = 36,
                    Height = 40,
                    CornerRadius = new CornerRadius(9),
                    Background = new SolidColorBrush(_palette.TileInactiveBg),
                    BorderBrush = new SolidColorBrush(_palette.TileInactiveBorder),
                    BorderThickness = new Thickness(1.5),
                    Child = new TextBlock
                    {
                        Text = c.ToString(),
                        FontSize = 16,
                        FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                        Foreground = new SolidColorBrush(_palette.TileInactiveText),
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
                Padding = new Thickness(16, 7, 16, 7),
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(_palette.TileActiveBg),
                BorderBrush = new SolidColorBrush(_palette.TileActiveBorder),
                BorderThickness = new Thickness(1.5),
                Child = new TextBlock
                {
                    Text = settings.UnlockShortcut,
                    FontSize = 15,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(_palette.TileActiveText)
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
            _sequenceTiles[i].Background = new SolidColorBrush(active ? _palette.TileActiveBg : _palette.TileInactiveBg);
            _sequenceTiles[i].BorderBrush = new SolidColorBrush(active ? _palette.TileActiveBorder : _palette.TileInactiveBorder);
            if (_sequenceTiles[i].Child is TextBlock tb)
            {
                tb.Foreground = new SolidColorBrush(active ? _palette.TileActiveText : _palette.TileInactiveText);
            }
        }
    }

    private void SpawnBubble(string keyName)
    {
        string label = keyName.Length > 8 ? keyName[..7] + ".." : keyName;

        Color bg = _palette.BubbleBg;
        Color border = _palette.BubbleBorder;
        if (_activeTheme == CatLockTheme.Space)
        {
            bg = NyanColors[_nyanColorIndex % NyanColors.Length];
            border = Color.FromArgb(180, 255, 255, 255);
            _nyanColorIndex++;
        }

        var pill = new Border
        {
            Padding = new Thickness(11, 4, 11, 4),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(bg),
            BorderBrush = new SolidColorBrush(border),
            BorderThickness = new Thickness(1.2),
            Child = new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(_palette.BubbleText)
            }
        };

        double x = 20 + _rng.NextDouble() * 370;
        Canvas.SetLeft(pill, x);
        Canvas.SetTop(pill, 48);
        BubbleArena.Children.Add(pill);

        if (_activeTheme == CatLockTheme.Laser)
        {
            _laserTargetX = (_effectWidth - 450) / 2.0 + x + 14;
            _laserTargetY = _effectHeight * 0.62 + _rng.Next(-35, 35);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(24) };
        int step = 0;
        timer.Tick += (_, _) =>
        {
            step++;
            Canvas.SetTop(pill, 48 - step * 1.4);
            pill.Opacity = Math.Max(0, 1.0 - step / 36.0);
            if (step >= 36)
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
        _cyberHorizontalLines.Clear();
        _stars.Clear();
        LaserCanvas.Visibility = Visibility.Collapsed;
        GlowCirclePrimary.Visibility = Visibility.Visible;
        GlowCircleSecondary.Visibility = Visibility.Visible;

        _palette = GetPalette(theme);

        ThemeBackdrop.Background = new SolidColorBrush(_palette.Backdrop);
        LockCard.Background = new SolidColorBrush(_palette.CardBackground);
        LockCard.BorderBrush = new SolidColorBrush(_palette.CardBorder);
        LockCard.BorderThickness = new Thickness(_palette.CardBorderThickness);

        LockTitleText.Foreground = new SolidColorBrush(_palette.TitleColor);
        LockSubtitleText.Foreground = new SolidColorBrush(_palette.SubtitleColor);
        UnlockHintPrefix.Foreground = new SolidColorBrush(_palette.SubtitleColor);
        CatAvatarFrame.BorderBrush = new SolidColorBrush(_palette.AvatarBorder);

        var zzzBrush = new SolidColorBrush(_palette.ZzzColor);
        Zzz1.Foreground = zzzBrush;
        Zzz2.Foreground = zzzBrush;
        Zzz3.Foreground = zzzBrush;

        CountdownTrack.Stroke = new SolidColorBrush(_palette.RingTrack);
        CountdownArc.Stroke = new SolidColorBrush(_palette.RingFill);
        CountdownText.Foreground = new SolidColorBrush(_palette.TimerText);

        BlockedCountLabel.Foreground = new SolidColorBrush(_palette.CounterLabel);
        BlockedCountNumber.Foreground = new SolidColorBrush(_palette.CounterNumber);

        ManualUnlockButton.Background = new SolidColorBrush(_palette.UnlockBtnBg);
        ManualUnlockButton.BorderBrush = new SolidColorBrush(_palette.UnlockBtnBorder);
        ManualUnlockButton.Foreground = new SolidColorBrush(_palette.UnlockBtnText);

        var font = new FontFamily(_palette.UseMonospace ? "Consolas" : "Segoe UI Variable Text");
        LockTitleText.FontFamily = font;
        LockSubtitleText.FontFamily = font;
        CountdownText.FontFamily = font;
        BlockedCountLabel.FontFamily = font;
        BlockedCountNumber.FontFamily = font;

        switch (theme)
        {
            case CatLockTheme.Matrix:
                GlowCirclePrimary.Visibility = Visibility.Collapsed;
                GlowCircleSecondary.Visibility = Visibility.Collapsed;
                InitMatrixRain();
                break;

            case CatLockTheme.Laser:
                GlowCirclePrimary.Fill = new SolidColorBrush(Color.FromArgb(24, 6, 182, 212));
                GlowCircleSecondary.Fill = new SolidColorBrush(Color.FromArgb(24, 239, 68, 68));
                LaserCanvas.Visibility = Visibility.Visible;
                _laserX = _effectWidth / 2.0;
                _laserY = _effectHeight * 0.3;
                _laserTargetX = _laserX;
                _laserTargetY = _laserY;
                PositionLaserDot();
                break;

            case CatLockTheme.Cyberpunk:
                GlowCirclePrimary.Fill = new SolidColorBrush(Color.FromArgb(30, 255, 0, 127));
                GlowCircleSecondary.Fill = new SolidColorBrush(Color.FromArgb(28, 6, 182, 212));
                InitCyberpunkGrid();
                break;

            case CatLockTheme.Space:
                GlowCirclePrimary.Visibility = Visibility.Collapsed;
                GlowCircleSecondary.Visibility = Visibility.Collapsed;
                InitStarfield();
                break;

            case CatLockTheme.Lofi:
                GlowCirclePrimary.Fill = new SolidColorBrush(Color.FromArgb(35, 245, 158, 11));
                GlowCircleSecondary.Fill = new SolidColorBrush(Color.FromArgb(30, 217, 119, 6));
                break;

            default: // Synthwave
                GlowCirclePrimary.Fill = new SolidColorBrush(Color.FromArgb(46, 236, 72, 153));
                GlowCircleSecondary.Fill = new SolidColorBrush(Color.FromArgb(40, 6, 182, 212));
                break;
        }

        // Always run effect timer for floating Zzz and theme animations
        _effectTimer.Start();
    }

    private static ThemePalette GetPalette(CatLockTheme theme) => theme switch
    {
        CatLockTheme.Matrix => new(
            Backdrop: Color.FromArgb(255, 0, 4, 1),
            CardBackground: Color.FromArgb(225, 0, 8, 2),
            CardBorder: Color.FromArgb(255, 0, 255, 65),
            CardBorderThickness: 1.5,
            TitleColor: Color.FromArgb(255, 0, 255, 65),
            SubtitleColor: Color.FromArgb(255, 34, 197, 94),
            AvatarBorder: Color.FromArgb(255, 0, 255, 65),
            ZzzColor: Color.FromArgb(255, 0, 255, 65),
            TileInactiveBg: Color.FromArgb(25, 0, 255, 65),
            TileInactiveBorder: Color.FromArgb(120, 0, 140, 35),
            TileInactiveText: Color.FromArgb(255, 34, 197, 94),
            TileActiveBg: Color.FromArgb(65, 0, 255, 65),
            TileActiveBorder: Color.FromArgb(255, 0, 255, 65),
            TileActiveText: Color.FromArgb(255, 180, 255, 195),
            RingTrack: Color.FromArgb(45, 0, 255, 65),
            RingFill: Color.FromArgb(255, 0, 255, 65),
            TimerText: Color.FromArgb(255, 0, 255, 65),
            BubbleBg: Color.FromArgb(45, 0, 255, 65),
            BubbleBorder: Color.FromArgb(255, 0, 255, 65),
            BubbleText: Color.FromArgb(255, 180, 255, 195),
            CounterLabel: Color.FromArgb(255, 22, 163, 74),
            CounterNumber: Color.FromArgb(255, 0, 255, 65),
            UnlockBtnBg: Color.FromArgb(30, 0, 255, 65),
            UnlockBtnBorder: Color.FromArgb(160, 0, 255, 65),
            UnlockBtnText: Color.FromArgb(255, 0, 255, 65),
            UseMonospace: true),

        CatLockTheme.Laser => new(
            Backdrop: Color.FromArgb(255, 8, 10, 16),
            CardBackground: Color.FromArgb(218, 15, 23, 42),
            CardBorder: Color.FromArgb(200, 6, 182, 212),
            CardBorderThickness: 1.5,
            TitleColor: Color.FromArgb(255, 224, 242, 254),
            SubtitleColor: Color.FromArgb(255, 148, 163, 184),
            AvatarBorder: Color.FromArgb(255, 6, 182, 212),
            ZzzColor: Color.FromArgb(255, 56, 189, 248),
            TileInactiveBg: Color.FromArgb(30, 255, 255, 255),
            TileInactiveBorder: Color.FromArgb(70, 255, 255, 255),
            TileInactiveText: Color.FromArgb(255, 203, 213, 225),
            TileActiveBg: Color.FromArgb(80, 6, 182, 212),
            TileActiveBorder: Color.FromArgb(255, 34, 211, 238),
            TileActiveText: Colors.White,
            RingTrack: Color.FromArgb(45, 6, 182, 212),
            RingFill: Color.FromArgb(255, 6, 182, 212),
            TimerText: Color.FromArgb(255, 56, 189, 248),
            BubbleBg: Color.FromArgb(210, 239, 68, 68),
            BubbleBorder: Color.FromArgb(255, 252, 165, 165),
            BubbleText: Colors.White,
            CounterLabel: Color.FromArgb(255, 148, 163, 184),
            CounterNumber: Color.FromArgb(255, 56, 189, 248),
            UnlockBtnBg: Color.FromArgb(30, 255, 255, 255),
            UnlockBtnBorder: Color.FromArgb(80, 6, 182, 212),
            UnlockBtnText: Colors.White,
            UseMonospace: false),

        CatLockTheme.Cyberpunk => new(
            Backdrop: Color.FromArgb(255, 6, 2, 12),
            CardBackground: Color.FromArgb(215, 18, 9, 32),
            CardBorder: Color.FromArgb(255, 255, 0, 127),
            CardBorderThickness: 2.0,
            TitleColor: Color.FromArgb(255, 255, 0, 127),
            SubtitleColor: Color.FromArgb(255, 6, 182, 212),
            AvatarBorder: Color.FromArgb(255, 255, 0, 127),
            ZzzColor: Color.FromArgb(255, 255, 0, 127),
            TileInactiveBg: Color.FromArgb(28, 255, 0, 127),
            TileInactiveBorder: Color.FromArgb(90, 255, 0, 127),
            TileInactiveText: Color.FromArgb(255, 244, 114, 182),
            TileActiveBg: Color.FromArgb(75, 6, 182, 212),
            TileActiveBorder: Color.FromArgb(255, 6, 182, 212),
            TileActiveText: Color.FromArgb(255, 165, 243, 252),
            RingTrack: Color.FromArgb(45, 255, 0, 127),
            RingFill: Color.FromArgb(255, 255, 0, 127),
            TimerText: Color.FromArgb(255, 255, 0, 127),
            BubbleBg: Color.FromArgb(55, 255, 0, 127),
            BubbleBorder: Color.FromArgb(255, 255, 0, 127),
            BubbleText: Colors.White,
            CounterLabel: Color.FromArgb(255, 148, 163, 184),
            CounterNumber: Color.FromArgb(255, 255, 0, 127),
            UnlockBtnBg: Color.FromArgb(35, 255, 0, 127),
            UnlockBtnBorder: Color.FromArgb(180, 255, 0, 127),
            UnlockBtnText: Colors.White,
            UseMonospace: true),

        CatLockTheme.Space => new(
            Backdrop: Color.FromArgb(255, 1, 1, 5),
            CardBackground: Color.FromArgb(204, 8, 8, 20),
            CardBorder: Color.FromArgb(90, 255, 255, 255),
            CardBorderThickness: 1.2,
            TitleColor: Colors.White,
            SubtitleColor: Color.FromArgb(255, 148, 163, 184),
            AvatarBorder: Colors.White,
            ZzzColor: Colors.White,
            TileInactiveBg: Color.FromArgb(20, 255, 255, 255),
            TileInactiveBorder: Color.FromArgb(55, 255, 255, 255),
            TileInactiveText: Color.FromArgb(255, 148, 163, 184),
            TileActiveBg: Color.FromArgb(65, 255, 255, 255),
            TileActiveBorder: Colors.White,
            TileActiveText: Colors.White,
            RingTrack: Color.FromArgb(40, 255, 255, 255),
            RingFill: Colors.White,
            TimerText: Colors.White,
            BubbleBg: Color.FromArgb(215, 139, 92, 246),
            BubbleBorder: Colors.White,
            BubbleText: Colors.White,
            CounterLabel: Color.FromArgb(255, 148, 163, 184),
            CounterNumber: Colors.White,
            UnlockBtnBg: Color.FromArgb(28, 255, 255, 255),
            UnlockBtnBorder: Color.FromArgb(90, 255, 255, 255),
            UnlockBtnText: Colors.White,
            UseMonospace: false),

        CatLockTheme.Lofi => new(
            Backdrop: Color.FromArgb(255, 30, 23, 21),
            CardBackground: Color.FromArgb(250, 242, 235, 217),
            CardBorder: Color.FromArgb(255, 140, 127, 110),
            CardBorderThickness: 1.5,
            TitleColor: Color.FromArgb(255, 89, 68, 51),
            SubtitleColor: Color.FromArgb(255, 122, 98, 77),
            AvatarBorder: Color.FromArgb(255, 140, 127, 110),
            ZzzColor: Color.FromArgb(255, 122, 98, 77),
            TileInactiveBg: Color.FromArgb(255, 230, 223, 205),
            TileInactiveBorder: Color.FromArgb(255, 194, 185, 167),
            TileInactiveText: Color.FromArgb(255, 122, 98, 77),
            TileActiveBg: Color.FromArgb(255, 209, 199, 173),
            TileActiveBorder: Color.FromArgb(255, 89, 68, 51),
            TileActiveText: Color.FromArgb(255, 89, 68, 51),
            RingTrack: Color.FromArgb(30, 89, 68, 51),
            RingFill: Color.FromArgb(255, 89, 68, 51),
            TimerText: Color.FromArgb(255, 89, 68, 51),
            BubbleBg: Color.FromArgb(255, 223, 214, 191),
            BubbleBorder: Color.FromArgb(255, 166, 154, 131),
            BubbleText: Color.FromArgb(255, 89, 68, 51),
            CounterLabel: Color.FromArgb(255, 140, 127, 110),
            CounterNumber: Color.FromArgb(255, 89, 68, 51),
            UnlockBtnBg: Color.FromArgb(255, 230, 223, 205),
            UnlockBtnBorder: Color.FromArgb(255, 166, 154, 131),
            UnlockBtnText: Color.FromArgb(255, 89, 68, 51),
            UseMonospace: false),

        _ => new( // Synthwave
            Backdrop: Color.FromArgb(255, 18, 8, 36),
            CardBackground: Color.FromArgb(218, 22, 16, 42),
            CardBorder: Color.FromArgb(140, 236, 72, 153),
            CardBorderThickness: 1.5,
            TitleColor: Colors.White,
            SubtitleColor: Color.FromArgb(255, 203, 213, 225),
            AvatarBorder: Color.FromArgb(200, 6, 182, 212),
            ZzzColor: Color.FromArgb(255, 196, 181, 253),
            TileInactiveBg: Color.FromArgb(32, 255, 255, 255),
            TileInactiveBorder: Color.FromArgb(75, 255, 255, 255),
            TileInactiveText: Colors.White,
            TileActiveBg: Color.FromArgb(180, 34, 197, 94),
            TileActiveBorder: Color.FromArgb(255, 74, 222, 128),
            TileActiveText: Colors.White,
            RingTrack: Color.FromArgb(40, 255, 255, 255),
            RingFill: Color.FromArgb(255, 56, 189, 248),
            TimerText: Colors.White,
            BubbleBg: Color.FromArgb(210, 236, 72, 153),
            BubbleBorder: Color.FromArgb(255, 249, 168, 212),
            BubbleText: Colors.White,
            CounterLabel: Color.FromArgb(255, 148, 163, 184),
            CounterNumber: Color.FromArgb(255, 244, 114, 182),
            UnlockBtnBg: Color.FromArgb(35, 255, 255, 255),
            UnlockBtnBorder: Color.FromArgb(90, 236, 72, 153),
            UnlockBtnText: Colors.White,
            UseMonospace: false)
    };

    private void InitMatrixRain()
    {
        int cols = Math.Max(24, _effectWidth / 24);
        _matrixDrops = new double[cols];
        _matrixChars = new TextBlock[cols];
        const string glyphs = "ｱｶｻﾀﾅﾊﾏﾔﾗﾜ0123456789CAT";

        for (int i = 0; i < cols; i++)
        {
            _matrixDrops[i] = _rng.Next(-35, 0);
            var tb = new TextBlock
            {
                Text = glyphs[_rng.Next(glyphs.Length)].ToString(),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 16,
                Foreground = new SolidColorBrush(Color.FromArgb((byte)_rng.Next(90, 235), 0, 255, 65))
            };
            Canvas.SetLeft(tb, i * 24);
            Canvas.SetTop(tb, _matrixDrops[i] * 20);
            _matrixChars[i] = tb;
            EffectCanvas.Children.Add(tb);
        }
    }

    private void InitCyberpunkGrid()
    {
        double horizonY = _effectHeight * 0.5;
        EffectCanvas.Children.Add(new Line
        {
            X1 = 0, Y1 = horizonY,
            X2 = _effectWidth, Y2 = horizonY,
            Stroke = new SolidColorBrush(Color.FromArgb(230, 255, 0, 127)),
            StrokeThickness = 2.5
        });

        var vBrush = new SolidColorBrush(Color.FromArgb(95, 6, 182, 212));
        for (int i = 0; i <= 20; i++)
        {
            double targetX = (_effectWidth / 20.0) * i;
            EffectCanvas.Children.Add(new Line
            {
                X1 = _effectWidth / 2.0, Y1 = horizonY,
                X2 = targetX, Y2 = _effectHeight,
                Stroke = vBrush,
                StrokeThickness = 1.2
            });
        }

        _gridOffset = 0;
        var hBrush = new SolidColorBrush(Color.FromArgb(135, 255, 0, 127));
        for (double y = horizonY; y < _effectHeight; y += 45)
        {
            var line = new Line
            {
                X1 = 0, Y1 = y,
                X2 = _effectWidth, Y2 = y,
                Stroke = hBrush,
                StrokeThickness = 1.2
            };
            _cyberHorizontalLines.Add(line);
            EffectCanvas.Children.Add(line);
        }
    }

    private void InitStarfield()
    {
        for (int i = 0; i < 110; i++)
        {
            double size = _rng.NextDouble() * 2.8 + 0.8;
            var dot = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(Colors.White),
                Opacity = 0.35 + _rng.NextDouble() * 0.65
            };
            Canvas.SetLeft(dot, _rng.NextDouble() * _effectWidth);
            Canvas.SetTop(dot, _rng.NextDouble() * _effectHeight);
            _stars.Add((dot, _rng.NextDouble() * 4.0 + 1.0));
            EffectCanvas.Children.Add(dot);
        }
    }

    private void PositionLaserDot()
    {
        Canvas.SetLeft(LaserDot, _laserX - 8);
        Canvas.SetTop(LaserDot, _laserY - 8);
        Canvas.SetLeft(LaserHalo, _laserX - 22);
        Canvas.SetTop(LaserHalo, _laserY - 22);
    }

    private void OnEffectTick(object? sender, object e)
    {
        // Gentle floating Zzz animation
        _animTick += 0.12;
        Zzz1.Opacity = 0.45 + 0.55 * Math.Abs(Math.Sin(_animTick));
        Zzz2.Opacity = 0.45 + 0.55 * Math.Abs(Math.Sin(_animTick - 0.7));
        Zzz3.Opacity = 0.45 + 0.55 * Math.Abs(Math.Sin(_animTick - 1.4));

        if (_activeTheme == CatLockTheme.Matrix && _matrixDrops is not null && _matrixChars is not null)
        {
            const string glyphs = "ｱｶｻﾀﾅﾊﾏﾔﾗﾜ0123456789CAT";
            for (int i = 0; i < _matrixDrops.Length; i++)
            {
                _matrixDrops[i] += 0.85;
                double y = _matrixDrops[i] * 20;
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
        else if (_activeTheme == CatLockTheme.Laser)
        {
            _laserX += (_laserTargetX - _laserX) * 0.18;
            _laserY += (_laserTargetY - _laserY) * 0.18;
            PositionLaserDot();
        }
        else if (_activeTheme == CatLockTheme.Cyberpunk && _cyberHorizontalLines.Count > 0)
        {
            double horizonY = _effectHeight * 0.5;
            _gridOffset = (_gridOffset + 1.6) % 45;
            for (int i = 0; i < _cyberHorizontalLines.Count; i++)
            {
                double y = horizonY + i * 45 + _gridOffset;
                double progress = Math.Clamp((y - horizonY) / (_effectHeight - horizonY), 0, 1);
                double projY = horizonY + (_effectHeight - horizonY) * progress * progress;
                _cyberHorizontalLines[i].Y1 = projY;
                _cyberHorizontalLines[i].Y2 = projY;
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
