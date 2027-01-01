using System.Globalization;
using Microsoft.Extensions.Localization;
using MulticlassRace.Services.Preferences;

namespace MulticlassRace.Services.Localization;

/// <summary>
/// One shared set of keys for the whole app, looked up in the current UI culture's file, then in
/// English, then shown as the key itself so a missing string is obvious rather than blank.
/// Values may hold <see cref="string.Format(string, object[])"/> placeholders: <c>"Round {0} of {1}"</c>.
/// </summary>
public sealed class JsonStringLocalizer : IStringLocalizer
{
    private readonly TranslationCatalog _catalog;
    private readonly string? _fixedLanguage;

    public JsonStringLocalizer(TranslationCatalog catalog)
    {
        _catalog = catalog;
    }

    /// <summary>Always one language, whatever the UI culture. For tests.</summary>
    internal JsonStringLocalizer(TranslationCatalog catalog, string fixedLanguage)
    {
        _catalog = catalog;
        _fixedLanguage = fixedLanguage;
    }

    public LocalizedString this[string name]
    {
        get
        {
            var value = Find(name);
            return new LocalizedString(name, value ?? name, resourceNotFound: value is null);
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var format = (IsOne(arguments) ? FindSingular(name) : null) ?? Find(name);
            var value = string.Format(CultureInfo.CurrentCulture, format ?? name, arguments);
            return new LocalizedString(name, value, resourceNotFound: format is null);
        }
    }

    /// <summary>Suffix of the optional singular form: <c>"teams": "{0} teams"</c>, <c>"teams_one": "{0} team"</c>.</summary>
    public const string SingularSuffix = "_one";

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
    {
        var current = _catalog.For(CurrentLanguage);

        foreach (var (key, value) in current)
        {
            yield return new LocalizedString(key, value);
        }

        if (!includeParentCultures || CurrentLanguage == SupportedLanguages.English.Code)
        {
            yield break;
        }

        foreach (var (key, value) in _catalog.For(SupportedLanguages.English.Code))
        {
            if (!current.ContainsKey(key))
            {
                yield return new LocalizedString(key, value);
            }
        }
    }

    private string CurrentLanguage => _fixedLanguage ?? SupportedLanguages.Resolve(CultureInfo.CurrentUICulture).Code;

    private string? Find(string name) =>
        (Platform.PlatformContext.Features.TextVariant is { } variant ? FindKey($"{variant}.{name}") : null) ?? FindKey(name);

    private string? FindKey(string name)
    {
        if (_catalog.For(CurrentLanguage).TryGetValue(name, out var value) && !string.IsNullOrEmpty(value))
        {
            return value;
        }

        return _catalog.For(SupportedLanguages.English.Code).TryGetValue(name, out var english) ? english : null;
    }

    /// <summary>
    /// The singular form, used when the first argument is 1. Only the current language's own file is read:
    /// a language without the form (Chinese, Japanese, ...) keeps its one text, never the English singular.
    /// </summary>
    private string? FindSingular(string name)
    {
        var key = name + SingularSuffix;

        if (_catalog.For(CurrentLanguage).TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
        {
            return value;
        }

        // A language that has the base text in English only (not translated yet) follows English throughout.
        return !_catalog.For(CurrentLanguage).ContainsKey(name)
               && _catalog.For(SupportedLanguages.English.Code).TryGetValue(key, out var english)
            ? english
            : null;
    }

    private static bool IsOne(object[] arguments) =>
        arguments.Length > 0 && arguments[0] is int or long or short or byte && Convert.ToInt64(arguments[0]) == 1;
}

/// <summary>Every <c>IStringLocalizer&lt;T&gt;</c> shares the same keys, so each one gets the same localizer.</summary>
public sealed class JsonStringLocalizerFactory : IStringLocalizerFactory
{
    private readonly JsonStringLocalizer _localizer;

    public JsonStringLocalizerFactory(JsonStringLocalizer localizer)
    {
        _localizer = localizer;
    }

    public IStringLocalizer Create(Type resourceSource) => _localizer;

    public IStringLocalizer Create(string baseName, string location) => _localizer;
}
