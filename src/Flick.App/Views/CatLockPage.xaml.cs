using Flick.App.Services;
using Flick.Core.CatLock;
using Flick.Core.Keyboard;
using Flick.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.UI;

namespace Flick.App.Views;

public sealed record CatLogItemView(string DisplayText, Brush Brush);

public sealed record CatAttackHistoryView(
    string Reason,
    string TimeSummary,
    string KeysText,
    string SeverityLabel);

public sealed partial class CatLockPage : Page
{
    private readonly DispatcherTimer _telemetryTimer;
    private bool _loading;

    public CatLockPage()
    {
        _loading = true;
        InitializeComponent();
        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _telemetryTimer.Tick += (_, _) => UpdateTelemetry();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadFromSettings();
        RefreshLogs();
        RefreshAnalytics();

        App.Engine.CatLock.LockStateChanged += OnLockStateChanged;
        App.Engine.CatLock.AnalyticsChanged += OnAnalyticsChanged;
        App.Engine.CatLock.ActivityLogs.CollectionChanged += OnLogsCollectionChanged;
        _telemetryTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _telemetryTimer.Stop();
        App.Engine.CatLock.LockStateChanged -= OnLockStateChanged;
        App.Engine.CatLock.AnalyticsChanged -= OnAnalyticsChanged;
        App.Engine.CatLock.ActivityLogs.CollectionChanged -= OnLogsCollectionChanged;
    }

    private void OnLockStateChanged(bool isLocked, string reason)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            StatusBadgeText.Text = isLocked ? "Cat Mode Active" : "Monitoring Keyboard";
            UpdateTelemetry();
        });
    }

    private void OnAnalyticsChanged()
    {
        DispatcherQueue.TryEnqueue(RefreshAnalytics);
    }

    private void OnLogsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(RefreshLogs);
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = App.Engine.Profile.Settings.CatLock;

        CatLockEnabledToggle.IsOn = s.Enabled;
        StatusBadgeText.Text = App.Engine.CatLock.IsLocked ? "Cat Mode Active" : (s.Enabled ? "Monitoring Keyboard" : "Paused");

        HeldKeysSlider.Value = Math.Clamp(s.HeldKeysLimit, 2, 10);
        HeldKeysLabel.Text = $"{s.HeldKeysLimit} keys";
        HeldKeysMaxText.Text = $"/ {s.HeldKeysLimit} max";

        ClusterToggle.IsOn = s.ClusterEnabled;
        ClusterCountBox.Value = Math.Clamp(s.ClusterCount, 2, 20);
        ClusterTimeBox.Value = Math.Clamp(s.ClusterTimeMs, 50, 1000);
        ClusterSpeedMaxText.Text = $"/ {s.ClusterCount} in {s.ClusterTimeMs}ms";

        SelectComboByTag(UnlockMethodCombo, s.UnlockMethod.ToString());
        UnlockSequenceBox.Text = string.IsNullOrWhiteSpace(s.UnlockSequence) ? "cat" : s.UnlockSequence;
        ShortcutDisplayText.Text = string.IsNullOrWhiteSpace(s.UnlockShortcut) ? "Ctrl + Shift + U" : s.UnlockShortcut;
        UpdateUnlockMethodVisibility(s.UnlockMethod);

        TimeoutToggle.IsOn = s.TimeoutEnabled;
        AutoTimeoutSlider.Value = Math.Clamp(s.AutoTimeoutSeconds, 5, 60);
        AutoTimeoutLabel.Text = $"{s.AutoTimeoutSeconds}s";

        SelectComboByTag(LockThemeCombo, s.Theme.ToString());
        CinemaHideDelaySlider.Value = Math.Clamp(s.CinemaPillHideDelaySeconds, 0, 15);
        CinemaHideDelayLabel.Text = s.CinemaPillHideDelaySeconds == 0 ? "Always" : $"{s.CinemaPillHideDelaySeconds}s";
        SystemLockToggle.IsOn = s.SystemLock;
        SoundToggle.IsOn = s.SoundEnabled;

        MeowVolSlider.Value = Math.Clamp(s.MeowVolume, 0, 100);
        MeowVolLabel.Text = $"{s.MeowVolume}%";
        ChimeVolSlider.Value = Math.Clamp(s.ChimeVolume, 0, 100);
        ChimeVolLabel.Text = $"{s.ChimeVolume}%";
        TapVolSlider.Value = Math.Clamp(s.TapVolume, 0, 100);
        TapVolLabel.Text = $"{s.TapVolume}%";
        PurrVolSlider.Value = Math.Clamp(s.PurrVolume, 0, 100);
        PurrVolLabel.Text = $"{s.PurrVolume}%";

        VolumeSlidersPanel.Opacity = s.SoundEnabled ? 1.0 : 0.45;
        VolumeSlidersPanel.IsHitTestVisible = s.SoundEnabled;

        _loading = false;
    }

    private void SaveToSettings()
    {
        if (_loading || !IsLoaded) return;
        var s = App.Engine.Profile.Settings.CatLock;

        s.Enabled = CatLockEnabledToggle.IsOn;
        s.HeldKeysLimit = (int)HeldKeysSlider.Value;
        s.ClusterEnabled = ClusterToggle.IsOn;
        s.ClusterCount = double.IsNaN(ClusterCountBox.Value) ? 5 : Math.Clamp((int)ClusterCountBox.Value, 2, 20);
        s.ClusterTimeMs = double.IsNaN(ClusterTimeBox.Value) ? 200 : Math.Clamp((int)ClusterTimeBox.Value, 50, 1000);

        if (UnlockMethodCombo.SelectedItem is ComboBoxItem um && Enum.TryParse<CatLockUnlockMethod>(um.Tag?.ToString(), out var method))
        {
            s.UnlockMethod = method;
        }
        s.UnlockSequence = string.IsNullOrWhiteSpace(UnlockSequenceBox.Text) ? "cat" : UnlockSequenceBox.Text.Trim().ToLowerInvariant();

        s.TimeoutEnabled = TimeoutToggle.IsOn;
        s.AutoTimeoutSeconds = (int)AutoTimeoutSlider.Value;

        if (LockThemeCombo.SelectedItem is ComboBoxItem tm && Enum.TryParse<CatLockTheme>(tm.Tag?.ToString(), out var theme))
        {
            s.Theme = theme;
        }
        s.CinemaPillHideDelaySeconds = (int)CinemaHideDelaySlider.Value;
        CinemaHideDelayLabel.Text = s.CinemaPillHideDelaySeconds == 0 ? "Always" : $"{s.CinemaPillHideDelaySeconds}s";
        s.SystemLock = SystemLockToggle.IsOn;
        s.SoundEnabled = SoundToggle.IsOn;
        s.MeowVolume = (int)MeowVolSlider.Value;
        s.ChimeVolume = (int)ChimeVolSlider.Value;
        s.TapVolume = (int)TapVolSlider.Value;
        s.PurrVolume = (int)PurrVolSlider.Value;

        HeldKeysLabel.Text = $"{s.HeldKeysLimit} keys";
        HeldKeysMaxText.Text = $"/ {s.HeldKeysLimit} max";
        ClusterSpeedMaxText.Text = $"/ {s.ClusterCount} in {s.ClusterTimeMs}ms";
        AutoTimeoutLabel.Text = $"{s.AutoTimeoutSeconds}s";
        MeowVolLabel.Text = $"{s.MeowVolume}%";
        ChimeVolLabel.Text = $"{s.ChimeVolume}%";
        TapVolLabel.Text = $"{s.TapVolume}%";
        PurrVolLabel.Text = $"{s.PurrVolume}%";

        VolumeSlidersPanel.Opacity = s.SoundEnabled ? 1.0 : 0.45;
        VolumeSlidersPanel.IsHitTestVisible = s.SoundEnabled;
        StatusBadgeText.Text = App.Engine.CatLock.IsLocked ? "Cat Mode Active" : (s.Enabled ? "Monitoring Keyboard" : "Paused");
        UpdateUnlockMethodVisibility(s.UnlockMethod);

        App.Engine.SaveProfile();
    }

    private void UpdateUnlockMethodVisibility(CatLockUnlockMethod method)
    {
        SequenceRow.Visibility = method == CatLockUnlockMethod.Sequence ? Visibility.Visible : Visibility.Collapsed;
        ShortcutRow.Visibility = method == CatLockUnlockMethod.Shortcut ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateTelemetry()
    {
        var s = App.Engine.Profile.Settings.CatLock;
        int held = App.Engine.CatLock.HeldKeysCount;
        int heldMax = Math.Max(1, s.HeldKeysLimit);
        HeldKeysValText.Text = held.ToString();
        HeldKeysProgress.Value = Math.Min(100.0, (double)held / heldMax * 100.0);

        int speed = s.ClusterEnabled ? App.Engine.CatLock.GetClusterSpeedCount() : 0;
        int speedMax = Math.Max(1, s.ClusterCount);
        ClusterSpeedValText.Text = speed.ToString();
        ClusterSpeedProgress.Value = Math.Min(100.0, (double)speed / speedMax * 100.0);
    }

    private void RefreshLogs()
    {
        var items = App.Engine.CatLock.ActivityLogs.Select(entry =>
        {
            Brush brush = entry.Kind switch
            {
                "alert" => new SolidColorBrush(Color.FromArgb(255, 248, 113, 113)),
                "success" => new SolidColorBrush(Color.FromArgb(255, 74, 222, 128)),
                "system" => new SolidColorBrush(Color.FromArgb(255, 96, 165, 250)),
                _ => (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            };
            return new CatLogItemView($"[{entry.Timestamp:HH:mm:ss}] {entry.Message}", brush);
        }).ToList();

        ActivityLogList.ItemsSource = items;
    }

    private void RefreshAnalytics()
    {
        var history = App.Engine.Profile.CatAttackHistory;
        int totalAttacks = history.Count;
        int totalKeys = history.Sum(h => h.KeysBlocked);
        int avgSec = totalAttacks > 0 ? (int)Math.Round(history.Average(h => h.DurationSeconds)) : 0;

        StatTotalAttacksText.Text = totalAttacks.ToString();
        StatTotalKeysText.Text = totalKeys.ToString();
        StatAvgDurationText.Text = $"{avgSec}s";

        HistoryEmptyText.Visibility = totalAttacks == 0 ? Visibility.Visible : Visibility.Collapsed;
        AttackHistoryList.ItemsSource = history.Select(h =>
        {
            var localTime = DateTimeOffset.FromUnixTimeMilliseconds(h.TimestampMs).LocalDateTime;
            string severityLabel = h.Severity switch
            {
                CatLockSeverity.TigerMasher => "Tiger Masher 🦁",
                CatLockSeverity.HeavyCat => "Heavy Cat 🐾🐾",
                _ => "Mild Paw 🐾"
            };
            return new CatAttackHistoryView(
                h.Reason,
                $"{localTime:MMM d @ HH:mm} | {h.DurationSeconds}s lock",
                $"{h.KeysBlocked} keys",
                severityLabel);
        }).ToList();
    }

    private void SettingChanged(object sender, RoutedEventArgs e) => SaveToSettings();
    private void Slider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => SaveToSettings();
    private void NumberBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => SaveToSettings();
    private void Combo_SelectionChanged(object sender, SelectionChangedEventArgs e) => SaveToSettings();
    private void UnlockSequenceBox_TextChanged(object sender, TextChangedEventArgs e) => SaveToSettings();

    private void SimulateCatStep_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.TriggerManualLock("Manual \"Simulate Cat Step\" trigger clicked.");

    private void PreviewTheme_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.TriggerManualLock("Theme preview started.");

    private void CinemaMode_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.TriggerManualLock("Cinema Mode session started.", isCinema: true);

    private void CleanerMode_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.TriggerManualLock("Keyboard Cleaner Mode activated.", isCinema: false, isCleaner: true);

    private void ClearLogs_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.ClearLogs();

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.ClearAttackHistory();

    private void TestMeow_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.PlayPreviewMeow((int)MeowVolSlider.Value);

    private void TestChime_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.PlayPreviewChime((int)ChimeVolSlider.Value);

    private void TestTap_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.PlayPreviewTap((int)TapVolSlider.Value);

    private void TestPurr_Click(object sender, RoutedEventArgs e)
        => App.Engine.CatLock.PreviewPurr((int)PurrVolSlider.Value);

    private async void RecordShortcut_Click(object sender, RoutedEventArgs e)
    {
        string captured = string.Empty;
        var promptText = new TextBlock
        {
            Text = "Press keys now (e.g. Ctrl + Shift + U)...",
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 12)
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Record Unlock Shortcut",
            Content = promptText,
            PrimaryButtonText = "Save Shortcut",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false
        };

        // Temporarily intercept global keys via KeyboardChordHook
        App.Engine.SetCatLockShortcutRecorder((vk, isDown, mods) =>
        {
            if (!isDown) return true;
            if (!ChordKeyHelper.IsModifierKey(vk) && mods != ChordModifiers.None)
            {
                string formatted = CatLockDetector.FormatShortcut(mods, vk);
                DispatcherQueue.TryEnqueue(() =>
                {
                    captured = formatted;
                    promptText.Text = formatted;
                    dialog.IsPrimaryButtonEnabled = true;
                });
            }
            return true;
        });

        try
        {
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(captured))
            {
                App.Engine.Profile.Settings.CatLock.UnlockShortcut = captured;
                ShortcutDisplayText.Text = captured;
                App.Engine.CatLock.AddLog($"Registered new unlock shortcut: {captured}", "system");
                App.Engine.SaveProfile();
            }
        }
        finally
        {
            App.Engine.SetCatLockShortcutRecorder(null);
        }
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }
}
