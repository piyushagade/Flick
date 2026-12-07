using Flick.App.Localization;
using Flick.App.Services;
using Flick.Core.Knock;
using Flick.Core.Localization;
using Flick.Core.Models;
using Flick.Core.Storage;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Flick.App.Views;

public sealed record SurfaceRowViewModel(string Id, string Name, string SampleCountText);

public sealed partial class SettingsPage : Page
{
    private bool _loading;
    private bool _isCalibrating;
    private bool _isTestingSurface;
    private readonly List<float[]> _calSamples = [];

    public SettingsPage()
    {
        _loading = true;
        InitializeComponent();
        Loaded += SettingsPage_Loaded;
        Unloaded += SettingsPage_Unloaded;
    }

    private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        LoadFromSettings();
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    private void SettingsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        StopKnockCapture();
    }

    private void OnLanguageChanged(string _)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_loading && IsLoaded)
            {
                LoadFromSettings();
            }
        });
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = App.Engine.Profile.Settings;

        LanguageCombo.Items.Clear();
        foreach (var lang in LocalizationService.Instance.SupportedLanguages)
        {
            LanguageCombo.Items.Add(new ComboBoxItem { Content = lang.DisplayName, Tag = lang.Code });
        }
        SelectComboByTag(LanguageCombo, LocalizationService.Instance.NormalizeLanguageCode(s.Language));

        SelectComboByTag(ThemeCombo, s.ThemePreference);
        StartupToggle.IsOn = s.StartWithWindows;
        AdminToggle.IsOn = s.RunAsAdministrator;
        UpdateElevationUi();
        MinimizeTrayToggle.IsOn = s.MinimizeToTray;
        FullscreenPauseToggle.IsOn = s.AutoPauseOnFullscreen;
        TextExpansionToggle.IsOn = s.EnableTextExpansion;
        ReplaceAltTabToggle.IsOn = s.TaskSwitcher.ReplaceAltTab;
        ReplaceWinTabToggle.IsOn = s.TaskSwitcher.ReplaceWinTab;
        GroupWindowsByAppToggle.IsOn = s.TaskSwitcher.GroupByApp;
        TaskSwitcherAnimationsToggle.IsOn = s.TaskSwitcher.EnableAnimations;
        TaskSwitcherAliasesBox.Text = FormatAliasesText(s.TaskSwitcher.AppAliases);

        SelectComboByTag(TriggerButtonCombo, s.TriggerButton.ToString());
        SelectComboByTag(WindowTargetCombo, s.WindowTarget.ToString());
        MinLengthSlider.Value = s.MinimumStrokeLength;
        MinLengthLabel.Text = $"{s.MinimumStrokeLength:0} px";

        ThresholdSlider.Value = s.RecognitionThreshold * 100.0;
        ThresholdLabel.Text = $"{s.RecognitionThreshold:P0}";

        TouchpadToggle.IsOn = s.EnableTouchpadGestures;
        TouchpadSwipeSlider.Value = s.TouchpadMinSwipeDistance * 100.0;
        TouchpadSwipeLabel.Text = $"{s.TouchpadMinSwipeDistance:P0}";

        KnockToggle.IsOn = s.EnableKnockDetection;
        KnockSensitivitySlider.Value = s.KnockSensitivity * 100.0;
        KnockSensitivityLabel.Text = $"{s.KnockSensitivity:P0}";

        KnockMicCombo.Items.Clear();
        KnockMicCombo.Items.Add(new ComboBoxItem { Content = L.T("Settings.DefaultMic"), Tag = "" });
        foreach (string mic in KnockAudioService.GetAvailableMicrophones())
        {
            KnockMicCombo.Items.Add(new ComboBoxItem { Content = mic, Tag = mic });
        }
        SelectComboByTag(KnockMicCombo, s.KnockMicrophoneName ?? "");

        ShowTrailToggle.IsOn = s.ShowTrailOverlay;
        ShowHudPillToggle.IsOn = s.ShowActionHudPill;
        SelectComboByTag(TrailColorCombo, s.TrailColorHex);
        ThicknessSlider.Value = s.TrailThickness;
        ThicknessLabel.Text = $"{s.TrailThickness:0.0} px";

        ShowRippleToggle.IsOn = s.ShowRippleEffect;
        RippleRadiusSlider.Value = s.RippleRadius;
        RippleRadiusLabel.Text = $"{s.RippleRadius:0} px";
        RippleThicknessSlider.Value = s.RippleThickness;
        RippleThicknessLabel.Text = $"{s.RippleThickness:0} px";
        RippleSpeedSlider.Value = s.RippleSpeed;
        RippleSpeedLabel.Text = $"{s.RippleSpeed:0.0}×";

        SelectComboByTag(SneakBorderStyleCombo, s.SneakBorderStyle.ToString());
        SneakAnimateBorderToggle.IsOn = s.SneakAnimateBorder;
        SelectComboByTag(SneakBorderColorCombo, s.SneakBorderColorHex);
        SneakBorderThicknessSlider.Value = s.SneakBorderThickness;
        SneakBorderThicknessLabel.Text = $"{s.SneakBorderThickness:0.0} px";
        SneakSizeSlider.Value = s.SneakDefaultDiameter;
        SneakSizeLabel.Text = $"{s.SneakDefaultDiameter} px";
        SneakOpacitySlider.Value = s.SneakOpacity * 100.0;
        SneakOpacityLabel.Text = $"{s.SneakOpacity:P0}";
        SneakFadeWidthSlider.Value = s.SneakFadeWidth * 100.0;
        SneakFadeWidthLabel.Text = $"{s.SneakFadeWidth:P0}";
        SelectComboByTag(SneakPillPosCombo, s.SneakPillPosition.ToString());
        SelectComboByTag(SneakPillStyleCombo, s.SneakPillStyle.ToString());
        SneakHideFromCaptureToggle.IsOn = s.SneakHideFromCapture;

        IgnoredAppsBox.Text = string.Join(", ", s.IgnoredProcesses);
        ClosedBlacklistBox.Text = string.Join(", ", s.ClosedHistoryBlacklist);
        RefreshSurfacesList();
        _loading = false;
    }

    private void RefreshSurfacesList()
    {
        var surfaces = App.Engine.Profile.Settings.KnockSurfaces;
        CalibratedSurfacesList.ItemsSource = surfaces
            .Select(s => new SurfaceRowViewModel(s.Id, s.Name, L.T("Settings.CalSamplesCount", s.SampleFeatures.Count)))
            .ToList();
    }

    private void StopKnockCapture()
    {
        if (!_isCalibrating && !_isTestingSurface) return;
        _isCalibrating = false;
        _isTestingSurface = false;
        App.Engine.EndKnockRecording();
        CalibrateSurfaceBtn.Content = L.T("Settings.CalibrateBtn");
        TestSurfaceBtn.Content = L.T("Settings.TestDetectionBtn");
    }

    private async void CalibrateSurfaceBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isCalibrating)
        {
            StopKnockCapture();
            CalStatusText.Text = L.T("Settings.CalStatusCancelled");
            return;
        }

        string surfName = string.IsNullOrWhiteSpace(CalSurfaceNameCombo.Text)
            ? L.T("Settings.CustomSurface")
            : CalSurfaceNameCombo.Text.Trim();

        await ShowCalibrationDialogAsync(surfName, append: false);
    }

    private async void AddSurfaceSamples_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var surf = App.Engine.Profile.Settings.KnockSurfaces.FirstOrDefault(s => s.Id == id);
        if (surf is null) return;

        CalSurfaceNameCombo.Text = surf.Name;
        await ShowCalibrationDialogAsync(surf.Name, append: true);
    }

    private async void CalibrateSurfaceItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var surf = App.Engine.Profile.Settings.KnockSurfaces.FirstOrDefault(s => s.Id == id);
        if (surf is null) return;

        CalSurfaceNameCombo.Text = surf.Name;
        await ShowCalibrationDialogAsync(surf.Name, append: false);
    }

    private async Task ShowCalibrationDialogAsync(string surfName, bool append)
    {
        StopKnockCapture();
        _isCalibrating = true;
        _calSamples.Clear();
        CalStatusText.Text = L.T("Settings.CalStatusRecording", surfName, 0);

        var accentBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var secondaryBrush = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        var cardBg = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
        var borderBrush = (Brush)Application.Current.Resources["ControlStrokeColorDefaultBrush"];

        var subtitle = new TextBlock
        {
            Text = append
                ? $"Knock 5 more times on \"{surfName}\" (try varying spot or force slightly)."
                : $"Knock 5 times on \"{surfName}\" at a steady pace.",
            Style = (Style)Application.Current.Resources["BodyTextBlockStyle"],
            Foreground = secondaryBrush,
            TextWrapping = TextWrapping.Wrap
        };

        var dotsGrid = new Grid { ColumnSpacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
        var dotBorders = new Border[5];
        var dotLabels = new TextBlock[5];
        var dotChecks = new FontIcon[5];

        for (int i = 0; i < 5; i++)
        {
            dotsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = $"{i + 1}",
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = secondaryBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var check = new FontIcon
            {
                Glyph = "\uE73E",
                FontSize = 14,
                Foreground = new SolidColorBrush(Colors.White),
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var inner = new Grid();
            inner.Children.Add(label);
            inner.Children.Add(check);

            var circle = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(20),
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(2),
                Background = new SolidColorBrush(Colors.Transparent),
                Child = inner
            };

            Grid.SetColumn(circle, i);
            dotsGrid.Children.Add(circle);
            dotBorders[i] = circle;
            dotLabels[i] = label;
            dotChecks[i] = check;
        }

        var progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 5,
            Value = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var counterText = new TextBlock
        {
            Text = "0 of 5 knocks captured",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = secondaryBrush,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 16, 18, 16),
            Background = cardBg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 14,
                Children = { dotsGrid, progressBar, counterText }
            }
        };

        var root = new StackPanel
        {
            Width = 380,
            Spacing = 14,
            Children = { subtitle, card }
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = append ? $"Add 5 Samples • {surfName}" : $"Calibrate • {surfName}",
            Content = root,
            CloseButtonText = L.T("Common.Cancel")
        };

        bool completed = false;
        dialog.Closed += (_, _) =>
        {
            if (!completed)
            {
                StopKnockCapture();
                CalStatusText.Text = L.T("Settings.CalStatusCancelled");
            }
        };

        App.Engine.BeginKnockRecording(ev =>
        {
            _calSamples.Add(ev.Features);
            int count = _calSamples.Count;
            DispatcherQueue.TryEnqueue(async () =>
            {
                if (!_isCalibrating) return;

                int clamped = Math.Clamp(count, 0, 5);
                progressBar.Value = clamped;
                for (int i = 0; i < clamped; i++)
                {
                    dotBorders[i].Background = accentBrush;
                    dotBorders[i].BorderBrush = accentBrush;
                    dotLabels[i].Visibility = Visibility.Collapsed;
                    dotChecks[i].Visibility = Visibility.Visible;
                }

                if (count < 5)
                {
                    counterText.Text = $"{count} of 5 knocks captured";
                    CalStatusText.Text = L.T("Settings.CalStatusRecording", surfName, count);
                    return;
                }

                completed = true;
                StopKnockCapture();
                var surfaces = App.Engine.Profile.Settings.KnockSurfaces;
                var existing = surfaces.FirstOrDefault(s => string.Equals(s.Name, surfName, StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    existing = new KnockSurfaceProfile { Name = surfName };
                    surfaces.Add(existing);
                }

                if (append)
                {
                    existing.SampleFeatures.AddRange(_calSamples);
                }
                else
                {
                    existing.SampleFeatures = [.. _calSamples];
                }

                App.Engine.SaveProfile();
                RefreshSurfacesList();
                CalStatusText.Text = L.T("Settings.CalStatusDone", surfName);
                counterText.Text = "5 of 5 knocks captured — Saved!";

                await Task.Delay(550);
                dialog.Hide();
            });
        });

        await dialog.ShowAsync();
    }

    private async void TestSurfaceBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isTestingSurface)
        {
            StopKnockCapture();
            CalStatusText.Text = L.T("Settings.CalStatusTestStopped");
            return;
        }

        if (App.Engine.Profile.Settings.KnockSurfaces.Count == 0)
        {
            CalStatusText.Text = L.T("Settings.CalStatusNeedSurface");
            return;
        }

        await ShowTestDetectionDialogAsync();
    }

    private async Task ShowTestDetectionDialogAsync()
    {
        StopKnockCapture();
        _isTestingSurface = true;
        CalStatusText.Text = L.T("Settings.CalStatusListening");

        var accentBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var secondaryBrush = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        var cardBg = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
        var borderBrush = (Brush)Application.Current.Resources["ControlStrokeColorDefaultBrush"];

        var subtitle = new TextBlock
        {
            Text = "Knock on any calibrated surface to see live classification.",
            Style = (Style)Application.Current.Resources["BodyTextBlockStyle"],
            Foreground = secondaryBrush,
            TextWrapping = TextWrapping.Wrap
        };

        var micIcon = new FontIcon
        {
            Glyph = "\uE720",
            FontSize = 22,
            Foreground = accentBrush,
            VerticalAlignment = VerticalAlignment.Center
        };

        var detectedTitle = new TextBlock
        {
            Text = "Listening…",
            Style = (Style)Application.Current.Resources["TitleTextBlockStyle"],
            VerticalAlignment = VerticalAlignment.Center
        };

        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Children = { micIcon, detectedTitle }
        };

        var confidenceText = new TextBlock
        {
            Text = "Waiting for a knock",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = secondaryBrush
        };

        var confidenceBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var heroCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 14),
            Background = cardBg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 10,
                Children = { titleRow, confidenceBar, confidenceText }
            }
        };

        var historyHeader = new TextBlock
        {
            Text = "Recent knocks",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = secondaryBrush,
            Visibility = Visibility.Collapsed
        };

        var historyPanel = new StackPanel { Spacing = 4 };

        var root = new StackPanel
        {
            Width = 380,
            Spacing = 12,
            Children = { subtitle, heroCard, historyHeader, historyPanel }
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Test Knock Detection",
            Content = root,
            CloseButtonText = L.T("Settings.StopTestBtn")
        };

        dialog.Closed += (_, _) =>
        {
            StopKnockCapture();
            CalStatusText.Text = L.T("Settings.CalStatusTestStopped");
        };

        App.Engine.BeginKnockRecording(ev =>
        {
            var res = KnockSurfaceClassifier.Classify(ev.Features, App.Engine.Profile.Settings.KnockSurfaces);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isTestingSurface) return;

                string name = res.Surface?.Name ?? "Unrecognized";
                double pct = Math.Round(res.Confidence * 100.0);
                detectedTitle.Text = name;
                confidenceBar.Value = pct;
                confidenceText.Text = res.Surface is not null
                    ? $"Confidence: {res.Confidence:P0}"
                    : $"Below threshold ({res.Confidence:P0})";

                CalStatusText.Text = res.Surface is not null
                    ? L.T("Settings.CalStatusDetected", res.Surface.Name, $"{res.Confidence:P0}")
                    : L.T("Settings.CalStatusUnrecognized", $"{res.Confidence:P0}");

                historyHeader.Visibility = Visibility.Visible;
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var rowName = new TextBlock { Text = name, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };
                var rowConf = new TextBlock { Text = $"{res.Confidence:P0}", Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Foreground = secondaryBrush };
                Grid.SetColumn(rowName, 0);
                Grid.SetColumn(rowConf, 1);
                row.Children.Add(rowName);
                row.Children.Add(rowConf);

                historyPanel.Children.Insert(0, new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 5, 10, 5),
                    Background = cardBg,
                    Child = row
                });
                while (historyPanel.Children.Count > 5)
                {
                    historyPanel.Children.RemoveAt(historyPanel.Children.Count - 1);
                }
            });
        });

        await dialog.ShowAsync();
    }

    private void DeleteSurface_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        App.Engine.Profile.Settings.KnockSurfaces.RemoveAll(s => s.Id == id);
        App.Engine.SaveProfile();
        RefreshSurfacesList();
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private void KnockMicCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        string? selected = (KnockMicCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        App.Engine.Profile.Settings.KnockMicrophoneName = string.IsNullOrWhiteSpace(selected) ? null : selected;
        App.Engine.SaveProfile();
    }

    private void SettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        var s = App.Engine.Profile.Settings;
        s.StartWithWindows = StartupToggle.IsOn;
        s.MinimizeToTray = MinimizeTrayToggle.IsOn;
        s.AutoPauseOnFullscreen = FullscreenPauseToggle.IsOn;
        s.EnableTextExpansion = TextExpansionToggle.IsOn;
        s.TaskSwitcher.ReplaceAltTab = ReplaceAltTabToggle.IsOn;
        s.TaskSwitcher.ReplaceWinTab = ReplaceWinTabToggle.IsOn;
        s.TaskSwitcher.GroupByApp = GroupWindowsByAppToggle.IsOn;
        s.TaskSwitcher.EnableAnimations = TaskSwitcherAnimationsToggle.IsOn;
        s.TaskSwitcher.AppAliases = ParseAliasesText(TaskSwitcherAliasesBox.Text);
        s.EnableTouchpadGestures = TouchpadToggle.IsOn;
        s.EnableKnockDetection = KnockToggle.IsOn;
        s.ShowTrailOverlay = ShowTrailToggle.IsOn;
        s.ShowActionHudPill = ShowHudPillToggle.IsOn;
        s.ShowRippleEffect = ShowRippleToggle.IsOn;
        s.SneakAnimateBorder = SneakAnimateBorderToggle.IsOn;
        s.SneakHideFromCapture = SneakHideFromCaptureToggle.IsOn;
        App.Engine.SaveProfile();
    }

    private void UpdateElevationUi()
    {
        bool isAdmin = ElevationService.IsRunningAsAdministrator();
        RestartAdminBtn.Visibility = !isAdmin ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AdminToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        var s = App.Engine.Profile.Settings;
        s.RunAsAdministrator = AdminToggle.IsOn;
        App.Engine.SaveProfile();
        UpdateElevationUi();

        if (s.RunAsAdministrator && !ElevationService.IsRunningAsAdministrator())
        {
            ElevationService.RestartAsAdministrator();
        }
    }

    private void RestartAdminBtn_Click(object sender, RoutedEventArgs e)
    {
        ElevationService.RestartAsAdministrator();
    }

    private async void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            SuggestedFileName = "flick-profile"
        };
        picker.FileTypeChoices.Add("Flick Profile", [".flick.json", ".json"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        var tempStore = new ProfileStore(file.Path);
        tempStore.Save(App.Engine.Profile);
    }

    private async void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary
        };
        picker.FileTypeFilter.Add(".json");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        var loaded = new ProfileStore(file.Path).Load();
        App.Engine.Profile.Scopes = loaded.Scopes;
        App.Engine.Profile.Gestures = loaded.Gestures;
        App.Engine.Profile.Rules = loaded.Rules;
        App.Engine.Profile.TextExpansions = loaded.TextExpansions;
        App.Engine.Profile.Settings = loaded.Settings;
        App.Engine.SaveProfile();
        LoadFromSettings();
        ((App)Application.Current).ApplyTheme(loaded.Settings.ThemePreference);
        ((App)Application.Current).ApplyLanguage(loaded.Settings.Language);
    }

    private void SliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        var s = App.Engine.Profile.Settings;
        s.MinimumStrokeLength = MinLengthSlider.Value;
        s.RecognitionThreshold = ThresholdSlider.Value / 100.0;
        s.TouchpadMinSwipeDistance = TouchpadSwipeSlider.Value / 100.0;
        s.KnockSensitivity = KnockSensitivitySlider.Value / 100.0;
        s.TrailThickness = ThicknessSlider.Value;
        s.RippleRadius = RippleRadiusSlider.Value;
        s.RippleThickness = RippleThicknessSlider.Value;
        s.RippleSpeed = RippleSpeedSlider.Value;
        s.SneakBorderThickness = SneakBorderThicknessSlider.Value;
        s.SneakDefaultDiameter = (int)Math.Round(SneakSizeSlider.Value);
        s.SneakOpacity = SneakOpacitySlider.Value / 100.0;
        s.SneakFadeWidth = SneakFadeWidthSlider.Value / 100.0;

        MinLengthLabel.Text = $"{s.MinimumStrokeLength:0} px";
        ThresholdLabel.Text = $"{s.RecognitionThreshold:P0}";
        TouchpadSwipeLabel.Text = $"{s.TouchpadMinSwipeDistance:P0}";
        KnockSensitivityLabel.Text = $"{s.KnockSensitivity:P0}";
        ThicknessLabel.Text = $"{s.TrailThickness:0.0} px";
        RippleRadiusLabel.Text = $"{s.RippleRadius:0} px";
        RippleThicknessLabel.Text = $"{s.RippleThickness:0} px";
        RippleSpeedLabel.Text = $"{s.RippleSpeed:0.0}×";
        SneakBorderThicknessLabel.Text = $"{s.SneakBorderThickness:0.0} px";
        SneakSizeLabel.Text = $"{s.SneakDefaultDiameter} px";
        SneakOpacityLabel.Text = $"{s.SneakOpacity:P0}";
        SneakFadeWidthLabel.Text = $"{s.SneakFadeWidth:P0}";

        App.Engine.SaveProfile();
    }

    private void TaskSwitcherAliasesBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Engine.Profile.Settings.TaskSwitcher.AppAliases = ParseAliasesText(TaskSwitcherAliasesBox.Text);
        App.Engine.SaveProfile();
    }

    private static string FormatAliasesText(Dictionary<string, string>? aliases)
    {
        if (aliases is null || aliases.Count == 0) return string.Empty;
        return string.Join(Environment.NewLine, aliases.Select(kv => $"{kv.Key} = {kv.Value}"));
    }

    private static Dictionary<string, string> ParseAliasesText(string? text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) return map;

        foreach (string rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = rawLine.IndexOf('=');
            if (eq <= 0) continue;
            string proc = rawLine[..eq].Trim();
            string aliases = rawLine[(eq + 1)..].Trim();
            if (!string.IsNullOrEmpty(proc) && !string.IsNullOrEmpty(aliases))
            {
                map[proc] = aliases;
            }
        }
        return map;
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LanguageCombo.SelectedItem is not ComboBoxItem item) return;
        string code = item.Tag?.ToString() ?? LocalizationService.DefaultLanguageCode;
        App.Engine.Profile.Settings.Language = code;
        App.Engine.Profile.Settings.HasCompletedLanguageSetup = true;
        App.Engine.SaveProfile();
        ((App)Application.Current).ApplyLanguage(code);
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeCombo.SelectedItem is not ComboBoxItem item) return;
        string theme = item.Tag?.ToString() ?? "System";
        App.Engine.Profile.Settings.ThemePreference = theme;
        App.Engine.SaveProfile();
        ((App)Application.Current).ApplyTheme(theme);
    }

    private void TriggerButtonCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TriggerButtonCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<TriggerButton>(item.Tag?.ToString(), out var btn))
        {
            App.Engine.Profile.Settings.TriggerButton = btn;
            App.Engine.SaveProfile();
        }
    }

    private void WindowTargetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || WindowTargetCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<GlobalWindowTargetMode>(item.Tag?.ToString(), out var mode))
        {
            App.Engine.Profile.Settings.WindowTarget = mode;
            App.Engine.SaveProfile();
        }
    }

    private void TrailColorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TrailColorCombo.SelectedItem is not ComboBoxItem item) return;
        App.Engine.Profile.Settings.TrailColorHex = item.Tag?.ToString() ?? "#0078D4";
        App.Engine.SaveProfile();
    }

    private void SneakCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        var s = App.Engine.Profile.Settings;

        if (SneakBorderStyleCombo.SelectedItem is ComboBoxItem styleItem &&
            Enum.TryParse<SneakBorderStyle>(styleItem.Tag?.ToString(), out var borderStyle))
        {
            s.SneakBorderStyle = borderStyle;
        }

        if (SneakBorderColorCombo.SelectedItem is ComboBoxItem colorItem)
        {
            s.SneakBorderColorHex = colorItem.Tag?.ToString() ?? "#8B5CF6";
        }

        if (SneakPillPosCombo.SelectedItem is ComboBoxItem posItem &&
            Enum.TryParse<SneakPillPosition>(posItem.Tag?.ToString(), out var pillPos))
        {
            s.SneakPillPosition = pillPos;
        }

        if (SneakPillStyleCombo.SelectedItem is ComboBoxItem pillStyleItem &&
            Enum.TryParse<SneakPillStyle>(pillStyleItem.Tag?.ToString(), out var pillStyle))
        {
            s.SneakPillStyle = pillStyle;
        }

        App.Engine.SaveProfile();
    }

    private void IgnoredAppsBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var list = (IgnoredAppsBox.Text ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        App.Engine.Profile.Settings.IgnoredProcesses = list;
        App.Engine.SaveProfile();
    }

    private void ClosedBlacklistBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var list = ClosedBlacklistBox.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        App.Engine.Profile.Settings.ClosedHistoryBlacklist = list;
        App.Engine.SaveProfile();
    }

    private async void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L.T("Settings.ResetDialogTitle"),
            Content = L.T("Settings.ResetDialogContent"),
            PrimaryButtonText = L.T("Common.Reset"),
            CloseButtonText = L.T("Common.Cancel")
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var defaults = DefaultProfileFactory.CreateDefault();
            defaults.Settings.HasCompletedLanguageSetup = true;
            App.Engine.Profile.Gestures = defaults.Gestures;
            App.Engine.Profile.Rules = defaults.Rules;
            App.Engine.Profile.Settings = defaults.Settings;
            App.Engine.SaveProfile();
            LoadFromSettings();
            ((App)Application.Current).ApplyTheme(defaults.Settings.ThemePreference);
            ((App)Application.Current).ApplyLanguage(defaults.Settings.Language);
        }
    }
}
