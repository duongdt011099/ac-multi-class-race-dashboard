using System.Globalization;

namespace MulticlassRace.Services.Preferences;

/// <summary>
/// The display choices that belong to this machine rather than to any championship. <see cref="Language"/> is a
/// language code, or <see cref="SupportedLanguages.SystemCode"/> to follow the Windows display language.
/// </summary>
public sealed record AppPreferences(string Language)
{
    public static AppPreferences Default { get; } = new(SupportedLanguages.SystemCode);
}

/// <summary>A language the dashboard ships a translation for.</summary>
/// <param name="Code">Culture name, also the translation file name (<c>i18n/{Code}.json</c>).</param>
/// <param name="NativeName">The language's name written in that language, as shown in the picker.</param>
/// <param name="IsRightToLeft">True for scripts read right to left; the whole layout is mirrored.</param>
public sealed record AppLanguage(string Code, string NativeName, bool IsRightToLeft)
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CultureInfo> Cultures = new();

    /// <summary>
    /// The UI culture for this language. Dates always use the Gregorian calendar: plain "ar" defaults to the
    /// Um Al-Qura (Hijri) calendar, which would put race dates in a different year from the rest of the app.
    /// </summary>
    public CultureInfo Culture => Cultures.GetOrAdd(Code, static code =>
    {
        var culture = new CultureInfo(code, useUserOverride: false);

        if (culture.DateTimeFormat.Calendar is not GregorianCalendar)
        {
            culture.DateTimeFormat.Calendar = new GregorianCalendar();
        }

        return CultureInfo.ReadOnly(culture);
    });
}

public static class SupportedLanguages
{
    public static readonly AppLanguage English = new("en", "English", false);

    /// <summary>The stored language value meaning "whatever Windows is displayed in", re-checked at every start.</summary>
    public const string SystemCode = "system";

    public static readonly IReadOnlyList<AppLanguage> All =
    [
        English,
        new("es", "Español", false),
        new("fr", "Français", false),
        new("de", "Deutsch", false),
        new("pt-BR", "Português (Brasil)", false),
        new("zh-Hans", "简体中文", false),
        new("ja", "日本語", false),
        new("ko", "한국어", false),
        new("vi", "Tiếng Việt", false),
        new("ar", "العربية", true)
    ];

    /// <summary>The supported language with this exact code, or null.</summary>
    public static AppLanguage? Find(string? code) =>
        All.FirstOrDefault(language => string.Equals(language.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The closest supported language for a culture: an exact match first, then by base language
    /// (fr-CA → fr, es-MX → es, pt-PT → pt-BR, zh-TW → zh-Hans), else English.
    /// </summary>
    public static AppLanguage Resolve(CultureInfo culture)
    {
        if (Find(culture.Name) is { } exact)
        {
            return exact;
        }

        var baseLanguage = culture.TwoLetterISOLanguageName;

        return All.FirstOrDefault(language =>
                   string.Equals(language.Culture.TwoLetterISOLanguageName, baseLanguage, StringComparison.OrdinalIgnoreCase))
               ?? English;
    }
}
