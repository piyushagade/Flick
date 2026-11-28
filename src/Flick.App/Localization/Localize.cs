using Flick.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Flick.App.Localization;

/// <summary>
/// Concise lookup helper for localized strings in C# code-behind.
/// </summary>
public static class L
{
    public static string T(string key) => LocalizationService.Instance.Get(key);
    public static string T(string key, params object[] args) => LocalizationService.Instance.Get(key, args);
}

/// <summary>
/// XAML attached properties for live-updating localized strings on WinUI 3 controls.
/// Usage: xmlns:loc="using:Flick.App.Localization"  loc:Localize.Key="Nav.Settings"
/// </summary>
public sealed class Localize : DependencyObject
{
    private static readonly object SyncLock = new();
    private static readonly List<WeakReference<DependencyObject>> Tracked = [];
    private static readonly HashSet<int> TrackedHashes = [];

    static Localize()
    {
        LocalizationService.Instance.LanguageChanged += _ => RefreshAll();
    }

    public static readonly DependencyProperty KeyProperty =
        DependencyProperty.RegisterAttached(
            "Key",
            typeof(string),
            typeof(Localize),
            new PropertyMetadata(null, OnLocalizedPropertyChanged));

    public static string? GetKey(DependencyObject obj) => (string?)obj.GetValue(KeyProperty);
    public static void SetKey(DependencyObject obj, string? value) => obj.SetValue(KeyProperty, value);

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.RegisterAttached(
            "Header",
            typeof(string),
            typeof(Localize),
            new PropertyMetadata(null, OnLocalizedPropertyChanged));

    public static string? GetHeader(DependencyObject obj) => (string?)obj.GetValue(HeaderProperty);
    public static void SetHeader(DependencyObject obj, string? value) => obj.SetValue(HeaderProperty, value);

    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.RegisterAttached(
            "Placeholder",
            typeof(string),
            typeof(Localize),
            new PropertyMetadata(null, OnLocalizedPropertyChanged));

    public static string? GetPlaceholder(DependencyObject obj) => (string?)obj.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject obj, string? value) => obj.SetValue(PlaceholderProperty, value);

    public static readonly DependencyProperty ToolTipProperty =
        DependencyProperty.RegisterAttached(
            "ToolTip",
            typeof(string),
            typeof(Localize),
            new PropertyMetadata(null, OnLocalizedPropertyChanged));

    public static string? GetToolTip(DependencyObject obj) => (string?)obj.GetValue(ToolTipProperty);
    public static void SetToolTip(DependencyObject obj, string? value) => obj.SetValue(ToolTipProperty, value);

    private static void OnLocalizedPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        Track(d);
        ApplyToElement(d);
    }

    private static void Track(DependencyObject d)
    {
        lock (SyncLock)
        {
            int hash = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(d);
            if (TrackedHashes.Add(hash))
            {
                Tracked.Add(new WeakReference<DependencyObject>(d));
            }

            if (Tracked.Count > 512)
            {
                PruneDeadLocked();
            }
        }
    }

    private static void PruneDeadLocked()
    {
        TrackedHashes.Clear();
        for (int i = Tracked.Count - 1; i >= 0; i--)
        {
            if (Tracked[i].TryGetTarget(out var target))
            {
                TrackedHashes.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(target));
            }
            else
            {
                Tracked.RemoveAt(i);
            }
        }
    }

    public static void RefreshAll()
    {
        List<DependencyObject> alive = [];
        lock (SyncLock)
        {
            TrackedHashes.Clear();
            for (int i = Tracked.Count - 1; i >= 0; i--)
            {
                if (Tracked[i].TryGetTarget(out var target))
                {
                    alive.Add(target);
                    TrackedHashes.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(target));
                }
                else
                {
                    Tracked.RemoveAt(i);
                }
            }
        }

        foreach (var target in alive)
        {
            var dq = target.DispatcherQueue;
            if (dq is not null && !dq.HasThreadAccess)
            {
                dq.TryEnqueue(() => ApplyToElement(target));
            }
            else
            {
                ApplyToElement(target);
            }
        }
    }

    private static void ApplyToElement(DependencyObject d)
    {
        string? key = GetKey(d);
        if (!string.IsNullOrEmpty(key))
        {
            string text = LocalizationService.Instance.Get(key);
            switch (d)
            {
                case TextBlock tb:
                    tb.Text = text;
                    break;
                case InfoBar infoBar:
                    infoBar.Title = text;
                    break;
                case SelectorBarItem selectorItem:
                    selectorItem.Text = text;
                    break;
                case MenuFlyoutItem menuItem:
                    menuItem.Text = text;
                    break;
                case ContentControl contentControl:
                    contentControl.Content = text;
                    break;
            }
        }

        string? headerKey = GetHeader(d);
        if (!string.IsNullOrEmpty(headerKey))
        {
            string header = LocalizationService.Instance.Get(headerKey);
            switch (d)
            {
                case TextBox tb:
                    tb.Header = header;
                    break;
                case ComboBox cb:
                    cb.Header = header;
                    break;
                case ToggleSwitch ts:
                    ts.Header = header;
                    break;
            }
        }

        string? placeholderKey = GetPlaceholder(d);
        if (!string.IsNullOrEmpty(placeholderKey))
        {
            string placeholder = LocalizationService.Instance.Get(placeholderKey);
            switch (d)
            {
                case TextBox tb:
                    tb.PlaceholderText = placeholder;
                    break;
                case ComboBox cb:
                    cb.PlaceholderText = placeholder;
                    break;
            }
        }

        string? tooltipKey = GetToolTip(d);
        if (!string.IsNullOrEmpty(tooltipKey))
        {
            string tooltip = LocalizationService.Instance.Get(tooltipKey);
            ToolTipService.SetToolTip(d, tooltip);
        }
    }
}
