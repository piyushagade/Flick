using System.Diagnostics;
using Flick.App.Localization;
using Flick.App.Services;
using Flick.Core.Localization;
using Flick.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace Flick.App.Views;

public sealed partial class HomePage : Page
{
    private bool _suppressToggle;
    private IReadOnlyList<TouchpadConflict> _detectedConflicts = [];

    private static readonly SolidColorBrush ActiveTintBrush = new(Color.FromArgb(36, 56, 189, 248));
    private static readonly SolidColorBrush ActiveIconBrush = new(Color.FromArgb(255, 96, 205, 255));
    private static readonly SolidColorBrush MutedBadgeBrush = new(Color.FromArgb(28, 255, 255, 255));
    private static readonly SolidColorBrush MutedIconBrush = new(Color.FromArgb(140, 255, 255, 255));

    public HomePage()
    {
        InitializeComponent();
        Loaded += HomePage_Loaded;
        Unloaded += HomePage_Unloaded;
    }

    private void HomePage_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshDashboard();
        App.Engine.ProfileChanged += RefreshDashboard;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    private void HomePage_Unloaded(object sender, RoutedEventArgs e)
    {
        App.Engine.ProfileChanged -= RefreshDashboard;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(string _)
    {
        DispatcherQueue.TryEnqueue(RefreshDashboard);
    }

    private void RefreshDashboard()
    {
        var profile = App.Engine.Profile;
        var s = profile.Settings;

        _suppressToggle = true;
        EngineToggle.IsOn = s.IsEnabled;
        TouchpadQuickToggle.IsOn = s.EnableTouchpadGestures;
        ChordQuickToggle.IsOn = s.EnableKeyboardChords;
        KnockQuickToggle.IsOn = s.EnableKnockDetection;
        EventQuickToggle.IsOn = s.EnableSystemEvents;
        CatLockQuickToggle.IsOn = s.CatLock.Enabled;
        _suppressToggle = false;

        StatusTitleText.Text = s.IsEnabled ? L.T("Home.EngineActive") : L.T("Home.EnginePaused");
        StatusSubtitleText.Text = s.IsEnabled
            ? L.T("Home.ListeningTriggers")
            : L.T("Home.AllPaused");

        int tpRules = profile.Rules.Count(r => r.IsEnabled && r.TriggerType == TriggerType.Gesture && r.InputSource == GestureInputSource.Touchpad);
        int chordRules = profile.Rules.Count(r => r.IsEnabled && r.TriggerType == TriggerType.KeyboardChord);
        int knockRules = profile.Rules.Count(r => r.IsEnabled && r.TriggerType == TriggerType.KnockPattern);
        int eventRules = profile.Rules.Count(r => r.IsEnabled && r.TriggerType == TriggerType.SystemEvent);

        TouchpadSubText.Text = App.Engine.IsTouchpadDetected
            ? L.T("Home.TouchpadSubReady", tpRules)
            : L.T("Home.TouchpadSubCount", tpRules);
        ChordSubText.Text = L.T("Home.ChordsSubCount", chordRules);
        KnockSubText.Text = L.T("Home.KnockSubCount", s.KnockSurfaces.Count, knockRules);
        EventSubText.Text = L.T("Home.EventsSubCount", eventRules);

        bool active = s.IsEnabled;
        TriggerEnginesCard.Opacity = active ? 1.0 : 0.45;
        TouchpadQuickToggle.IsEnabled = active;
        ChordQuickToggle.IsEnabled = active;
        KnockQuickToggle.IsEnabled = active;
        EventQuickToggle.IsEnabled = active;
        CatLockQuickToggle.IsEnabled = active;

        bool tpOn = active && s.EnableTouchpadGestures;
        bool chordOn = active && s.EnableKeyboardChords;
        bool knockOn = active && s.EnableKnockDetection;
        bool eventOn = active && s.EnableSystemEvents;
        bool catLockOn = active && s.CatLock.Enabled;

        TouchpadBadge.Background = tpOn ? ActiveTintBrush : MutedBadgeBrush;
        TouchpadIcon.Foreground = tpOn ? ActiveIconBrush : MutedIconBrush;
        ChordBadge.Background = chordOn ? ActiveTintBrush : MutedBadgeBrush;
        ChordIcon.Foreground = chordOn ? ActiveIconBrush : MutedIconBrush;
        KnockBadge.Background = knockOn ? ActiveTintBrush : MutedBadgeBrush;
        KnockIcon.Foreground = knockOn ? ActiveIconBrush : MutedIconBrush;
        EventBadge.Background = eventOn ? ActiveTintBrush : MutedBadgeBrush;
        EventIcon.Foreground = eventOn ? ActiveIconBrush : MutedIconBrush;
        CatLockBadge.Background = catLockOn ? ActiveTintBrush : MutedBadgeBrush;
        CatLockIcon.Foreground = catLockOn ? ActiveIconBrush : MutedIconBrush;

        RefreshConflicts(profile);
        RefreshMicWarning(profile);
    }

    private void RefreshMicWarning(FlickProfile profile)
    {
        if (!profile.Settings.IsEnabled || !profile.Settings.EnableKnockDetection)
        {
            MicWarningInfoBar.IsOpen = false;
            MicWarningInfoBar.Visibility = Visibility.Collapsed;
            return;
        }

        var status = DevicePrivacyService.GetMicrophoneStatus();
        if (!status.HasCaptureDevice)
        {
            MicWarningInfoBar.Severity = InfoBarSeverity.Warning;
            MicWarningInfoBar.Title = L.T("Home.NoMicTitle");
            MicWarningInfoBar.Message = L.T("Home.NoMicMessage");
            UnmuteMicButton.Visibility = Visibility.Collapsed;
            OpenMicPrivacyButton.Visibility = Visibility.Collapsed;
            MicWarningInfoBar.Visibility = Visibility.Visible;
            MicWarningInfoBar.IsOpen = true;
        }
        else if (status.IsPrivacyDenied)
        {
            MicWarningInfoBar.Severity = InfoBarSeverity.Warning;
            MicWarningInfoBar.Title = L.T("Home.MicAccessDeniedTitle");
            MicWarningInfoBar.Message = L.T("Home.MicAccessDeniedMessage");
            UnmuteMicButton.Visibility = Visibility.Collapsed;
            OpenMicPrivacyButton.Visibility = Visibility.Visible;
            MicWarningInfoBar.Visibility = Visibility.Visible;
            MicWarningInfoBar.IsOpen = true;
        }
        else if (status.IsMuted)
        {
            MicWarningInfoBar.Severity = InfoBarSeverity.Warning;
            MicWarningInfoBar.Title = L.T("Home.MicMutedTitle");
            MicWarningInfoBar.Message = L.T("Home.MicMutedMessage");
            UnmuteMicButton.Visibility = Visibility.Visible;
            OpenMicPrivacyButton.Visibility = Visibility.Collapsed;
            MicWarningInfoBar.Visibility = Visibility.Visible;
            MicWarningInfoBar.IsOpen = true;
        }
        else
        {
            MicWarningInfoBar.IsOpen = false;
            MicWarningInfoBar.Visibility = Visibility.Collapsed;
        }
    }

    private void UnmuteMic_Click(object sender, RoutedEventArgs e)
    {
        _ = DevicePrivacyService.ToggleMicrophoneMute();
        RefreshMicWarning(App.Engine.Profile);
    }

    private async void OpenMicPrivacy_Click(object sender, RoutedEventArgs e)
    {
        _ = await Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-microphone"));
    }

    private void RefreshConflicts(FlickProfile profile)
    {
        _detectedConflicts = TouchpadConflictService.DetectConflicts(profile);
        if (_detectedConflicts.Count > 0)
        {
            string items = string.Join(", ", _detectedConflicts.Select(c =>
                $"{c.FriendlyName} ({c.ValueName}={c.DisplayValue})"));
            bool hasPanConflict = _detectedConflicts.Any(c =>
                string.Equals(c.ValueName, "PanEnabled", StringComparison.Ordinal));
            ConflictInfoBar.Severity = InfoBarSeverity.Warning;
            ConflictInfoBar.Title = L.T("Home.ConflictTitle");
            ConflictInfoBar.Message = hasPanConflict
                ? L.T("Home.ConflictMessageWithPan", items)
                : L.T("Home.ConflictMessage", items);
            if (hasPanConflict)
            {
                PanTipRecommendedText.Text = L.T("Home.ConflictPanTipRecommended");
                PanTipAlternativeText.Text = L.T("Home.ConflictPanTipAlternative");
                PanConflictTipPanel.Visibility = Visibility.Visible;
            }
            else
            {
                PanConflictTipPanel.Visibility = Visibility.Collapsed;
            }
            FixConflictsButton.Visibility = Visibility.Visible;
            SignOutButton.Visibility = Visibility.Collapsed;
            ConflictInfoBar.Visibility = Visibility.Visible;
            ConflictInfoBar.IsOpen = true;
        }
        else
        {
            ConflictInfoBar.IsOpen = false;
            ConflictInfoBar.Visibility = Visibility.Collapsed;
        }
    }

    private async void FixConflicts_Click(object sender, RoutedEventArgs e)
    {
        if (_detectedConflicts.Count == 0) return;

        string listText = string.Join("\n", _detectedConflicts.Select(c =>
            $"• {c.FriendlyName} ({c.ValueName}: {c.DisplayValue} → 0)"));
        bool hasPanConflict = _detectedConflicts.Any(c =>
            string.Equals(c.ValueName, "PanEnabled", StringComparison.Ordinal));
        string dialogBody = L.T("Home.ConflictDialogContent", TouchpadConflictService.PrecisionTouchpadKeyPath, listText);
        if (hasPanConflict)
        {
            dialogBody += "\n\n" + L.T("Home.ConflictDialogPanNote");
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L.T("Home.ConflictDialogTitle"),
            Content = new TextBlock
            {
                Text = dialogBody,
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = L.T("Home.ConflictDialogPrimary"),
            CloseButtonText = L.T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        bool needsSignOut = _detectedConflicts.Any(c =>
            c.ValueName.StartsWith("ThreeFinger", StringComparison.Ordinal) ||
            c.ValueName.StartsWith("FourFinger", StringComparison.Ordinal));

        if (TouchpadConflictService.DisableConflicts(_detectedConflicts))
        {
            _detectedConflicts = [];
            PanConflictTipPanel.Visibility = Visibility.Collapsed;
            FixConflictsButton.Visibility = Visibility.Collapsed;
            if (needsSignOut)
            {
                ConflictInfoBar.Severity = InfoBarSeverity.Warning;
                ConflictInfoBar.Title = L.T("Home.ConflictSignOutTitle");
                ConflictInfoBar.Message = L.T("Home.ConflictSignOutMessage");
                SignOutButton.Visibility = Visibility.Visible;
            }
            else
            {
                ConflictInfoBar.Severity = InfoBarSeverity.Success;
                ConflictInfoBar.Title = L.T("Home.ConflictDisabledTitle");
                ConflictInfoBar.Message = L.T("Home.ConflictDisabledMessage");
                SignOutButton.Visibility = Visibility.Collapsed;
            }
            ConflictInfoBar.Visibility = Visibility.Visible;
            ConflictInfoBar.IsOpen = true;
        }
        else
        {
            ConflictInfoBar.Severity = InfoBarSeverity.Error;
            ConflictInfoBar.Title = L.T("Home.ConflictErrorTitle");
            ConflictInfoBar.Message = L.T("Home.ConflictErrorMessage");
            ConflictInfoBar.Visibility = Visibility.Visible;
            ConflictInfoBar.IsOpen = true;
        }
    }

    private async void SignOutNow_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L.T("Home.SignOutDialogTitle"),
            Content = new TextBlock
            {
                Text = L.T("Home.SignOutDialogContent"),
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = L.T("Home.SignOutDialogPrimary"),
            CloseButtonText = L.T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Close
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Process.Start(new ProcessStartInfo("shutdown", "/l") { CreateNoWindow = true, UseShellExecute = false });
        }
    }

    private async void OpenTouchpadSettings_Click(object sender, RoutedEventArgs e)
    {
        _ = await Launcher.LaunchUriAsync(new Uri("ms-settings:devices-touchpad"));
    }

    private void EngineToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressToggle) return;
        App.Engine.Profile.Settings.IsEnabled = EngineToggle.IsOn;
        App.Engine.SaveProfile();
    }

    private void TriggerQuickToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressToggle) return;
        var s = App.Engine.Profile.Settings;
        s.EnableTouchpadGestures = TouchpadQuickToggle.IsOn;
        s.EnableKeyboardChords = ChordQuickToggle.IsOn;
        s.EnableKnockDetection = KnockQuickToggle.IsOn;
        s.EnableSystemEvents = EventQuickToggle.IsOn;
        s.CatLock.Enabled = CatLockQuickToggle.IsOn;
        App.Engine.SaveProfile();
    }
}
