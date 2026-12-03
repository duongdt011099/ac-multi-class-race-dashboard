using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;

namespace MulticlassRace.Services.Localization;

/// <summary>
/// Translated text for code that is not a component: view models, services and their validation
/// messages. Uses the same files and the same UI culture as the components' <c>L</c>.
/// </summary>
public static class AppText
{
    private static IStringLocalizer? _localizer;

    /// <summary>Set once at startup from the container; falls back to the shipped files next to the executable.</summary>
    public static IStringLocalizer Localizer
    {
        get => _localizer ??= new JsonStringLocalizer(new TranslationCatalog(NullLogger<TranslationCatalog>.Instance));
        set => _localizer = value;
    }

    public static string Get(string key) => Localizer[key];

    public static string Get(string key, params object[] arguments) => Localizer[key, arguments];
}
