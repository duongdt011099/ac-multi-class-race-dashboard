using System.Globalization;
using Microsoft.Extensions.Localization;
using MulticlassRace.Services.Preferences;

namespace MulticlassRace.Services.Localization;

public static class LocalizationServiceRegistration
{
    public static IServiceCollection AddLocalizationServices(this IServiceCollection services)
    {
        services.AddSingleton<IPreferencesStore, PreferencesStore>();
        services.AddSingleton<TranslationCatalog>();
        services.AddSingleton<JsonStringLocalizer>();
        services.AddSingleton<IStringLocalizer>(sp => sp.GetRequiredService<JsonStringLocalizer>());
        services.AddSingleton<IStringLocalizerFactory, JsonStringLocalizerFactory>();
        services.AddTransient(typeof(IStringLocalizer<>), typeof(StringLocalizer<>));

        return services;
    }

    /// <summary>
    /// Makes the chosen language the UI culture for every request, and so for every Blazor circuit,
    /// which keeps the culture of the request that opened it. Only the UI culture changes: number and
    /// date formatting (<see cref="CultureInfo.CurrentCulture"/>) is left alone, so files written for the
    /// game never pick up a decimal comma.
    /// </summary>
    public static IApplicationBuilder UseAppUiCulture(this IApplicationBuilder app)
    {
        var store = app.ApplicationServices.GetRequiredService<IPreferencesStore>();

        // Background work (tray, import worker) has no request; it reads the process-wide default.
        CultureInfo.DefaultThreadCurrentUICulture = store.Language.Culture;

        return app.Use(async (context, next) =>
        {
            var culture = store.Language.Culture;
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            await next();
        });
    }
}
