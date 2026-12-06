using System.Diagnostics;
using Flick.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Flick.App.Views;

public sealed partial class AboutPage : Page
{
    private const string WebsiteUrl = "https://app.piyushagade.xyz/flick";
    private readonly string _configFolder;
    private UpdateCheckResult? _availableUpdate;
    private bool _isWorking;

    public AboutPage()
    {
        InitializeComponent();
        VersionBadgeText.Text = UpdateService.Instance.CurrentVersionDisplay;
        _configFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Flick");
        ConfigFolderText.Text = _configFolder;

        if (UpdateService.Instance.LatestResult is { } cached)
        {
            ApplyCheckResult(cached);
        }
    }

    private void ApplyCheckResult(UpdateCheckResult result)
    {
        if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            _availableUpdate = null;
            UpdateStatusText.Text = $"Could not check for updates: {result.ErrorMessage}";
            UpdateNotesText.Visibility = Visibility.Collapsed;
            UpdateBtnIcon.Glyph = "\uE895";
            UpdateBtnText.Text = "Check for Updates";
            UpdateActionBtn.Style = null;
            return;
        }

        if (result.IsUpdateAvailable)
        {
            _availableUpdate = result;
            UpdateStatusText.Text = $"Update available: {result.LatestVersion}";
            if (!string.IsNullOrWhiteSpace(result.ReleaseNotes))
            {
                UpdateNotesText.Text = result.ReleaseNotes;
                UpdateNotesText.Visibility = Visibility.Visible;
            }
            else
            {
                UpdateNotesText.Visibility = Visibility.Collapsed;
            }
            UpdateBtnIcon.Glyph = "\uE896";
            UpdateBtnText.Text = $"Download & Install {result.LatestVersion}";
            UpdateActionBtn.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        }
        else
        {
            _availableUpdate = null;
            UpdateStatusText.Text = $"You're up to date ({UpdateService.Instance.CurrentVersionDisplay})";
            UpdateNotesText.Visibility = Visibility.Collapsed;
            UpdateBtnIcon.Glyph = "\uE895";
            UpdateBtnText.Text = "Check for Updates";
            UpdateActionBtn.Style = null;
        }
    }

    private async void UpdateActionBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isWorking) return;
        _isWorking = true;
        UpdateActionBtn.IsEnabled = false;

        try
        {
            if (_availableUpdate is { IsUpdateAvailable: true } update)
            {
                UpdateProgressBar.Value = 0;
                UpdateProgressBar.IsIndeterminate = false;
                UpdateProgressBar.Visibility = Visibility.Visible;

                var progress = new Progress<(double Percent, string Status)>(p =>
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        UpdateProgressBar.Value = p.Percent;
                        UpdateStatusText.Text = p.Status;
                    });
                });

                await UpdateService.Instance.DownloadAndInstallAsync(update, progress);
                UpdateProgressBar.Visibility = Visibility.Collapsed;
            }
            else
            {
                UpdateStatusText.Text = "Checking for updates...";
                UpdateProgressBar.IsIndeterminate = true;
                UpdateProgressBar.Visibility = Visibility.Visible;

                var result = await UpdateService.Instance.CheckForUpdatesAsync();
                UpdateProgressBar.IsIndeterminate = false;
                UpdateProgressBar.Visibility = Visibility.Collapsed;
                ApplyCheckResult(result);
            }
        }
        catch (Exception ex)
        {
            UpdateProgressBar.IsIndeterminate = false;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = $"Update failed: {ex.Message}";
        }
        finally
        {
            _isWorking = false;
            UpdateActionBtn.IsEnabled = true;
        }
    }

    private void OpenWebsite_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(WebsiteUrl) { UseShellExecute = true });
        }
        catch
        {
            // Ignore launch failures
        }
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_configFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", _configFolder) { UseShellExecute = true });
        }
        catch
        {
            // Ignore launch failures
        }
    }
}
