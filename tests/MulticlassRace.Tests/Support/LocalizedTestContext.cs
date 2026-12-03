using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using MulticlassRace.Services.Localization;

namespace MulticlassRace.Tests.Support;

/// <summary>
/// bUnit context with the shipped translations, always in English, so markup assertions read the
/// same whatever the language of the machine running the tests.
/// </summary>
public class LocalizedTestContext : TestContext
{
    protected LocalizedTestContext()
    {
        var catalog = new TranslationCatalog(Path.Combine(AppContext.BaseDirectory, "i18n"), NullLogger<TranslationCatalog>.Instance);
        var localizer = new JsonStringLocalizer(catalog, fixedLanguage: "en");

        Services.AddSingleton<IStringLocalizer>(localizer);
        Services.AddSingleton<IStringLocalizerFactory>(new JsonStringLocalizerFactory(localizer));
        Services.AddTransient(typeof(IStringLocalizer<>), typeof(StringLocalizer<>));
    }
}
