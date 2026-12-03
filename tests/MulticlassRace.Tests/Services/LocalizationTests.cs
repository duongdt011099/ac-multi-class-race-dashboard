using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using MulticlassRace.Services.Localization;
using MulticlassRace.Services.Preferences;

namespace MulticlassRace.Tests.Services;

public class LocalizationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcr-i18n-" + Guid.NewGuid().ToString("N"));
    private readonly CultureInfo _originalUiCulture = CultureInfo.CurrentUICulture;

    public LocalizationTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        CultureInfo.CurrentUICulture = _originalUiCulture;
        Directory.Delete(_root, recursive: true);
    }

    private static readonly string ShippedDirectory = Path.Combine(AppContext.BaseDirectory, "i18n");

    private static IReadOnlyDictionary<string, string> Shipped(string code) =>
        new TranslationCatalog(ShippedDirectory, NullLogger<TranslationCatalog>.Instance).For(code);

    public static TheoryData<string> LanguageCodes()
    {
        var data = new TheoryData<string>();
        foreach (var language in SupportedLanguages.All)
        {
            data.Add(language.Code);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(LanguageCodes))]
    public void ShippedFile_HasExactlyTheEnglishKeys(string code)
    {
        var english = Shipped("en");
        var translated = Shipped(code);

        Assert.NotEmpty(english);
        Assert.Empty(Required(english).Except(translated.Keys));
        Assert.Empty(Required(translated).Except(english.Keys));
        Assert.All(translated.Values, value => Assert.False(string.IsNullOrWhiteSpace(value)));

        // A singular form is optional per language, but only next to a text that exists.
        Assert.All(translated.Keys.Where(IsSingular), key =>
            Assert.Contains(key[..^JsonStringLocalizer.SingularSuffix.Length], english.Keys));

        static IEnumerable<string> Required(IReadOnlyDictionary<string, string> file) => file.Keys.Where(k => !IsSingular(k));

        static bool IsSingular(string key) => key.EndsWith(JsonStringLocalizer.SingularSuffix, StringComparison.Ordinal);
    }

    [Fact]
    public void Localizer_UsesTheSingularForm_OnlyForOne_AndOnlyFromTheSameLanguage()
    {
        File.WriteAllText(Path.Combine(_root, "en.json"), """{ "teams": "{0} teams", "teams_one": "{0} team" }""");
        File.WriteAllText(Path.Combine(_root, "ja.json"), """{ "teams": "{0} チーム" }""");
        var localizer = new JsonStringLocalizer(new TranslationCatalog(_root, NullLogger<TranslationCatalog>.Instance));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        Assert.Equal("1 team", localizer["teams", 1].Value);
        Assert.Equal("2 teams", localizer["teams", 2].Value);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ja");
        Assert.Equal("1 チーム", localizer["teams", 1].Value);
    }

    [Theory]
    [MemberData(nameof(LanguageCodes))]
    public void ShippedFile_KeepsTheEnglishPlaceholders(string code)
    {
        var english = Shipped("en");
        var translated = Shipped(code);

        foreach (var (key, value) in translated)
        {
            if (!key.EndsWith(JsonStringLocalizer.SingularSuffix, StringComparison.Ordinal) && english.TryGetValue(key, out var source))
            {
                Assert.Equal(Placeholders(source), Placeholders(value));
            }
            else
            {
                // A singular form may spell the number out ("one team"), so it can drop the count.
                var baseKey = key[..^JsonStringLocalizer.SingularSuffix.Length];
                Assert.Subset(Placeholders(english[baseKey]).ToHashSet(), Placeholders(value).ToHashSet());
            }
        }

        static string[] Placeholders(string text) =>
            Regex.Matches(text, @"\{\d+[^}]*\}").Select(m => m.Value).Order().ToArray();
    }

    [Fact]
    public void Localizer_UsesTheUiCulture_ThenEnglish_ThenTheKey()
    {
        File.WriteAllText(Path.Combine(_root, "en.json"), """{ "nav": { "races": "Races", "teams": "Teams" } }""");
        File.WriteAllText(Path.Combine(_root, "fr.json"), """{ "nav": { "races": "Courses" } }""");
        var localizer = new JsonStringLocalizer(new TranslationCatalog(_root, NullLogger<TranslationCatalog>.Instance));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");

        Assert.Equal("Courses", localizer["nav.races"].Value);
        Assert.Equal("Teams", localizer["nav.teams"].Value);
        Assert.True(localizer["nav.missing"].ResourceNotFound);
        Assert.Equal("nav.missing", localizer["nav.missing"].Value);
    }

    [Fact]
    public void Localizer_FillsPlaceholders()
    {
        File.WriteAllText(Path.Combine(_root, "en.json"), """{ "round": "Round {0} of {1}" }""");
        var localizer = new JsonStringLocalizer(new TranslationCatalog(_root, NullLogger<TranslationCatalog>.Instance));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        Assert.Equal("Round 3 of 12", localizer["round", 3, 12].Value);
    }

    [Fact]
    public void BrokenFile_FallsBackToEnglish()
    {
        File.WriteAllText(Path.Combine(_root, "en.json"), """{ "title": "Drivers" }""");
        File.WriteAllText(Path.Combine(_root, "de.json"), "{ not json");
        var localizer = new JsonStringLocalizer(new TranslationCatalog(_root, NullLogger<TranslationCatalog>.Instance));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");

        Assert.Equal("Drivers", localizer["title"].Value);
    }

    [Theory]
    [InlineData("fr-CA", "fr")]
    [InlineData("de-AT", "de")]
    [InlineData("es-ES", "es")]
    [InlineData("es-MX", "es")]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("zh-CN", "zh-Hans")]
    [InlineData("zh-TW", "zh-Hans")]
    [InlineData("ko-KR", "ko")]
    [InlineData("vi-VN", "vi")]
    [InlineData("ar-SA", "ar")]
    [InlineData("ja-JP", "ja")]
    [InlineData("it-IT", "en")]
    [InlineData("en-GB", "en")]
    public void Resolve_PicksTheClosestSupportedLanguage(string culture, string expected)
    {
        Assert.Equal(expected, SupportedLanguages.Resolve(CultureInfo.GetCultureInfo(culture)).Code);
    }

    [Fact]
    public void OnlyArabic_IsRightToLeft()
    {
        Assert.Equal(["ar"], SupportedLanguages.All.Where(l => l.IsRightToLeft).Select(l => l.Code));
    }

    [Fact]
    public void Preferences_FirstRun_FollowsTheWindowsLanguage()
    {
        var store = new PreferencesStore(Path.Combine(_root, "preferences.json"), CultureInfo.GetCultureInfo("vi-VN"),
            NullLogger<PreferencesStore>.Instance);

        Assert.Equal(new AppPreferences(SupportedLanguages.SystemCode), store.Current);
        Assert.True(store.FollowsSystem);
        Assert.Equal("vi", store.Language.Code);
    }

    [Fact]
    public void Preferences_FollowingWindows_PicksUpANewWindowsLanguageOnTheNextStart()
    {
        var path = Path.Combine(_root, "preferences.json");
        new PreferencesStore(path, CultureInfo.GetCultureInfo("en-US"), NullLogger<PreferencesStore>.Instance)
            .Save(new AppPreferences(SupportedLanguages.SystemCode));

        var reloaded = new PreferencesStore(path, CultureInfo.GetCultureInfo("es-MX"), NullLogger<PreferencesStore>.Instance);

        Assert.True(reloaded.FollowsSystem);
        Assert.Equal("es", reloaded.Language.Code);
    }

    [Fact]
    public void Preferences_PickedLanguage_WinsOverWindows()
    {
        var path = Path.Combine(_root, "preferences.json");
        new PreferencesStore(path, CultureInfo.GetCultureInfo("en-US"), NullLogger<PreferencesStore>.Instance)
            .Save(new AppPreferences("ja"));

        var reloaded = new PreferencesStore(path, CultureInfo.GetCultureInfo("de-DE"), NullLogger<PreferencesStore>.Instance);

        Assert.False(reloaded.FollowsSystem);
        Assert.Equal("ja", reloaded.Language.Code);
    }

    [Fact]
    public void Preferences_SurviveARestart()
    {
        var path = Path.Combine(_root, "preferences.json");
        new PreferencesStore(path, CultureInfo.GetCultureInfo("en"), NullLogger<PreferencesStore>.Instance)
            .Save(new AppPreferences("ar"));

        var reloaded = new PreferencesStore(path, CultureInfo.GetCultureInfo("en"), NullLogger<PreferencesStore>.Instance);

        Assert.Equal(new AppPreferences("ar"), reloaded.Current);
        Assert.True(reloaded.Language.IsRightToLeft);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{ "Language": "xx", "Theme": "Dark" }""")]
    public void Preferences_UnusableFile_FallsBackToTheWindowsLanguage(string json)
    {
        var path = Path.Combine(_root, "preferences.json");
        File.WriteAllText(path, json);

        var store = new PreferencesStore(path, CultureInfo.GetCultureInfo("de-DE"), NullLogger<PreferencesStore>.Instance);

        Assert.True(store.FollowsSystem);
        Assert.Equal("de", store.Language.Code);
    }
}
