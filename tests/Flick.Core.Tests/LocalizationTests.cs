using Flick.Core.Localization;
using Flick.Core.Models;
using Flick.Core.Storage;
using Xunit;

namespace Flick.Core.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void DefaultLanguageIsEnglish()
    {
        var service = new LocalizationService();
        Assert.Equal("en", service.CurrentLanguageCode);
        Assert.Equal("English", service.CurrentLanguage.NativeName);
        Assert.Equal("Settings", service.Get("Nav.Settings"));
    }

    [Fact]
    public void AllSupportedLanguagesLoadAndMatchAllEnglishKeys()
    {
        var service = new LocalizationService();
        var english = service.GetDictionary("en");

        Assert.NotEmpty(english);
        Assert.Equal(8, service.SupportedLanguages.Count);

        foreach (var lang in service.SupportedLanguages)
        {
            var dict = service.GetDictionary(lang.Code);
            Assert.NotEmpty(dict);

            foreach (string key in english.Keys)
            {
                Assert.True(
                    dict.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value),
                    $"Locale '{lang.Code}' is missing or empty for key '{key}'.");
            }
        }
    }

    [Fact]
    public void SetLanguageSwitchesStringsAndRaisesEvent()
    {
        var service = new LocalizationService();
        string? raisedCode = null;
        service.LanguageChanged += code => raisedCode = code;

        bool matched = service.SetLanguage("ja");

        Assert.True(matched);
        Assert.Equal("ja", service.CurrentLanguageCode);
        Assert.Equal("ja", raisedCode);
        Assert.Equal("設定", service.Get("Nav.Settings"));
        Assert.Equal("Flick へようこそ", service.Get("FirstRun.Title"));
    }

    [Fact]
    public void UnknownLanguageFallsBackToEnglish()
    {
        var service = new LocalizationService();
        service.SetLanguage("fr");
        Assert.Equal("Paramètres", service.Get("Nav.Settings"));

        bool matched = service.SetLanguage("zz-UNKNOWN");

        Assert.False(matched);
        Assert.Equal("en", service.CurrentLanguageCode);
        Assert.Equal("Settings", service.Get("Nav.Settings"));
    }

    [Fact]
    public void BaseLanguagePrefixNormalizesCorrectly()
    {
        var service = new LocalizationService();

        Assert.Equal("en", service.NormalizeLanguageCode("en-US"));
        Assert.Equal("zh-CN", service.NormalizeLanguageCode("zh"));
        Assert.Equal("zh-CN", service.NormalizeLanguageCode("zh-Hans"));
        Assert.Equal("es", service.NormalizeLanguageCode("es-MX"));
        Assert.Equal("hi", service.NormalizeLanguageCode("hi-IN"));
    }

    [Fact]
    public void MissingKeyReturnsKeyItselfAndFormattingWorks()
    {
        var service = new LocalizationService();

        Assert.Equal("NonExistent.Key", service.Get("NonExistent.Key"));
        Assert.Equal("Target processes: code", service.Get("Rules.TargetProcesses", "code"));

        service.SetLanguage("es");
        Assert.Equal("Procesos objetivo: code", service.Get("Rules.TargetProcesses", "code"));
    }

    [Fact]
    public void GetForLanguagePreviewsWithoutChangingCurrentLanguage()
    {
        var service = new LocalizationService();
        Assert.Equal("en", service.CurrentLanguageCode);

        string germanTitle = service.GetForLanguage("de", "FirstRun.Title");
        string hindiTitle = service.GetForLanguage("hi", "FirstRun.Title");

        Assert.Equal("Willkommen bei Flick", germanTitle);
        Assert.Equal("Flick में आपका स्वागत है", hindiTitle);
        Assert.Equal("en", service.CurrentLanguageCode);
    }

    [Fact]
    public void AppSettingsPersistsLanguageAndFirstRunFlag()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"flick-i18n-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ProfileStore(tempPath);
            var initial = store.Load();

            Assert.Equal("en", initial.Settings.Language);
            Assert.False(initial.Settings.HasCompletedLanguageSetup);

            initial.Settings.Language = "ko";
            initial.Settings.HasCompletedLanguageSetup = true;
            store.Save(initial);

            var reloaded = store.Load();
            Assert.Equal("ko", reloaded.Settings.Language);
            Assert.True(reloaded.Settings.HasCompletedLanguageSetup);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
