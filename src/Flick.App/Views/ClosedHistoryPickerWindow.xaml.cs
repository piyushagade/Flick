using System.Collections.Concurrent;
using Flick.App.Services;
using Flick.Core.History;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using WinRT.Interop;

namespace Flick.App.Views;

public sealed partial class ClosedHistoryPickerWindow : Window
{
    private const double PickerWidthDip = 550;

    private static readonly SolidColorBrush AppIconBrush = new(Color.FromArgb(255, 59, 130, 246));
    private static readonly SolidColorBrush FolderIconBrush = new(Color.FromArgb(255, 245, 158, 11));
    private static readonly SolidColorBrush TransparentBrush = new(Color.FromArgb(0, 0, 0, 0));
    private static readonly SolidColorBrush SelectedRowBrush = new(Color.FromArgb(28, 255, 255, 255));
    private static readonly SolidColorBrush SelectedBorderBrush = new(Color.FromArgb(90, 96, 165, 250));

    private static readonly ConcurrentDictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly ClosedHistoryService _historyService;
    private ClosedEntryKind? _activeFilter;
    private IReadOnlyList<ClosedHistoryEntry> _visibleEntries = [];
    private int _selectedIndex;

    public ClosedHistoryPickerWindow(ClosedHistoryService historyService)
    {
        _historyService = historyService;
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

    public void ShowCentered()
    {
        _selectedIndex = 0;
        SearchBox.Text = string.Empty;
        RefreshList();
        ResizeAndCenter();

        nint hwnd = WindowNative.GetWindowHandle(this);
        AppWindow.Show();
        Activate();
        NativeMethods.SetForegroundWindow(hwnd);
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void ResizeAndCenter()
    {
        nint hwnd = WindowNative.GetWindowHandle(this);
        uint dpi = NativeMethods.GetDpiForWindow(hwnd);
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;

        RootBorder.Measure(new Windows.Foundation.Size(PickerWidthDip, 640));
        double measuredHeight = Math.Ceiling(RootBorder.DesiredSize.Height) + 12;
        double estimatedHeight = _visibleEntries.Count == 0
            ? 200
            : 118 + Math.Min(_visibleEntries.Count, 10) * 38;
        double heightDip = Math.Clamp(Math.Max(measuredHeight, estimatedHeight), 160, 580);

        int widthPx = (int)Math.Ceiling(PickerWidthDip * scale);
        int heightPx = (int)Math.Ceiling(heightDip * scale);

        NativeMethods.GetCursorPos(out var cursorPt);
        var display = DisplayArea.GetFromPoint(new PointInt32(cursorPt.X, cursorPt.Y), DisplayAreaFallback.Primary);
        var work = display.WorkArea;

        int x = work.X + (work.Width - widthPx) / 2;
        int y = work.Y + (work.Height - heightPx) / 2;

        AppWindow.MoveAndResize(new RectInt32(x, y, widthPx, heightPx));
    }

    private void RefreshList()
    {
        var all = _historyService.Store.GetRecent(_activeFilter);
        string query = SearchBox.Text?.Trim() ?? string.Empty;

        var filtered = string.IsNullOrEmpty(query)
            ? all
            : all.Where(e =>
                    e.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    e.WindowTitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    e.TargetPath.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();

        _visibleEntries = filtered;
        if (_visibleEntries.Count == 0)
        {
            _selectedIndex = -1;
        }
        else
        {
            _selectedIndex = Math.Clamp(_selectedIndex, 0, _visibleEntries.Count - 1);
        }

        CountBadgeText.Text = filtered.Count.ToString();
        ClearButton.IsEnabled = all.Count > 0;

        ReopenAllButton.IsEnabled = all.Count > 1;
        if (all.Count <= 1)
        {
            ToolTipService.SetToolTip(ReopenAllButton, "Reopen multiple closed items (requires 2+)");
        }
        else if (all.Count == 2)
        {
            ToolTipService.SetToolTip(ReopenAllButton, "Reopen last 2 closed items");
        }
        else
        {
            ToolTipService.SetToolTip(ReopenAllButton, "Reopen last 3 closed items");
        }

        ItemsHost.Children.Clear();
        EmptyStatePanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < filtered.Count; i++)
        {
            ItemsHost.Children.Add(BuildEntryRow(filtered[i], i));
        }

        if (AppWindow.IsVisible)
        {
            ResizeAndCenter();
        }
    }

    private Border BuildEntryRow(ClosedHistoryEntry entry, int index)
    {
        bool isApp = entry.Kind == ClosedEntryKind.App;
        bool isSelected = index == _selectedIndex;

        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Number badge (1-9)
        var badge = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            Background = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"],
            VerticalAlignment = VerticalAlignment.Center
        };
        if (index < 9)
        {
            badge.Child = new TextBlock
            {
                Text = (index + 1).ToString(),
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            };
        }
        Grid.SetColumn(badge, 0);
        grid.Children.Add(badge);

        // Real app/folder icon with FontIcon fallback
        var iconContainer = new Grid { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
        var fallbackIcon = new FontIcon
        {
            Glyph = isApp ? "\uE737" : "\uE8B7",
            FontSize = 16,
            Foreground = isApp ? AppIconBrush : FolderIconBrush,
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
        _ = LoadEntryIconAsync(entry, realImage, fallbackIcon);

        Grid.SetColumn(iconContainer, 1);
        grid.Children.Add(iconContainer);

        // Single-line compact title + muted subtitle
        var textRow = new Grid { ColumnSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        textRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        textRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var titleBlock = new TextBlock
        {
            Text = entry.DisplayName,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 180,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        Grid.SetColumn(titleBlock, 0);
        textRow.Children.Add(titleBlock);

        string subtitle = BuildCleanSubtitle(entry);
        if (!string.IsNullOrWhiteSpace(subtitle) &&
            !string.Equals(subtitle, entry.DisplayName, StringComparison.OrdinalIgnoreCase))
        {
            var subBlock = new TextBlock
            {
                Text = $"—  {subtitle}",
                FontSize = 12,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1
            };
            Grid.SetColumn(subBlock, 1);
            textRow.Children.Add(subBlock);
        }
        Grid.SetColumn(textRow, 2);
        grid.Children.Add(textRow);

        // Relative time
        var timeText = new TextBlock
        {
            Text = FormatRelativeTime(entry.ClosedAtUtc),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"],
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(timeText, 3);
        grid.Children.Add(timeText);

        // Dismiss button
        var dismissBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE711", FontSize = 10 },
            Padding = new Thickness(5),
            MinWidth = 0,
            MinHeight = 0,
            CornerRadius = new CornerRadius(5),
            Background = TransparentBrush,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.55
        };
        ToolTipService.SetToolTip(dismissBtn, "Remove from history");
        dismissBtn.Click += (_, e) =>
        {
            _historyService.Store.RemoveById(entry.Id);
            RefreshList();
        };
        Grid.SetColumn(dismissBtn, 4);
        grid.Children.Add(dismissBtn);

        var clickBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = TransparentBrush,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 5, 6, 5),
            MinHeight = 0,
            CornerRadius = new CornerRadius(8),
            Content = grid
        };
        clickBtn.Click += (_, _) => RestoreAndHide(entry.Id);

        var wrapper = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = isSelected ? SelectedRowBrush : TransparentBrush,
            BorderBrush = isSelected ? SelectedBorderBrush : TransparentBrush,
            BorderThickness = new Thickness(1),
            Child = clickBtn
        };

        return wrapper;
    }

    private async Task LoadEntryIconAsync(ClosedHistoryEntry entry, Image targetImage, FontIcon fallbackIcon)
    {
        if (IconCache.TryGetValue(entry.TargetPath, out var cached))
        {
            if (cached is not null)
            {
                targetImage.Source = cached;
                targetImage.Visibility = Visibility.Visible;
                fallbackIcon.Visibility = Visibility.Collapsed;
            }
            return;
        }

        try
        {
            StorageItemThumbnail? thumb = null;
            if (entry.Kind == ClosedEntryKind.Folder)
            {
                if (Directory.Exists(entry.TargetPath))
                {
                    var folder = await StorageFolder.GetFolderFromPathAsync(entry.TargetPath);
                    thumb = await folder.GetThumbnailAsync(ThumbnailMode.SingleItem, 32);
                }
            }
            else if (File.Exists(entry.TargetPath))
            {
                var file = await StorageFile.GetFileFromPathAsync(entry.TargetPath);
                thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 32);
            }

            if (thumb is not null)
            {
                using (thumb)
                {
                    var bmp = new BitmapImage();
                    await bmp.SetSourceAsync(thumb);
                    IconCache[entry.TargetPath] = bmp;
                    targetImage.Source = bmp;
                    targetImage.Visibility = Visibility.Visible;
                    fallbackIcon.Visibility = Visibility.Collapsed;
                    return;
                }
            }
        }
        catch
        {
            // Keep FontIcon fallback on thumbnail error.
        }

        IconCache.TryAdd(entry.TargetPath, null);
    }

    private static string BuildCleanSubtitle(ClosedHistoryEntry entry)
    {
        if (entry.Kind == ClosedEntryKind.Folder)
        {
            return entry.TargetPath;
        }

        string title = !string.IsNullOrWhiteSpace(entry.WindowTitle)
            ? entry.WindowTitle
            : entry.TargetPath;

        if (!string.IsNullOrWhiteSpace(entry.Arguments))
        {
            string args = entry.Arguments.Trim();
            bool isInternalFlag =
                args.StartsWith("-", StringComparison.Ordinal) ||
                args.StartsWith("/", StringComparison.Ordinal) ||
                args.Contains("AppData", StringComparison.OrdinalIgnoreCase);

            if (!isInternalFlag && args.Length <= 48)
            {
                return $"{title}  •  {args}";
            }
        }

        return title;
    }

    private void UpdateSelectionVisuals()
    {
        for (int i = 0; i < ItemsHost.Children.Count; i++)
        {
            if (ItemsHost.Children[i] is Border wrapper)
            {
                bool isSelected = i == _selectedIndex;
                wrapper.Background = isSelected ? SelectedRowBrush : TransparentBrush;
                wrapper.BorderBrush = isSelected ? SelectedBorderBrush : TransparentBrush;
            }
        }

        if (_selectedIndex >= 0 && _selectedIndex < ItemsHost.Children.Count)
        {
            ItemsHost.Children[_selectedIndex].StartBringIntoView();
        }
    }

    private void RestoreAndHide(string id)
    {
        AppWindow.Hide();
        _ = _historyService.RestoreEntry(id);
    }

    private static string FormatRelativeTime(DateTimeOffset utcTime)
    {
        var elapsed = DateTimeOffset.UtcNow - utcTime;
        if (elapsed.TotalSeconds < 60) return $"{Math.Max(1, (int)elapsed.TotalSeconds)}s ago";
        if (elapsed.TotalMinutes < 60) return $"{(int)elapsed.TotalMinutes}m ago";
        if (elapsed.TotalHours < 24) return $"{(int)elapsed.TotalHours}h ago";
        return $"{(int)elapsed.TotalDays}d ago";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _selectedIndex = 0;
        RefreshList();
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Down && _visibleEntries.Count > 0)
        {
            e.Handled = true;
            _selectedIndex = (_selectedIndex + 1) % _visibleEntries.Count;
            UpdateSelectionVisuals();
        }
        else if (e.Key == VirtualKey.Up && _visibleEntries.Count > 0)
        {
            e.Handled = true;
            _selectedIndex = (_selectedIndex - 1 + _visibleEntries.Count) % _visibleEntries.Count;
            UpdateSelectionVisuals();
        }
        else if (e.Key == VirtualKey.Enter && _selectedIndex >= 0 && _selectedIndex < _visibleEntries.Count)
        {
            e.Handled = true;
            RestoreAndHide(_visibleEntries[_selectedIndex].Id);
        }
        else if (e.Key == VirtualKey.Delete && string.IsNullOrEmpty(SearchBox.Text) &&
                 _selectedIndex >= 0 && _selectedIndex < _visibleEntries.Count)
        {
            e.Handled = true;
            _historyService.Store.RemoveById(_visibleEntries[_selectedIndex].Id);
            RefreshList();
        }
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            AppWindow.Hide();
            return;
        }

        bool ctrlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);

        if (ctrlDown && e.Key is >= VirtualKey.Number1 and <= VirtualKey.Number9)
        {
            int idx = (int)e.Key - (int)VirtualKey.Number1;
            if (idx < _visibleEntries.Count)
            {
                e.Handled = true;
                RestoreAndHide(_visibleEntries[idx].Id);
            }
        }
    }

    private void FilterBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not string tag) return;

        _activeFilter = tag switch
        {
            "Apps" => ClosedEntryKind.App,
            "Folders" => ClosedEntryKind.Folder,
            _ => null
        };

        FilterAllBtn.IsChecked = _activeFilter is null;
        FilterAppsBtn.IsChecked = _activeFilter == ClosedEntryKind.App;
        FilterFoldersBtn.IsChecked = _activeFilter == ClosedEntryKind.Folder;
        _selectedIndex = 0;
        RefreshList();
    }

    private void ReopenAll_Click(object sender, RoutedEventArgs e)
    {
        AppWindow.Hide();
        _ = _historyService.RestoreBatch(3, _activeFilter);
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _historyService.Store.Clear();
        RefreshList();
    }
}
