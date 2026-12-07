using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using Flick.App.Services;
using Flick.Core.Actions;
using Flick.Core.History;
using Flick.Core.Models;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using WinRT;
using WinRT.Interop;

namespace Flick.App.Views;

/// <summary>
/// Fullscreen Windows 11 Task View-inspired Task Switcher overlay with centered live-preview cards,
/// floating search/filter pill, quick window actions, pinning, grouping, and Recently Closed dock.
/// </summary>
public sealed partial class TaskSwitcherWindow : Window
{
    private const double CardWidthDip = 296;
    private const double CardPreviewHeightDip = 172;
    private const double ListWidthDip = 680;

    private static readonly SolidColorBrush AppIconBrush = new(Color.FromArgb(255, 96, 205, 255));
    private static readonly SolidColorBrush FolderIconBrush = new(Color.FromArgb(255, 245, 158, 11));
    private static readonly SolidColorBrush TopmostBrush = new(Color.FromArgb(255, 245, 158, 11));
    private static readonly SolidColorBrush PinnedBrush = new(Color.FromArgb(255, 96, 205, 255));
    private static readonly SolidColorBrush Win11FocusBorderBrush = new(Color.FromArgb(255, 96, 205, 255));
    private static readonly SolidColorBrush CardUnselectedBorderBrush = new(Color.FromArgb(0, 0, 0, 0));
    private static readonly SolidColorBrush DockTileBorderBrush = new(Color.FromArgb(32, 255, 255, 255));
    private static readonly SolidColorBrush CardHeaderBgBrush = new(Color.FromArgb(228, 30, 32, 40));
    private static readonly SolidColorBrush CardPreviewBgBrush = new(Color.FromArgb(200, 18, 20, 26));
    private static readonly SolidColorBrush DockTileBgBrush = new(Color.FromArgb(160, 36, 38, 48));
    private static readonly SolidColorBrush BadgeBgBrush = new(Color.FromArgb(36, 255, 255, 255));
    private static readonly SolidColorBrush TopmostBadgeBgBrush = new(Color.FromArgb(48, 245, 158, 11));
    private static readonly SolidColorBrush PinnedBadgeBgBrush = new(Color.FromArgb(42, 96, 205, 255));
    private static readonly SolidColorBrush TransparentBrush = new(Color.FromArgb(0, 0, 0, 0));
    private static readonly SolidColorBrush SelectedListRowBrush = new(Color.FromArgb(36, 255, 255, 255));
    private static readonly SolidColorBrush UnselectedListRowBrush = new(Color.FromArgb(22, 24, 26, 34));

    private static readonly ConcurrentDictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<nint, WriteableBitmap> ThumbnailCache = [];

    private readonly TaskSwitcherService _service = new();
    private readonly TaskSwitcherSettings _settings;
    private readonly ClosedHistoryService? _closedHistory;
    private readonly Action _saveSettings;

    private IReadOnlyList<TaskSwitcherWindowInfo> _allWindows = [];
    private IReadOnlyList<TaskSwitcherWindowInfo> _visibleWindows = [];
    private IReadOnlyList<TaskSwitcherWindowInfo> _displayedWindows = [];
    private readonly List<int> _displayedStackCounts = [];
    private readonly List<Button> _itemButtons = [];
    private CancellationTokenSource? _previewCts;
    private DesktopAcrylicController? _acrylicController;
    private SystemBackdropConfiguration? _backdropConfig;

    private bool _currentMonitorOnly;
    private bool _isEditingAliases;
    private bool _isShowing;
    private long _lastShownTickMs;
    private string? _expandedGroupProcess;
    private int _gridColumns = 4;
    private int _selectedIndex;

    public bool IsClosed { get; private set; }

    public TaskSwitcherWindow(
        TaskSwitcherSettings? settings = null,
        ClosedHistoryService? closedHistory = null,
        Action? saveSettings = null)
    {
        _settings = settings ?? new TaskSwitcherSettings();
        _closedHistory = closedHistory;
        _saveSettings = saveSettings ?? (() => { });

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

        uint noBorder = NativeMethods.DWMWA_COLOR_NONE;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref noBorder, sizeof(uint));

        SetupTranslucentAcrylicBackdrop();

        Activated += (_, e) =>
        {
            if (_backdropConfig is not null)
            {
                _backdropConfig.IsInputActive = e.WindowActivationState != WindowActivationState.Deactivated;
            }
            if (e.WindowActivationState == WindowActivationState.Deactivated && !_isEditingAliases)
            {
                if (_isShowing || Environment.TickCount64 - _lastShownTickMs < 250)
                {
                    if (!IsClosed && AppWindow.IsVisible)
                    {
                        ForceForegroundAndTopmost(WindowNative.GetWindowHandle(this));
                    }
                    return;
                }
                CancelPreviews();
                AppWindow.Hide();
            }
        };

        Closed += (_, _) =>
        {
            IsClosed = true;
            CancelPreviews();
            _acrylicController?.Dispose();
            _acrylicController = null;
            _backdropConfig = null;
        };
    }

    private void SetupTranslucentAcrylicBackdrop()
    {
        if (!DesktopAcrylicController.IsSupported())
        {
            RootBackdrop.Background = new SolidColorBrush(Color.FromArgb(215, 16, 18, 24));
            return;
        }

        _backdropConfig = new SystemBackdropConfiguration
        {
            IsInputActive = true,
            Theme = SystemBackdropTheme.Dark
        };

        _acrylicController = new DesktopAcrylicController
        {
            Kind = DesktopAcrylicKind.Thin,
            TintColor = Color.FromArgb(255, 16, 18, 24),
            TintOpacity = 0.22f,
            LuminosityOpacity = 0.45f,
            FallbackColor = Color.FromArgb(215, 18, 20, 26)
        };

        _acrylicController.AddSystemBackdropTarget(this.As<ICompositionSupportsSystemBackdrop>());
        _acrylicController.SetSystemBackdropConfiguration(_backdropConfig);
    }

    public void ShowCentered(bool currentMonitorOnly = false, bool isAltTabMode = false)
    {
        if (IsClosed) return;

        _isShowing = true;
        _lastShownTickMs = Environment.TickCount64;
        try
        {
            _currentMonitorOnly = currentMonitorOnly;
            _expandedGroupProcess = null;
            SyncHeaderToggleStates();

            TopPillBar.Visibility = isAltTabMode ? Visibility.Collapsed : Visibility.Visible;

            SearchBox.Text = string.Empty;
            ResizeToMonitor();
            ReloadWindows(selectPreviousWindow: true);
            if (isAltTabMode)
            {
                BottomDockBar.Visibility = Visibility.Collapsed;
            }
            else
            {
                RebuildClosedDock();
            }

            nint hwnd = WindowNative.GetWindowHandle(this);
            if (_settings.EnableAnimations)
            {
                PlayOpenAnimation();
            }
            else
            {
                RootBackdrop.Opacity = 1.0;
            }
            AppWindow.Show();
            Activate();
            ForceForegroundAndTopmost(hwnd);
            if (!isAltTabMode)
            {
                SearchBox.Focus(FocusState.Programmatic);
            }

            // Re-assert HWND_TOPMOST after WinUI finishes its Show/Activate layout pass so the taskbar stays behind.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsClosed && AppWindow.IsVisible)
                {
                    NativeMethods.SetWindowPos(
                        hwnd,
                        NativeMethods.HWND_TOPMOST,
                        0, 0, 0, 0,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
                }
            });
        }
        finally
        {
            _isShowing = false;
        }
    }

    private static void ForceForegroundAndTopmost(nint hwnd)
    {
        nint fgHwnd = NativeMethods.GetForegroundWindow();
        uint fgThread = fgHwnd != 0 ? NativeMethods.GetWindowThreadProcessId(fgHwnd, out _) : 0;
        uint curThread = NativeMethods.GetCurrentThreadId();
        bool attached = false;

        if (fgThread != 0 && fgThread != curThread)
        {
            attached = NativeMethods.AttachThreadInput(curThread, fgThread, true);
        }

        try
        {
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW);
            NativeMethods.BringWindowToTop(hwnd);
            NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(curThread, fgThread, false);
            }
        }
    }

    private void SyncHeaderToggleStates()
    {
        MenuCurrentMonitorItem.IsChecked = _currentMonitorOnly;
        MenuGridLayoutItem.IsChecked = _settings.Layout == TaskSwitcherLayout.Grid;
        MenuGroupByAppItem.IsChecked = _settings.GroupByApp;
        MenuShowRecentItem.IsChecked = _settings.ShowClosedRecent;
        MenuReplaceAltTabItem.IsChecked = _settings.ReplaceAltTab;
        MenuReplaceWinTabItem.IsChecked = _settings.ReplaceWinTab;
    }

    public void AdvanceSelection()
    {
        if (_itemButtons.Count == 0)
        {
            return;
        }

        _selectedIndex = (_selectedIndex + 1) % _itemButtons.Count;
        UpdateSelectionVisuals();
    }

    public void ExpandOrCycleSelectedGroup()
    {
        if (!TryGetSelectedWindow(out var win))
        {
            return;
        }

        string proc = win.ProcessName;
        int totalInGroup = _visibleWindows.Count(w =>
            string.Equals(w.ProcessName, proc, StringComparison.OrdinalIgnoreCase));

        if (totalInGroup <= 1)
        {
            return;
        }

        if (!string.Equals(_expandedGroupProcess, proc, StringComparison.OrdinalIgnoreCase))
        {
            _expandedGroupProcess = proc;
            ApplyFilter();

            // Keep selection on the first window of the newly fanned-out group.
            for (int i = 0; i < _displayedWindows.Count; i++)
            {
                if (string.Equals(_displayedWindows[i].ProcessName, proc, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedIndex = i;
                    UpdateSelectionVisuals();
                    break;
                }
            }
            return;
        }

        // Already expanded: cycle within the windows of this app group.
        var groupIndices = new List<int>();
        for (int i = 0; i < _displayedWindows.Count; i++)
        {
            if (string.Equals(_displayedWindows[i].ProcessName, proc, StringComparison.OrdinalIgnoreCase))
            {
                groupIndices.Add(i);
            }
        }

        if (groupIndices.Count > 1)
        {
            int pos = groupIndices.IndexOf(_selectedIndex);
            _selectedIndex = groupIndices[(pos + 1) % groupIndices.Count];
            UpdateSelectionVisuals();
        }
    }

    private void PlayOpenAnimation()
    {
        RootBackdrop.Opacity = 0;
        var anim = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = TimeSpan.FromMilliseconds(120),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(anim, RootBackdrop);
        Storyboard.SetTargetProperty(anim, "Opacity");
        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }

    public void ConfirmSelectionAndHide()
    {
        if (TryGetSelectedWindow(out var win))
        {
            SwitchAndHide(win.Hwnd);
        }
        else
        {
            CancelPreviews();
            AppWindow.Hide();
        }
    }

    private void ResizeToMonitor()
    {
        nint hwnd = WindowNative.GetWindowHandle(this);
        uint dpi = NativeMethods.GetDpiForWindow(hwnd);
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;

        NativeMethods.GetCursorPos(out var cursorPt);
        var display = DisplayArea.GetFromPoint(new PointInt32(cursorPt.X, cursorPt.Y), DisplayAreaFallback.Primary);
        var bounds = display.OuterBounds;

        double widthDip = bounds.Width / scale;
        _gridColumns = widthDip switch
        {
            >= 1360 => 4,
            >= 980 => 3,
            _ => 2
        };

        AppWindow.MoveAndResize(bounds);
    }

    private void ReloadWindows(bool selectPreviousWindow = false)
    {
        nint selfHwnd = WindowNative.GetWindowHandle(this);
        NativeMethods.GetCursorPos(out var cursorPt);
        nint cursorMonitor = NativeMethods.MonitorFromPoint(cursorPt, NativeMethods.MONITOR_DEFAULTTONEAREST);

        _allWindows = _service.EnumerateWindows(selfHwnd, cursorMonitor);

        // Evict closed windows from thumbnail cache, but keep last-seen thumbnails for minimized windows.
        var openHwnds = new HashSet<nint>(_allWindows.Select(w => w.Hwnd));
        foreach (nint cachedHwnd in ThumbnailCache.Keys.ToList())
        {
            if (!openHwnds.Contains(cachedHwnd))
            {
                ThumbnailCache.Remove(cachedHwnd);
            }
        }

        ApplyFilter(selectPreviousWindow);
    }

    private void ApplyFilter(bool selectPreviousWindow = false)
    {
        string query = SearchBox.Text?.Trim() ?? string.Empty;

        _visibleWindows = TaskSwitcherFilter.FilterAndRank(
            _allWindows,
            query,
            _currentMonitorOnly,
            static w => w.ToCandidate(),
            _settings.PinnedProcesses,
            _settings.GroupByApp,
            _settings.AppAliases);

        _displayedStackCounts.Clear();
        bool useStackedGroups = _settings.GroupByApp &&
                                _settings.Layout == TaskSwitcherLayout.Grid &&
                                string.IsNullOrEmpty(query);

        if (useStackedGroups && _expandedGroupProcess is not null)
        {
            var groupOnly = _visibleWindows
                .Where(w => string.Equals(w.ProcessName, _expandedGroupProcess, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (groupOnly.Count == 0)
            {
                _expandedGroupProcess = null;
            }
            else
            {
                _displayedWindows = groupOnly;
                for (int i = 0; i < groupOnly.Count; i++) _displayedStackCounts.Add(1);
            }
        }

        if (useStackedGroups && _expandedGroupProcess is null)
        {
            var grouped = new List<TaskSwitcherWindowInfo>();
            int idx = 0;
            while (idx < _visibleWindows.Count)
            {
                var first = _visibleWindows[idx];
                int count = 1;
                while (idx + count < _visibleWindows.Count &&
                       string.Equals(_visibleWindows[idx + count].ProcessName, first.ProcessName, StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
                grouped.Add(first);
                _displayedStackCounts.Add(count);
                idx += count;
            }
            _displayedWindows = grouped;
        }
        else if (!useStackedGroups)
        {
            _displayedWindows = _visibleWindows;
            for (int i = 0; i < _visibleWindows.Count; i++) _displayedStackCounts.Add(1);
        }

        if (_displayedWindows.Count == 0)
        {
            _selectedIndex = -1;
        }
        else if (selectPreviousWindow && string.IsNullOrEmpty(query) && _displayedWindows.Count > 1)
        {
            _selectedIndex = 1;
        }
        else
        {
            _selectedIndex = Math.Clamp(_selectedIndex, 0, _displayedWindows.Count - 1);
        }

        CountBadgeText.Text = _visibleWindows.Count.ToString();
        RebuildWindowItems();
    }

    private void RebuildWindowItems()
    {
        CancelPreviews();
        ItemsHost.Children.Clear();
        _itemButtons.Clear();

        bool empty = _displayedWindows.Count == 0;
        EmptyStatePanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ListScroller.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;

        if (empty)
        {
            return;
        }

        if (_settings.Layout == TaskSwitcherLayout.Grid)
        {
            ItemsHost.HorizontalAlignment = HorizontalAlignment.Center;
            BuildGridItems();
        }
        else
        {
            ItemsHost.HorizontalAlignment = HorizontalAlignment.Center;
            BuildListItems();
        }

        UpdateSelectionVisuals();
    }

    private void BuildListItems()
    {
        string? lastGroup = null;
        for (int i = 0; i < _visibleWindows.Count; i++)
        {
            var win = _visibleWindows[i];
            if (_settings.GroupByApp && !string.Equals(lastGroup, win.ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                lastGroup = win.ProcessName;
                ItemsHost.Children.Add(BuildGroupHeader(win.ProcessName, ListWidthDip));
            }

            var btn = BuildListRow(win, i);
            _itemButtons.Add(btn);
            ItemsHost.Children.Add(btn);
        }
    }

    private void BuildGridItems()
    {
        ItemsHost.ChildrenTransitions.Clear();
        if (_settings.EnableAnimations)
        {
            ItemsHost.ChildrenTransitions.Add(new RepositionThemeTransition());
        }

        var previewTargets = new List<(nint Hwnd, Image PreviewImage, FrameworkElement Placeholder)>();

        if (_expandedGroupProcess is not null)
        {
            var backBtn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 0, 4),
                Background = new SolidColorBrush(Color.FromArgb(140, 26, 28, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children =
                    {
                        new FontIcon { Glyph = "\uE72B", FontSize = 11, Foreground = AppIconBrush },
                        new TextBlock
                        {
                            Text = $"All Apps  •  {_expandedGroupProcess} ({_displayedWindows.Count})",
                            FontSize = 12,
                            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                            Foreground = new SolidColorBrush(Color.FromArgb(240, 255, 255, 255))
                        }
                    }
                }
            };
            backBtn.Click += (_, _) =>
            {
                _expandedGroupProcess = null;
                _selectedIndex = 0;
                ApplyFilter();
            };
            ItemsHost.Children.Add(backBtn);
        }

        var all = _displayedWindows
            .Select((w, i) => (w, i < _displayedStackCounts.Count ? _displayedStackCounts[i] : 1, i))
            .ToList();

        bool showFannedContainers = _settings.GroupByApp &&
                                    (!string.IsNullOrEmpty(SearchBox.Text?.Trim()) || _expandedGroupProcess is not null);

        if (showFannedContainers)
        {
            AddFannedGroupContainers(all, previewTargets);
        }
        else
        {
            AddCenteredCardRows(all, previewTargets);
        }

        if (_settings.ShowPreviews && previewTargets.Count > 0)
        {
            _ = LoadWindowPreviewsAsync(previewTargets);
        }
    }

    private void AddCenteredCardRows(
        List<(TaskSwitcherWindowInfo Win, int StackCount, int Index)> items,
        List<(nint Hwnd, Image PreviewImage, FrameworkElement Placeholder)> previewTargets)
    {
        for (int start = 0; start < items.Count; start += _gridColumns)
        {
            // Centered horizontal row so partial final rows center cleanly like Win11 Task View.
            var rowPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            for (int c = 0; c < _gridColumns && start + c < items.Count; c++)
            {
                var (win, stackCount, index) = items[start + c];
                var (slotVisual, cardBtn, previewImg, placeholder) = BuildWin11Card(win, stackCount, index);
                rowPanel.Children.Add(slotVisual);
                _itemButtons.Add(cardBtn);

                if (ThumbnailCache.TryGetValue(win.Hwnd, out var cachedThumb))
                {
                    previewImg.Source = cachedThumb;
                    previewImg.Visibility = Visibility.Visible;
                    placeholder.Visibility = Visibility.Collapsed;

                    // Refresh non-minimized windows silently in the background without blanking out the cached image.
                    if (!win.IsMinimized)
                    {
                        previewTargets.Add((win.Hwnd, previewImg, placeholder));
                    }
                }
                else if (!win.IsMinimized)
                {
                    previewTargets.Add((win.Hwnd, previewImg, placeholder));
                }
            }

            ItemsHost.Children.Add(rowPanel);
        }
    }

    private void AddFannedGroupContainers(
        List<(TaskSwitcherWindowInfo Win, int StackCount, int Index)> items,
        List<(nint Hwnd, Image PreviewImage, FrameworkElement Placeholder)> previewTargets)
    {
        var singleQueue = new List<(TaskSwitcherWindowInfo Win, int StackCount, int Index)>();
        int idx = 0;

        while (idx < items.Count)
        {
            string proc = items[idx].Win.ProcessName;
            int count = 1;
            while (idx + count < items.Count &&
                   string.Equals(items[idx + count].Win.ProcessName, proc, StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }

            if (count == 1)
            {
                singleQueue.Add(items[idx]);
                idx++;
                continue;
            }

            if (singleQueue.Count > 0)
            {
                AddCenteredCardRows(singleQueue, previewTargets);
                singleQueue.Clear();
            }

            var groupItems = items.GetRange(idx, count);
            idx += count;

            var trayStack = new StackPanel { Spacing = 8 };

            // Tiny app header inside the fanned-out container
            var headerRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Margin = new Thickness(4, 0, 0, 0)
            };
            var iconGrid = new Grid { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
            var fallback = new FontIcon { Glyph = "\uE737", FontSize = 12, Foreground = AppIconBrush };
            var img = new Image { Width = 14, Height = 14, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
            iconGrid.Children.Add(fallback);
            iconGrid.Children.Add(img);
            _ = LoadAppIconAsync(groupItems[0].Win.ExePath, img, fallback);
            headerRow.Children.Add(iconGrid);
            headerRow.Children.Add(new TextBlock
            {
                Text = proc,
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (_expandedGroupProcess is not null &&
                string.Equals(proc, _expandedGroupProcess, StringComparison.OrdinalIgnoreCase))
            {
                var collapseBtn = new Button
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 1, 6, 1),
                    MinWidth = 0,
                    MinHeight = 0,
                    Background = PinnedBadgeBgBrush,
                    BorderThickness = new Thickness(0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Content = new TextBlock
                    {
                        Text = $"{count} ▴",
                        FontSize = 10,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = PinnedBrush
                    }
                };
                ToolTipService.SetToolTip(collapseBtn, "Collapse stack (Esc)");
                collapseBtn.Click += (_, _) =>
                {
                    _expandedGroupProcess = null;
                    _selectedIndex = 0;
                    ApplyFilter();
                };
                headerRow.Children.Add(collapseBtn);
            }
            else
            {
                headerRow.Children.Add(MakePill(
                    count.ToString(),
                    BadgeBgBrush,
                    new SolidColorBrush(Color.FromArgb(190, 255, 255, 255))));
            }
            trayStack.Children.Add(headerRow);

            for (int start = 0; start < groupItems.Count; start += _gridColumns)
            {
                var rowPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                for (int c = 0; c < _gridColumns && start + c < groupItems.Count; c++)
                {
                    var (win, stackCount, itemIndex) = groupItems[start + c];
                    var (slotVisual, cardBtn, previewImg, placeholder) = BuildWin11Card(win, stackCount, itemIndex);
                    rowPanel.Children.Add(slotVisual);
                    _itemButtons.Add(cardBtn);

                    if (ThumbnailCache.TryGetValue(win.Hwnd, out var cachedThumb))
                    {
                        previewImg.Source = cachedThumb;
                        previewImg.Visibility = Visibility.Visible;
                        placeholder.Visibility = Visibility.Collapsed;
                    }
                    else if (!win.IsMinimized)
                    {
                        previewTargets.Add((win.Hwnd, previewImg, placeholder));
                    }
                }

                trayStack.Children.Add(rowPanel);
            }

            var trayBorder = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 8, 12, 12),
                Background = new SolidColorBrush(Color.FromArgb(72, 24, 26, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = trayStack
            };
            ItemsHost.Children.Add(trayBorder);
        }

        if (singleQueue.Count > 0)
        {
            AddCenteredCardRows(singleQueue, previewTargets);
        }
    }

    private static TextBlock BuildGroupHeader(string processName, double width) => new()
    {
        Text = processName,
        Width = width,
        FontSize = 12,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        Foreground = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255)),
        Margin = new Thickness(4, 6, 0, 0)
    };

    private (UIElement SlotVisual, Button CardButton, Image PreviewImage, FrameworkElement Placeholder) BuildWin11Card(
        TaskSwitcherWindowInfo win,
        int stackCount,
        int index)
    {
        bool isPinned = IsProcessPinned(win.ProcessName);

        var cardGrid = new Grid { Width = CardWidthDip };
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CardPreviewHeightDip) });

        // Top Win11 card header bar: Icon + Title + Badges + Quick Actions
        var headerBar = new Border
        {
            Background = CardHeaderBgBrush,
            Padding = new Thickness(10, 7, 6, 7),
            CornerRadius = new CornerRadius(8, 8, 0, 0)
        };

        var headerGrid = new Grid { ColumnSpacing = 7 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var smallIconGrid = new Grid { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        var smallFallback = new FontIcon { Glyph = "\uE737", FontSize = 14, Foreground = AppIconBrush };
        var smallImg = new Image { Width = 16, Height = 16, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        smallIconGrid.Children.Add(smallFallback);
        smallIconGrid.Children.Add(smallImg);
        _ = LoadAppIconAsync(win.ExePath, smallImg, smallFallback);
        Grid.SetColumn(smallIconGrid, 0);
        headerGrid.Children.Add(smallIconGrid);

        var titleText = new TextBlock
        {
            Text = win.Title,
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(titleText, 1);
        headerGrid.Children.Add(titleText);

        var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        if (stackCount > 1)
        {
            var stackBtn = new Button
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                MinWidth = 0,
                MinHeight = 0,
                Background = Win11FocusBorderBrush,
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    Children =
                    {
                        new FontIcon
                        {
                            Glyph = "\uE71D",
                            FontSize = 10,
                            Foreground = new SolidColorBrush(Color.FromArgb(255, 16, 20, 28))
                        },
                        new TextBlock
                        {
                            Text = $"{stackCount} ▾",
                            FontSize = 10,
                            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                            Foreground = new SolidColorBrush(Color.FromArgb(255, 16, 20, 28))
                        }
                    }
                }
            };
            ToolTipService.SetToolTip(stackBtn, $"Expand {stackCount} {win.ProcessName} windows (Middle Click / Space)");
            stackBtn.Click += (_, _) =>
            {
                _expandedGroupProcess = win.ProcessName;
                _selectedIndex = 0;
                ApplyFilter();
            };
            pills.Children.Add(stackBtn);
        }
        if (isPinned) pills.Children.Add(MakePill("Pin", PinnedBadgeBgBrush, PinnedBrush));
        if (win.IsAlwaysOnTop) pills.Children.Add(MakePill("Top", TopmostBadgeBgBrush, TopmostBrush));
        if (win.MonitorIndex > 1 || !win.IsCurrentMonitor)
        {
            pills.Children.Add(MakePill($"D{win.MonitorIndex}", BadgeBgBrush, new SolidColorBrush(Color.FromArgb(200, 255, 255, 255))));
        }
        Grid.SetColumn(pills, 2);
        headerGrid.Children.Add(pills);

        var actions = BuildQuickActionsBar(win, isPinned, compact: true);
        Grid.SetColumn(actions, 3);
        headerGrid.Children.Add(actions);

        headerBar.Child = headerGrid;
        Grid.SetRow(headerBar, 0);
        cardGrid.Children.Add(headerBar);

        // Live preview surface below header
        var previewBorder = new Border
        {
            Background = CardPreviewBgBrush,
            CornerRadius = new CornerRadius(0, 0, 8, 8)
        };

        var previewOverlay = new Grid();
        var placeholder = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 6
        };
        var bigFallback = new FontIcon
        {
            Glyph = "\uE737",
            FontSize = 32,
            Foreground = AppIconBrush,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var bigIcon = new Image
        {
            Width = 42,
            Height = 42,
            Stretch = Stretch.Uniform,
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _ = LoadAppIconAsync(win.ExePath, bigIcon, bigFallback);
        placeholder.Children.Add(bigFallback);
        placeholder.Children.Add(bigIcon);
        placeholder.Children.Add(new TextBlock
        {
            Text = win.IsMinimized ? $"{win.ProcessName} (Minimized)" : win.ProcessName,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(165, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Center
        });

        var previewImg = new Image
        {
            Stretch = Stretch.UniformToFill,
            Visibility = Visibility.Collapsed
        };

        previewOverlay.Children.Add(placeholder);
        previewOverlay.Children.Add(previewImg);

        // Subtle 1-9 badge in bottom-left of preview
        if (index < 9)
        {
            var numPill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 1, 6, 1),
                Background = new SolidColorBrush(Color.FromArgb(145, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(8),
                Child = new TextBlock
                {
                    Text = (index + 1).ToString(),
                    FontSize = 10,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255))
                }
            };
            previewOverlay.Children.Add(numPill);
        }

        previewBorder.Child = previewOverlay;
        Grid.SetRow(previewBorder, 1);
        cardGrid.Children.Add(previewBorder);

        var selectionBorder = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(2.5),
            BorderBrush = CardUnselectedBorderBrush,
            Child = cardGrid
        };

        var cardBtn = new Button
        {
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Background = TransparentBrush,
            BorderThickness = new Thickness(0),
            Tag = selectionBorder,
            Content = selectionBorder
        };
        cardBtn.Resources["ButtonBackgroundPointerOver"] = TransparentBrush;
        cardBtn.Resources["ButtonBackgroundPressed"] = TransparentBrush;
        cardBtn.Resources["ButtonBorderBrushPointerOver"] = TransparentBrush;
        cardBtn.Resources["ButtonBorderBrushPressed"] = TransparentBrush;
        cardBtn.ContextFlyout = BuildCardContextMenu(win, stackCount);
        cardBtn.PointerPressed += (_, e) => HandleMiddleClick(e, win, stackCount);
        cardBtn.Click += (_, _) => SwitchAndHide(win.Hwnd);
        cardBtn.PointerEntered += (_, _) =>
        {
            if (_selectedIndex != index)
            {
                _selectedIndex = index;
                UpdateSelectionVisuals(scrollIntoView: false);
            }
        };

        var slotGrid = new Grid
        {
            Padding = new Thickness(0, 14, 14, 0)
        };

        if (stackCount > 1)
        {
            if (stackCount >= 3)
            {
                slotGrid.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromArgb(155, 38, 42, 54)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(13, -13, -13, 13)
                });
            }

            slotGrid.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(195, 48, 52, 66)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(135, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(7, -7, -7, 7)
            });
        }

        slotGrid.Children.Add(cardBtn);
        return (slotGrid, cardBtn, previewImg, placeholder);
    }

    private Button BuildListRow(TaskSwitcherWindowInfo win, int index)
    {
        bool isPinned = IsProcessPinned(win.ProcessName);
        var grid = new Grid { Width = ListWidthDip - 24, ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var numBlock = new TextBlock
        {
            Text = index < 9 ? (index + 1).ToString() : "",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        Grid.SetColumn(numBlock, 0);
        grid.Children.Add(numBlock);

        var iconContainer = new Grid { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
        var fallbackIcon = new FontIcon
        {
            Glyph = "\uE737",
            FontSize = 16,
            Foreground = AppIconBrush,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var realImage = new Image
        {
            Width = 20,
            Height = 20,
            Stretch = Stretch.Uniform,
            Visibility = Visibility.Collapsed
        };
        iconContainer.Children.Add(fallbackIcon);
        iconContainer.Children.Add(realImage);
        _ = LoadAppIconAsync(win.ExePath, realImage, fallbackIcon);
        Grid.SetColumn(iconContainer, 1);
        grid.Children.Add(iconContainer);

        var textRow = new Grid { ColumnSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        textRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        textRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var titleBlock = new TextBlock
        {
            Text = win.Title,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 260,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        Grid.SetColumn(titleBlock, 0);
        textRow.Children.Add(titleBlock);

        var procBlock = new TextBlock
        {
            Text = $"—  {win.ProcessName}",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        Grid.SetColumn(procBlock, 1);
        textRow.Children.Add(procBlock);

        Grid.SetColumn(textRow, 2);
        grid.Children.Add(textRow);

        var badges = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (isPinned) badges.Children.Add(MakePill("Pin", PinnedBadgeBgBrush, PinnedBrush));
        if (win.IsAlwaysOnTop) badges.Children.Add(MakePill("Top", TopmostBadgeBgBrush, TopmostBrush));
        if (win.IsMinimized) badges.Children.Add(MakePill("Min", BadgeBgBrush, new SolidColorBrush(Color.FromArgb(190, 255, 255, 255))));
        if (win.MonitorIndex > 1 || !win.IsCurrentMonitor)
        {
            badges.Children.Add(MakePill($"D{win.MonitorIndex}", BadgeBgBrush, new SolidColorBrush(Color.FromArgb(170, 255, 255, 255))));
        }
        Grid.SetColumn(badges, 3);
        grid.Children.Add(badges);

        var actions = BuildQuickActionsBar(win, isPinned, compact: false);
        Grid.SetColumn(actions, 4);
        grid.Children.Add(actions);

        var rowBtn = new Button
        {
            Width = ListWidthDip,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 7, 8, 7),
            Margin = new Thickness(0, 1, 0, 1),
            CornerRadius = new CornerRadius(8),
            Background = UnselectedListRowBrush,
            BorderThickness = new Thickness(1.5),
            BorderBrush = CardUnselectedBorderBrush,
            Content = grid
        };
        rowBtn.ContextFlyout = BuildCardContextMenu(win, stackCount: 1);
        rowBtn.PointerPressed += (_, e) => HandleMiddleClick(e, win, stackCount: 1);
        rowBtn.Click += (_, _) => SwitchAndHide(win.Hwnd);
        rowBtn.PointerEntered += (_, _) =>
        {
            if (_selectedIndex != index)
            {
                _selectedIndex = index;
                UpdateSelectionVisuals(scrollIntoView: false);
            }
        };

        return rowBtn;
    }

    private StackPanel BuildQuickActionsBar(TaskSwitcherWindowInfo win, bool isPinned, bool compact)
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 1,
            VerticalAlignment = VerticalAlignment.Center
        };

        actions.Children.Add(MakeActionButton(
            isPinned ? "\uE735" : "\uE734",
            isPinned ? "Unpin App (Ctrl+P)" : "Pin App to Top (Ctrl+P)",
            isPinned ? PinnedBrush : null,
            () => TogglePinProcess(win.ProcessName)));

        actions.Children.Add(MakeActionButton(
            "\uE718",
            win.IsAlwaysOnTop ? "Unpin from Top (Ctrl+T)" : "Always on Top (Ctrl+T)",
            win.IsAlwaysOnTop ? TopmostBrush : null,
            () =>
            {
                TaskSwitcherService.ToggleAlwaysOnTop(win.Hwnd, win.IsAlwaysOnTop);
                ReloadWindows();
            }));

        if (!compact)
        {
            actions.Children.Add(MakeActionButton(
                "\uE76B",
                "Snap Left Half",
                null,
                () =>
                {
                    AppWindow.Hide();
                    TaskSwitcherService.SnapWindowHalf(win.Hwnd, leftHalf: true);
                }));

            actions.Children.Add(MakeActionButton(
                "\uE76C",
                "Snap Right Half",
                null,
                () =>
                {
                    AppWindow.Hide();
                    TaskSwitcherService.SnapWindowHalf(win.Hwnd, leftHalf: false);
                }));

            actions.Children.Add(MakeActionButton(
                "\uE921",
                "Minimize (Ctrl+M)",
                null,
                () =>
                {
                    TaskSwitcherService.MinimizeWindow(win.Hwnd);
                    _ = RefreshAfterDelayAsync(80);
                }));
        }

        actions.Children.Add(MakeActionButton(
            "\uE8BB",
            "Close Window (Del)",
            null,
            () =>
            {
                TaskSwitcherService.CloseWindow(win.Hwnd);
                _ = RefreshAfterDelayAsync(120);
            }));

        return actions;
    }

    private void RebuildClosedDock()
    {
        ClosedDockItemsHost.Children.Clear();
        if (_closedHistory is null || !_settings.ShowClosedRecent)
        {
            BottomDockBar.Visibility = Visibility.Collapsed;
            return;
        }

        var recent = _closedHistory.Store.GetRecent().Take(7).ToList();
        if (recent.Count == 0)
        {
            BottomDockBar.Visibility = Visibility.Collapsed;
            return;
        }

        BottomDockBar.Visibility = Visibility.Visible;
        foreach (var entry in recent)
        {
            bool isApp = entry.Kind == ClosedEntryKind.App;

            var iconGrid = new Grid { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var fallback = new FontIcon
            {
                Glyph = isApp ? "\uE737" : "\uE8B7",
                FontSize = 18,
                Foreground = isApp ? AppIconBrush : FolderIconBrush
            };
            var img = new Image { Width = 24, Height = 24, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
            iconGrid.Children.Add(fallback);
            iconGrid.Children.Add(img);
            if (isApp && !string.IsNullOrEmpty(entry.TargetPath))
            {
                _ = LoadAppIconAsync(entry.TargetPath, img, fallback);
            }

            var tileBtn = new Button
            {
                Width = 38,
                Height = 38,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(11),
                Background = DockTileBgBrush,
                BorderThickness = new Thickness(1),
                BorderBrush = DockTileBorderBrush,
                Content = iconGrid
            };
            ToolTipService.SetToolTip(tileBtn, $"Reopen {entry.DisplayName}");
            tileBtn.Click += (_, _) => RestoreClosedAndHide(entry.Id);
            ClosedDockItemsHost.Children.Add(tileBtn);
        }
    }

    private void RestoreClosedAndHide(string id)
    {
        if (_closedHistory is null) return;
        CancelPreviews();
        AppWindow.Hide();
        _ = _closedHistory.RestoreEntry(id);
    }

    private async Task LoadWindowPreviewsAsync(
        List<(nint Hwnd, Image PreviewImage, FrameworkElement Placeholder)> targets)
    {
        CancelPreviews();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        var token = cts.Token;

        try
        {
            var batch = targets.Take(16).ToList();
            var captured = await Task.Run(() =>
            {
                var list = new List<(nint Hwnd, Image Img, FrameworkElement Placeholder, CapturedWindowThumbnail Thumb)>();
                foreach (var item in batch)
                {
                    if (token.IsCancellationRequested) break;
                    var thumb = TaskSwitcherService.CaptureWindowThumbnail(item.Hwnd, 380, 224);
                    if (thumb is not null)
                    {
                        list.Add((item.Hwnd, item.PreviewImage, item.Placeholder, thumb));
                    }
                }
                return list;
            }, token);

            if (IsClosed || token.IsCancellationRequested)
            {
                return;
            }

            foreach (var (hwnd, img, placeholder, thumb) in captured)
            {
                if (IsClosed || token.IsCancellationRequested) break;
                var wb = new WriteableBitmap(thumb.Width, thumb.Height);
                using (var stream = wb.PixelBuffer.AsStream())
                {
                    stream.Write(thumb.BgraPixels, 0, thumb.BgraPixels.Length);
                }
                ThumbnailCache[hwnd] = wb;
                img.Source = wb;
                img.Visibility = Visibility.Visible;
                placeholder.Visibility = Visibility.Collapsed;
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when hidden or refreshed mid-capture.
        }
        catch
        {
            // Never allow preview capture errors to crash the switcher or host app.
        }
    }

    private void CancelPreviews()
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        _previewCts = null;
    }

    private bool IsProcessPinned(string processName) =>
        _settings.PinnedProcesses.Any(p => string.Equals(p, processName, StringComparison.OrdinalIgnoreCase));

    private void TogglePinProcess(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return;

        int existing = _settings.PinnedProcesses.FindIndex(p =>
            string.Equals(p, processName, StringComparison.OrdinalIgnoreCase));

        if (existing >= 0)
        {
            _settings.PinnedProcesses.RemoveAt(existing);
        }
        else
        {
            _settings.PinnedProcesses.Add(processName);
        }

        _saveSettings();
        ApplyFilter();
    }

    private static Border MakePill(string text, Brush background, Brush foreground) => new()
    {
        CornerRadius = new CornerRadius(5),
        Padding = new Thickness(5, 1, 5, 1),
        Background = background,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontSize = 10,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = foreground
        }
    };

    private static Button MakeActionButton(string glyph, string tooltip, Brush? foreground, Action onClick)
    {
        var icon = new FontIcon { Glyph = glyph, FontSize = 11 };
        if (foreground is not null)
        {
            icon.Foreground = foreground;
        }

        var btn = new Button
        {
            Content = icon,
            Padding = new Thickness(4),
            MinWidth = 0,
            MinHeight = 0,
            CornerRadius = new CornerRadius(5),
            Background = TransparentBrush,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = foreground is not null ? 1.0 : 0.7
        };
        ToolTipService.SetToolTip(btn, tooltip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void UpdateSelectionVisuals(bool scrollIntoView = true)
    {
        bool isGrid = _settings.Layout == TaskSwitcherLayout.Grid;
        for (int i = 0; i < _itemButtons.Count; i++)
        {
            bool selected = i == _selectedIndex;
            if (isGrid)
            {
                if (_itemButtons[i].Tag is Border selectionBorder)
                {
                    selectionBorder.BorderBrush = selected ? Win11FocusBorderBrush : CardUnselectedBorderBrush;
                }
            }
            else
            {
                _itemButtons[i].Background = selected ? SelectedListRowBrush : UnselectedListRowBrush;
                _itemButtons[i].BorderBrush = selected ? Win11FocusBorderBrush : CardUnselectedBorderBrush;
            }

            if (selected && scrollIntoView)
            {
                _itemButtons[i].StartBringIntoView();
            }
        }
    }

    private void SwitchAndHide(nint hwnd)
    {
        CancelPreviews();
        TaskSwitcherService.SwitchToWindow(hwnd);
        AppWindow.Hide();
    }

    private async Task RefreshAfterDelayAsync(int delayMs)
    {
        await Task.Delay(delayMs);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (AppWindow.IsVisible)
            {
                ReloadWindows();
            }
        });
    }

    private static async Task LoadAppIconAsync(string exePath, Image target, FontIcon fallback)
    {
        if (string.IsNullOrEmpty(exePath))
        {
            return;
        }

        if (IconCache.TryGetValue(exePath, out ImageSource? cached))
        {
            if (cached is not null)
            {
                target.Source = cached;
                target.Visibility = Visibility.Visible;
                fallback.Visibility = Visibility.Collapsed;
            }
            return;
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(exePath);
            using StorageItemThumbnail thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 32);
            if (thumb is not null && thumb.Size > 0)
            {
                var bmp = new BitmapImage();
                await bmp.SetSourceAsync(thumb);
                IconCache[exePath] = bmp;
                target.Source = bmp;
                target.Visibility = Visibility.Visible;
                fallback.Visibility = Visibility.Collapsed;
                return;
            }
        }
        catch
        {
            // Ignore icon extraction errors and keep fallback icon.
        }

        IconCache[exePath] = null;
    }

    private void RootBackdrop_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.Handled)
        {
            CancelPreviews();
            AppWindow.Hide();
        }
    }

    private void InteractiveArea_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _expandedGroupProcess = null;
        _selectedIndex = 0;
        ApplyFilter(selectPreviousWindow: false);
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        int count = _itemButtons.Count;
        if (count == 0)
        {
            return;
        }

        bool isGrid = _settings.Layout == TaskSwitcherLayout.Grid;
        int step = isGrid ? _gridColumns : 1;

        if (e.Key == VirtualKey.Down)
        {
            e.Handled = true;
            _selectedIndex = (_selectedIndex + step) % count;
            UpdateSelectionVisuals();
        }
        else if (e.Key == VirtualKey.Up)
        {
            e.Handled = true;
            _selectedIndex = (_selectedIndex - step + count * 2) % count;
            UpdateSelectionVisuals();
        }
        else if (isGrid && e.Key == VirtualKey.Right && string.IsNullOrEmpty(SearchBox.Text))
        {
            e.Handled = true;
            _selectedIndex = (_selectedIndex + 1) % count;
            UpdateSelectionVisuals();
        }
        else if (isGrid && e.Key == VirtualKey.Left && string.IsNullOrEmpty(SearchBox.Text))
        {
            e.Handled = true;
            _selectedIndex = (_selectedIndex - 1 + count) % count;
            UpdateSelectionVisuals();
        }
        else if (e.Key == VirtualKey.Space && string.IsNullOrEmpty(SearchBox.Text))
        {
            e.Handled = true;
            ExpandOrCycleSelectedGroup();
        }
        else if (e.Key == VirtualKey.Enter && TryGetSelectedWindow(out var win))
        {
            e.Handled = true;
            SwitchAndHide(win.Hwnd);
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            HandleEscape();
        }
        else if (e.Key == VirtualKey.Delete &&
                 string.IsNullOrEmpty(SearchBox.Text) &&
                 TryGetSelectedWindow(out var closeWin))
        {
            e.Handled = true;
            TaskSwitcherService.CloseWindow(closeWin.Hwnd);
            _ = RefreshAfterDelayAsync(120);
        }
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            HandleEscape();
            return;
        }

        bool ctrlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);

        if (!ctrlDown)
        {
            return;
        }

        if (e.Key is >= VirtualKey.Number1 and <= VirtualKey.Number9)
        {
            int idx = (int)e.Key - (int)VirtualKey.Number1;
            if (idx < _displayedWindows.Count)
            {
                e.Handled = true;
                SwitchAndHide(_displayedWindows[idx].Hwnd);
            }
        }
        else if (e.Key == VirtualKey.L)
        {
            e.Handled = true;
            ToggleLayout();
        }
        else if (e.Key == VirtualKey.G)
        {
            e.Handled = true;
            ToggleGroupByApp();
        }
        else if (e.Key == VirtualKey.P && TryGetSelectedWindow(out var pinAppWin))
        {
            e.Handled = true;
            TogglePinProcess(pinAppWin.ProcessName);
        }
        else if (e.Key == VirtualKey.T && TryGetSelectedWindow(out var topWin))
        {
            e.Handled = true;
            TaskSwitcherService.ToggleAlwaysOnTop(topWin.Hwnd, topWin.IsAlwaysOnTop);
            ReloadWindows();
        }
        else if (e.Key == VirtualKey.M && TryGetSelectedWindow(out var minWin))
        {
            e.Handled = true;
            TaskSwitcherService.MinimizeWindow(minWin.Hwnd);
            _ = RefreshAfterDelayAsync(80);
        }
        else if (e.Key == VirtualKey.E && TryGetSelectedWindow(out var aliasWin))
        {
            e.Handled = true;
            _ = EditAliasesForProcessAsync(aliasWin.ProcessName);
        }
    }

    private void HandleMiddleClick(PointerRoutedEventArgs e, TaskSwitcherWindowInfo win, int stackCount)
    {
        if (!e.GetCurrentPoint(null).Properties.IsMiddleButtonPressed)
        {
            return;
        }

        e.Handled = true;

        if (stackCount > 1)
        {
            _expandedGroupProcess = win.ProcessName;
            _selectedIndex = 0;
            ApplyFilter();
            return;
        }

        TaskSwitcherService.CloseWindow(win.Hwnd);
        _ = RefreshAfterDelayAsync(120);
    }

    private MenuFlyout BuildCardContextMenu(TaskSwitcherWindowInfo win, int stackCount)
    {
        var flyout = new MenuFlyout();

        var switchItem = new MenuFlyoutItem { Text = "Switch to Window" };
        switchItem.Click += (_, _) => SwitchAndHide(win.Hwnd);
        flyout.Items.Add(switchItem);

        if (stackCount > 1)
        {
            var expandItem = new MenuFlyoutItem { Text = $"Fan Out {stackCount} Windows (Space)" };
            expandItem.Click += (_, _) =>
            {
                _expandedGroupProcess = win.ProcessName;
                _selectedIndex = 0;
                ApplyFilter();
            };
            flyout.Items.Add(expandItem);
        }

        bool isPinned = IsProcessPinned(win.ProcessName);
        var pinItem = new MenuFlyoutItem { Text = isPinned ? "Unpin App (Ctrl+P)" : "Pin App to Top (Ctrl+P)" };
        pinItem.Click += (_, _) => TogglePinProcess(win.ProcessName);
        flyout.Items.Add(pinItem);

        var aliasItem = new MenuFlyoutItem { Text = $"Manage Aliases for {win.ProcessName}... (Ctrl+E)" };
        aliasItem.Click += (_, _) => _ = EditAliasesForProcessAsync(win.ProcessName);
        flyout.Items.Add(aliasItem);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var topItem = new MenuFlyoutItem { Text = win.IsAlwaysOnTop ? "Unpin Always on Top (Ctrl+T)" : "Always on Top (Ctrl+T)" };
        topItem.Click += (_, _) =>
        {
            TaskSwitcherService.ToggleAlwaysOnTop(win.Hwnd, win.IsAlwaysOnTop);
            ReloadWindows();
        };
        flyout.Items.Add(topItem);

        var snapLeftItem = new MenuFlyoutItem { Text = "Snap Left Half" };
        snapLeftItem.Click += (_, _) =>
        {
            CancelPreviews();
            AppWindow.Hide();
            TaskSwitcherService.SnapWindowHalf(win.Hwnd, leftHalf: true);
        };
        flyout.Items.Add(snapLeftItem);

        var snapRightItem = new MenuFlyoutItem { Text = "Snap Right Half" };
        snapRightItem.Click += (_, _) =>
        {
            CancelPreviews();
            AppWindow.Hide();
            TaskSwitcherService.SnapWindowHalf(win.Hwnd, leftHalf: false);
        };
        flyout.Items.Add(snapRightItem);

        var minItem = new MenuFlyoutItem { Text = "Minimize (Ctrl+M)" };
        minItem.Click += (_, _) =>
        {
            TaskSwitcherService.MinimizeWindow(win.Hwnd);
            _ = RefreshAfterDelayAsync(80);
        };
        flyout.Items.Add(minItem);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var closeItem = new MenuFlyoutItem { Text = "Close Window (Middle Click / Del)" };
        closeItem.Click += (_, _) =>
        {
            TaskSwitcherService.CloseWindow(win.Hwnd);
            _ = RefreshAfterDelayAsync(120);
        };
        flyout.Items.Add(closeItem);

        return flyout;
    }

    private async Task EditAliasesForProcessAsync(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName) || _isEditingAliases)
        {
            return;
        }

        _isEditingAliases = true;
        try
        {
            _settings.AppAliases.TryGetValue(processName, out string? existing);
            var box = new TextBox
            {
                Text = existing ?? string.Empty,
                PlaceholderText = "e.g., gemini, ai, browser (comma-separated)"
            };

            var dialog = new ContentDialog
            {
                Title = $"Search Aliases for {processName}",
                Content = box,
                PrimaryButtonText = "Save",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootBackdrop.XamlRoot
            };

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                string value = box.Text?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(value))
                {
                    _settings.AppAliases.Remove(processName);
                }
                else
                {
                    _settings.AppAliases[processName] = value;
                }

                _saveSettings();
                ApplyFilter();
            }
        }
        finally
        {
            _isEditingAliases = false;
            SearchBox.Focus(FocusState.Programmatic);
        }
    }

    private void HandleEscape()
    {
        if (!string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.Text = string.Empty;
            SearchBox.Focus(FocusState.Programmatic);
            return;
        }

        if (_expandedGroupProcess is not null)
        {
            _expandedGroupProcess = null;
            _selectedIndex = 0;
            ApplyFilter();
            return;
        }

        CancelPreviews();
        AppWindow.Hide();
    }

    private bool TryGetSelectedWindow(out TaskSwitcherWindowInfo window)
    {
        if (_selectedIndex >= 0 && _selectedIndex < _displayedWindows.Count)
        {
            window = _displayedWindows[_selectedIndex];
            return true;
        }

        window = null!;
        return false;
    }

    private void MenuCurrentMonitor_Click(object sender, RoutedEventArgs e)
    {
        _currentMonitorOnly = MenuCurrentMonitorItem.IsChecked;
        SyncHeaderToggleStates();
        _selectedIndex = 0;
        ApplyFilter();
    }

    private void MenuGridLayout_Click(object sender, RoutedEventArgs e)
    {
        _settings.Layout = MenuGridLayoutItem.IsChecked
            ? TaskSwitcherLayout.Grid
            : TaskSwitcherLayout.List;
        _saveSettings();
        SyncHeaderToggleStates();
        ApplyFilter();
    }

    private void ToggleLayout()
    {
        _settings.Layout = _settings.Layout == TaskSwitcherLayout.Grid
            ? TaskSwitcherLayout.List
            : TaskSwitcherLayout.Grid;
        _saveSettings();
        SyncHeaderToggleStates();
        ApplyFilter();
    }

    private void MenuGroupByApp_Click(object sender, RoutedEventArgs e) => ToggleGroupByApp();

    private void MenuShowRecent_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowClosedRecent = MenuShowRecentItem.IsChecked;
        _saveSettings();
        SyncHeaderToggleStates();
        RebuildClosedDock();
    }

    private void MenuReplaceAltTab_Click(object sender, RoutedEventArgs e)
    {
        _settings.ReplaceAltTab = MenuReplaceAltTabItem.IsChecked;
        _saveSettings();
        SyncHeaderToggleStates();
    }

    private void MenuReplaceWinTab_Click(object sender, RoutedEventArgs e)
    {
        _settings.ReplaceWinTab = MenuReplaceWinTabItem.IsChecked;
        _saveSettings();
        SyncHeaderToggleStates();
    }

    private void ToggleGroupByApp()
    {
        _settings.GroupByApp = !_settings.GroupByApp;
        _saveSettings();
        SyncHeaderToggleStates();
        ApplyFilter();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        ReloadWindows();
        RebuildClosedDock();
    }
}
