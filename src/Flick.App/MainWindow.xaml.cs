using Flick.App.Localization;
using Flick.App.Views;
using Flick.Core.Localization;
using Flick.Core.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Flick.App;

public sealed record ScopeShortcutItem(string Tag, string Label, string Glyph, string Count, Brush BackgroundBrush);

public sealed partial class MainWindow : Window
{
    private string _activePageTag = "home";
    private string? _activeScopeTag;
    private bool _isRestoringBounds;
    private bool _boundsDirty;
    private bool _languagePromptHandled;
    private readonly DispatcherQueueTimer _boundsSaveTimer;

    public MainWindow(bool startMinimized = false)
    {
        InitializeComponent();
        Title = L.T("App.WindowTitle");

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "flick.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        _boundsSaveTimer = DispatcherQueue.CreateTimer();
        _boundsSaveTimer.Interval = TimeSpan.FromMilliseconds(500);
        _boundsSaveTimer.IsRepeating = false;
        _boundsSaveTimer.Tick += (_, _) => PersistWindowBoundsNow();

        RestoreWindowBounds(startMinimized);
        AppWindow.Changed += OnAppWindowChanged;

        RefreshScopeCounts();
        App.Engine.ProfileChanged += RefreshScopeCounts;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Activated += OnMainWindowActivated;
        NavigateTo("home");
        _ = CheckForUpdatesOnStartupAsync();
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        try
        {
            await Task.Delay(3000).ConfigureAwait(false);
            var result = await Flick.App.Services.UpdateService.Instance.CheckForUpdatesAsync().ConfigureAwait(false);
            if (!result.IsUpdateAvailable) return;

            DispatcherQueue.TryEnqueue(() =>
            {
                UpdateInfoBar.Title = $"Flick {result.LatestVersion} is available";
                UpdateInfoBar.Message = "Click Update Now to download and restart automatically.";
                UpdateInfoBar.IsOpen = true;
            });
        }
        catch
        {
            // Ignore silent startup check failures
        }
    }

    private async void UpdateBannerBtn_Click(object sender, RoutedEventArgs e)
    {
        var update = Flick.App.Services.UpdateService.Instance.LatestResult;
        if (update is null || !update.IsUpdateAvailable) return;

        UpdateBannerBtn.IsEnabled = false;
        UpdateBannerProgress.Value = 0;
        UpdateBannerProgress.Visibility = Visibility.Visible;

        try
        {
            var progress = new Progress<(double Percent, string Status)>(p =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    UpdateBannerProgress.Value = p.Percent;
                    UpdateInfoBar.Message = p.Status;
                });
            });

            await Flick.App.Services.UpdateService.Instance.DownloadAndInstallAsync(update, progress);
        }
        catch (Exception ex)
        {
            UpdateInfoBar.Severity = InfoBarSeverity.Error;
            UpdateInfoBar.Message = $"Update failed: {ex.Message}";
            UpdateBannerProgress.Visibility = Visibility.Collapsed;
            UpdateBannerBtn.IsEnabled = true;
        }
    }

    private void OnLanguageChanged(string _)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            Title = L.T("App.WindowTitle");
            RefreshScopeCounts();
        });
    }

    private void OnMainWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_languagePromptHandled) return;
        if (args.WindowActivationState == WindowActivationState.Deactivated) return;

        var settings = App.Engine.Profile.Settings;
        if (settings.HasCompletedLanguageSetup && settings.HasCompletedTriggerSetup)
        {
            _languagePromptHandled = true;
            return;
        }

        if (Content is FrameworkElement root)
        {
            if (root.IsLoaded)
            {
                _languagePromptHandled = true;
                _ = RunFirstRunSetupAsync(root.XamlRoot);
            }
            else
            {
                void OnRootLoaded(object s, RoutedEventArgs e)
                {
                    root.Loaded -= OnRootLoaded;
                    if (_languagePromptHandled) return;
                    _languagePromptHandled = true;
                    _ = RunFirstRunSetupAsync(root.XamlRoot);
                }
                root.Loaded += OnRootLoaded;
            }
        }
    }

    private async Task RunFirstRunSetupAsync(XamlRoot xamlRoot)
    {
        if (!App.Engine.Profile.Settings.HasCompletedLanguageSetup)
        {
            await ShowFirstRunLanguageDialogAsync(xamlRoot);
        }

        if (!App.Engine.Profile.Settings.HasCompletedTriggerSetup)
        {
            await ShowFirstRunTriggerSetupDialogAsync(xamlRoot);
        }
    }

    private async Task ShowFirstRunLanguageDialogAsync(XamlRoot xamlRoot)
    {
        var loc = LocalizationService.Instance;
        var languages = loc.SupportedLanguages;
        string initialCode = loc.NormalizeLanguageCode(App.Engine.Profile.Settings.Language);

        var titleText = new TextBlock
        {
            Text = loc.GetForLanguage(initialCode, "FirstRun.Title"),
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        var headerPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerPanel.Children.Add(new FontIcon
        {
            Glyph = "\uE774",
            FontSize = 20,
            VerticalAlignment = VerticalAlignment.Center
        });
        headerPanel.Children.Add(titleText);

        var subtitleText = new TextBlock
        {
            Text = loc.GetForLanguage(initialCode, "FirstRun.Subtitle"),
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        };

        var listView = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single,
            MaxHeight = 310
        };

        int defaultIndex = 0;
        for (int i = 0; i < languages.Count; i++)
        {
            var lang = languages[i];
            if (string.Equals(lang.Code, initialCode, StringComparison.OrdinalIgnoreCase))
            {
                defaultIndex = i;
            }

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Padding = new Thickness(4, 6, 4, 6)
            };
            row.Children.Add(new TextBlock
            {
                Text = lang.NativeName,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            if (!string.Equals(lang.NativeName, lang.EnglishName, StringComparison.Ordinal))
            {
                row.Children.Add(new TextBlock
                {
                    Text = lang.EnglishName,
                    FontSize = 12,
                    Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            listView.Items.Add(new ListViewItem
            {
                Content = row,
                Tag = lang.Code
            });
        }

        listView.SelectedIndex = defaultIndex;

        var contentPanel = new StackPanel { Spacing = 14, MinWidth = 360 };
        contentPanel.Children.Add(subtitleText);
        contentPanel.Children.Add(listView);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = headerPanel,
            Content = contentPanel,
            PrimaryButtonText = loc.GetForLanguage(initialCode, "FirstRun.Continue"),
            DefaultButton = ContentDialogButton.Primary
        };

        listView.SelectionChanged += (_, _) =>
        {
            if (listView.SelectedItem is ListViewItem item && item.Tag is string code)
            {
                titleText.Text = loc.GetForLanguage(code, "FirstRun.Title");
                subtitleText.Text = loc.GetForLanguage(code, "FirstRun.Subtitle");
                dialog.PrimaryButtonText = loc.GetForLanguage(code, "FirstRun.Continue");
            }
        };

        var result = await dialog.ShowAsync();
        string chosenCode = result == ContentDialogResult.Primary &&
                            listView.SelectedItem is ListViewItem chosen &&
                            chosen.Tag is string tag
            ? tag
            : LocalizationService.DefaultLanguageCode;

        App.Engine.Profile.Settings.Language = chosenCode;
        App.Engine.Profile.Settings.HasCompletedLanguageSetup = true;
        App.Engine.SaveProfile();
        ((App)Application.Current).ApplyLanguage(chosenCode);
    }

    private async Task ShowFirstRunTriggerSetupDialogAsync(XamlRoot xamlRoot)
    {
        var s = App.Engine.Profile.Settings;

        var headerPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerPanel.Children.Add(new FontIcon
        {
            Glyph = "\uE71D",
            FontSize = 20,
            VerticalAlignment = VerticalAlignment.Center
        });
        headerPanel.Children.Add(new TextBlock
        {
            Text = "Choose Your Triggers",
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });

        var subtitleText = new TextBlock
        {
            Text = "Select which triggers you want Flick to listen for. Mouse gestures are active whenever Flick is enabled. You can change these anytime in Settings.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        };

        static CheckBox MakeTriggerOption(string title, string description, bool isChecked)
        {
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(new TextBlock
            {
                Text = title,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            });
            stack.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });
            return new CheckBox
            {
                IsChecked = isChecked,
                Content = stack
            };
        }

        var touchpadCheck = MakeTriggerOption(
            "Precision Touchpad",
            "Multi-finger swipes, taps, and pinches on Precision Touchpad.",
            s.EnableTouchpadGestures);
        var chordsCheck = MakeTriggerOption(
            "Keyboard Chords",
            "Simultaneous and sequence key combinations.",
            s.EnableKeyboardChords);
        var textExpansionCheck = MakeTriggerOption(
            "Text Expansion",
            "Expand short abbreviations into full text snippets.",
            s.EnableTextExpansion);
        var eventsCheck = MakeTriggerOption(
            "System & App Events",
            "React to app launches, window states, lock/login, and display changes.",
            s.EnableSystemEvents);
        var hotCornersCheck = MakeTriggerOption(
            "Hot Corners",
            "Trigger actions when moving the cursor to screen corners.",
            s.EnableHotCorners);
        var knockCheck = MakeTriggerOption(
            "Knock Detection",
            "Detect physical knock patterns on your desk or laptop. Requires continuous microphone use.",
            s.EnableKnockDetection);

        var micCombo = new ComboBox
        {
            Header = "Microphone for Knock Detection",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        micCombo.Items.Add(new ComboBoxItem { Content = "Default microphone", Tag = string.Empty });
        int selectedMicIndex = 0;
        var mics = Flick.App.Services.KnockAudioService.GetAvailableMicrophones();
        for (int i = 0; i < mics.Count; i++)
        {
            string micName = mics[i];
            micCombo.Items.Add(new ComboBoxItem { Content = micName, Tag = micName });
            if (!string.IsNullOrWhiteSpace(s.KnockMicrophoneName) &&
                string.Equals(s.KnockMicrophoneName, micName, StringComparison.OrdinalIgnoreCase))
            {
                selectedMicIndex = i + 1;
            }
        }
        micCombo.SelectedIndex = selectedMicIndex;

        var knockMicInfo = new InfoBar
        {
            Severity = InfoBarSeverity.Informational,
            IsOpen = true,
            IsClosable = false,
            Title = "Continuous Microphone Use",
            Message = "Knock Detection keeps the selected microphone open in shared mode while enabled. Other apps (Zoom, Teams, Discord, etc.) can still use the mic normally, though Windows will show the mic-in-use indicator."
        };

        var knockOptionsPanel = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(28, 2, 0, 0),
            Visibility = knockCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed
        };
        knockOptionsPanel.Children.Add(knockMicInfo);
        knockOptionsPanel.Children.Add(micCombo);

        void UpdateKnockPanel()
        {
            knockOptionsPanel.Visibility = knockCheck.IsChecked == true
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        knockCheck.Checked += (_, _) => UpdateKnockPanel();
        knockCheck.Unchecked += (_, _) => UpdateKnockPanel();

        var listPanel = new StackPanel { Spacing = 10 };
        listPanel.Children.Add(touchpadCheck);
        listPanel.Children.Add(chordsCheck);
        listPanel.Children.Add(textExpansionCheck);
        listPanel.Children.Add(eventsCheck);
        listPanel.Children.Add(hotCornersCheck);
        listPanel.Children.Add(knockCheck);
        listPanel.Children.Add(knockOptionsPanel);

        var scroll = new ScrollViewer
        {
            Content = listPanel,
            MaxHeight = 380,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var contentPanel = new StackPanel { Spacing = 14, MinWidth = 420 };
        contentPanel.Children.Add(subtitleText);
        contentPanel.Children.Add(scroll);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = headerPanel,
            Content = contentPanel,
            PrimaryButtonText = "Continue",
            DefaultButton = ContentDialogButton.Primary
        };

        await dialog.ShowAsync();

        s.EnableTouchpadGestures = touchpadCheck.IsChecked == true;
        s.EnableKeyboardChords = chordsCheck.IsChecked == true;
        s.EnableTextExpansion = textExpansionCheck.IsChecked == true;
        s.EnableSystemEvents = eventsCheck.IsChecked == true;
        s.EnableHotCorners = hotCornersCheck.IsChecked == true;
        s.EnableKnockDetection = knockCheck.IsChecked == true;
        if (micCombo.SelectedItem is ComboBoxItem micItem && micItem.Tag is string micTag)
        {
            s.KnockMicrophoneName = string.IsNullOrWhiteSpace(micTag) ? null : micTag;
        }
        s.HasCompletedTriggerSetup = true;
        App.Engine.SaveProfile();
    }

    private void RestoreWindowBounds(bool startMinimized)
    {
        _isRestoringBounds = true;
        try
        {
            var s = App.Engine.Profile.Settings;
            int width = s.WindowWidth is >= 400 and <= 8000 ? s.WindowWidth.Value : 1140;
            int height = s.WindowHeight is >= 300 and <= 5000 ? s.WindowHeight.Value : 760;

            if (s.WindowX.HasValue && s.WindowY.HasValue)
            {
                var target = new RectInt32(s.WindowX.Value, s.WindowY.Value, width, height);
                var display = DisplayArea.GetFromRect(target, DisplayAreaFallback.Nearest);
                var work = display.WorkArea;
                int x = Math.Clamp(s.WindowX.Value, work.X - width + 120, work.X + work.Width - 120);
                int y = Math.Clamp(s.WindowY.Value, work.Y, work.Y + work.Height - 80);
                AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
            }
            else
            {
                AppWindow.Resize(new SizeInt32(width, height));
            }

            if (!startMinimized && s.WindowMaximized && AppWindow.Presenter is OverlappedPresenter p)
            {
                p.Maximize();
            }
        }
        finally
        {
            _isRestoringBounds = false;
        }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (_isRestoringBounds) return;
        if (!args.DidPositionChange && !args.DidSizeChange && !args.DidPresenterChange) return;
        if (AppWindow.Presenter is not OverlappedPresenter p) return;

        var s = App.Engine.Profile.Settings;
        if (p.State == OverlappedPresenterState.Maximized)
        {
            if (!s.WindowMaximized)
            {
                s.WindowMaximized = true;
                _boundsDirty = true;
                _boundsSaveTimer.Start();
            }
        }
        else if (p.State == OverlappedPresenterState.Restored)
        {
            s.WindowMaximized = false;
            if (AppWindow.IsVisible && AppWindow.Size.Width >= 400 && AppWindow.Size.Height >= 300)
            {
                s.WindowX = AppWindow.Position.X;
                s.WindowY = AppWindow.Position.Y;
                s.WindowWidth = AppWindow.Size.Width;
                s.WindowHeight = AppWindow.Size.Height;
            }
            _boundsDirty = true;
            _boundsSaveTimer.Start();
        }
    }

    public void PersistWindowBoundsNow()
    {
        _boundsSaveTimer.Stop();
        if (!_boundsDirty) return;
        _boundsDirty = false;
        App.Engine.SaveProfile();
    }

    private void RefreshScopeCounts()
    {
        var profile = App.Engine.Profile;
        var activeBrush = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        Brush BrushFor(string tag) =>
            _activePageTag == "rules" && string.Equals(_activeScopeTag, tag, StringComparison.Ordinal)
                ? activeBrush
                : transparent;

        var items = new List<ScopeShortcutItem>
        {
            new("global", L.T("Nav.Global"), "\uE774",
                (profile.Rules.Count(r => r.IsGlobal) + profile.TextExpansions.Count(t => t.IsGlobal)).ToString(),
                BrushFor("global"))
        };

        foreach (var scope in profile.Scopes)
        {
            string filter = scope.ProcessFilter.Trim();
            int count =
                profile.Rules.Count(r =>
                    !r.IsGlobal &&
                    string.Equals(r.ApplicationFilter.Trim(), filter, StringComparison.OrdinalIgnoreCase)) +
                profile.TextExpansions.Count(t =>
                    !t.IsGlobal &&
                    string.Equals(t.ApplicationFilter.Trim(), filter, StringComparison.OrdinalIgnoreCase));
            string tag = $"appscope:{scope.Id}";
            items.Add(new ScopeShortcutItem(tag, scope.Name, "\uE737", count.ToString(), BrushFor(tag)));
        }

        ScopeNavList.ItemsSource = items;
    }

    public void NavigateTo(string tag, string? scopeFilter = null)
    {
        _activePageTag = tag;
        _activeScopeTag = tag == "rules" ? (scopeFilter ?? "global") : null;

        Type pageType = tag switch
        {
            "rules" => typeof(RulesPage),
            "corners" => typeof(CornersPage),
            "catlock" => typeof(CatLockPage),
            "settings" => typeof(SettingsPage),
            "whatsnew" => typeof(WhatsNewPage),
            "about" => typeof(AboutPage),
            _ => typeof(HomePage)
        };

        ContentFrame.Navigate(pageType, scopeFilter);
        UpdateFooterHighlights();
        RefreshScopeCounts();
    }

    private void UpdateFooterHighlights()
    {
        var activeBrush = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        NavDashboardBtn.Background = _activePageTag == "home" ? activeBrush : transparent;
        NavCornersBtn.Background = _activePageTag == "corners" ? activeBrush : transparent;
        NavCatLockBtn.Background = _activePageTag == "catlock" ? activeBrush : transparent;
        NavSettingsBtn.Background = _activePageTag == "settings" ? activeBrush : transparent;
        NavWhatsNewBtn.Background = _activePageTag == "whatsnew" ? activeBrush : transparent;
        NavAboutBtn.Background = _activePageTag == "about" ? activeBrush : transparent;
    }

    private void FooterNav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            NavigateTo(tag);
        }
    }

    private void ScopeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            NavigateTo("rules", tag);
        }
    }

    private async void SidebarNewRule_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Header = L.T("ScopeDialog.NameHeader"),
            PlaceholderText = L.T("ScopeDialog.NamePlaceholder")
        };

        var processBox = new TextBox
        {
            Header = L.T("ScopeDialog.ProcessHeader"),
            PlaceholderText = L.T("ScopeDialog.ProcessPlaceholder")
        };

        var runningPicker = new ComboBox
        {
            Header = L.T("ScopeDialog.RunningHeader"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = L.T("ScopeDialog.RunningPlaceholder"),
            ItemsSource = App.Engine.GetRunningProcesses()
        };
        runningPicker.SelectionChanged += (_, _) =>
        {
            if (runningPicker.SelectedItem is string proc)
            {
                if (string.IsNullOrWhiteSpace(nameBox.Text))
                {
                    nameBox.Text = proc;
                }
                processBox.Text = string.IsNullOrWhiteSpace(processBox.Text)
                    ? proc
                    : $"{processBox.Text.Trim()}, {proc}";
            }
        };

        var colorCombo = new ComboBox
        {
            Header = L.T("ScopeDialog.ColorHeader"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = 0
        };
        colorCombo.Items.Add(new ComboBoxItem { Content = L.T("ScopeDialog.UseGlobalDefault"), Tag = "" });
        colorCombo.Items.Add(new ComboBoxItem { Content = L.T("Color.WindowsBlue"), Tag = "#0078D4" });
        colorCombo.Items.Add(new ComboBoxItem { Content = L.T("Color.EmeraldGreen"), Tag = "#107C10" });
        colorCombo.Items.Add(new ComboBoxItem { Content = L.T("Color.Violet"), Tag = "#8764B8" });
        colorCombo.Items.Add(new ComboBoxItem { Content = L.T("Color.CoralRed"), Tag = "#E74856" });
        colorCombo.Items.Add(new ComboBoxItem { Content = L.T("Color.AmberGold"), Tag = "#FFB900" });

        var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
        panel.Children.Add(nameBox);
        panel.Children.Add(processBox);
        panel.Children.Add(runningPicker);
        panel.Children.Add(colorCombo);

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = L.T("ScopeDialog.Title"),
            Content = panel,
            PrimaryButtonText = L.T("ScopeDialog.CreateButton"),
            CloseButtonText = L.T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        string filter = processBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(filter))
        {
            return;
        }

        string name = string.IsNullOrWhiteSpace(nameBox.Text) ? filter : nameBox.Text.Trim();
        var scope = new AppScope
        {
            Name = name,
            ProcessFilter = filter
        };

        App.Engine.Profile.Scopes.Add(scope);
        string? scopeColor = (colorCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (!string.IsNullOrEmpty(scopeColor))
        {
            App.Engine.Profile.Settings.ScopeTrailColors[scope.Id] = scopeColor;
        }
        App.Engine.SaveProfile();
        NavigateTo("rules", $"appscope:{scope.Id}");
    }
}
