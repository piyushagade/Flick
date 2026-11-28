using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Flick.Core.Localization;

/// <summary>
/// JSON-backed localization service with English fallback and live language switching.
/// </summary>
public sealed class LocalizationService
{
    public const string DefaultLanguageCode = "en";

    private const string ResourcePrefix = "Flick.Core.Localization.Locales.";

    public static LocalizationService Instance { get; } = new();

    private static readonly IReadOnlyList<LanguageOption> Languages =
    [
        new("en", "English", "English"),
        new("es", "Español", "Spanish"),
        new("fr", "Français", "French"),
        new("de", "Deutsch", "German"),
        new("ja", "日本語", "Japanese"),
        new("ko", "한국어", "Korean"),
        new("zh-CN", "简体中文", "Chinese"),
        new("hi", "हिन्दी", "Hindi")
    ];

    private readonly Assembly _assembly;
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly IReadOnlyDictionary<string, string> _fallback;
    private IReadOnlyDictionary<string, string> _current;

    public IReadOnlyList<LanguageOption> SupportedLanguages => Languages;

    public string CurrentLanguageCode { get; private set; } = DefaultLanguageCode;

    public LanguageOption CurrentLanguage =>
        Languages.FirstOrDefault(l => string.Equals(l.Code, CurrentLanguageCode, StringComparison.OrdinalIgnoreCase))
        ?? Languages[0];

    public event Action<string>? LanguageChanged;

    public LocalizationService(Assembly? resourceAssembly = null)
    {
        _assembly = resourceAssembly ?? typeof(LocalizationService).Assembly;
        _fallback = LoadLocale(DefaultLanguageCode);
        _current = _fallback;
    }

    public string NormalizeLanguageCode(string? languageCode)
    {
        if (string.IsNullOrWhiteSpace(languageCode))
        {
            return DefaultLanguageCode;
        }

        string trimmed = languageCode.Trim();
        var exact = Languages.FirstOrDefault(l => string.Equals(l.Code, trimmed, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact.Code;
        }

        // Support base-language prefixes like "en-US" -> "en", "zh" / "zh-Hans" -> "zh-CN".
        int dash = trimmed.IndexOf('-');
        string primary = dash > 0 ? trimmed[..dash] : trimmed;
        var prefixMatch = Languages.FirstOrDefault(l =>
            string.Equals(l.Code, primary, StringComparison.OrdinalIgnoreCase) ||
            l.Code.StartsWith(primary + "-", StringComparison.OrdinalIgnoreCase));

        return prefixMatch?.Code ?? DefaultLanguageCode;
    }

    public bool IsSupportedLanguage(string? languageCode)
    {
        if (string.IsNullOrWhiteSpace(languageCode))
        {
            return false;
        }

        string trimmed = languageCode.Trim();
        return Languages.Any(l => string.Equals(l.Code, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public bool SetLanguage(string? languageCode)
    {
        bool matched = IsSupportedLanguage(languageCode);
        string normalized = NormalizeLanguageCode(languageCode);
        var nextDict = LoadLocale(normalized);

        bool changed = !string.Equals(CurrentLanguageCode, normalized, StringComparison.OrdinalIgnoreCase);
        CurrentLanguageCode = normalized;
        _current = nextDict;

        if (changed)
        {
            LanguageChanged?.Invoke(CurrentLanguageCode);
        }

        return matched;
    }

    public string Get(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        if (_current.TryGetValue(key, out string? value) && !string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (_fallback.TryGetValue(key, out string? fallbackValue) && !string.IsNullOrEmpty(fallbackValue))
        {
            return fallbackValue;
        }

        return key;
    }

    public string Get(string key, params object[] args)
    {
        string template = Get(key);
        if (args.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public string GetForLanguage(string? languageCode, string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        string normalized = NormalizeLanguageCode(languageCode);
        var dict = LoadLocale(normalized);
        if (dict.TryGetValue(key, out string? value) && !string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (_fallback.TryGetValue(key, out string? fallbackValue) && !string.IsNullOrEmpty(fallbackValue))
        {
            return fallbackValue;
        }

        return key;
    }

    public IReadOnlyDictionary<string, string> GetDictionary(string languageCode)
    {
        return LoadLocale(NormalizeLanguageCode(languageCode));
    }

    private IReadOnlyDictionary<string, string> LoadLocale(string code)
    {
        return _cache.GetOrAdd(code, c =>
        {
            string resourceName = $"{ResourcePrefix}{c}.json";
            using Stream? stream = _assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
            return parsed is not null
                ? new Dictionary<string, string>(parsed, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
        });
    }
}
