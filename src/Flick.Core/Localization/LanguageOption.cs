namespace Flick.Core.Localization;

/// <summary>
/// Describes a supported UI language.
/// </summary>
public sealed record LanguageOption(string Code, string NativeName, string EnglishName)
{
    public string DisplayName => string.Equals(NativeName, EnglishName, StringComparison.Ordinal)
        ? NativeName
        : $"{NativeName} ({EnglishName})";
}
