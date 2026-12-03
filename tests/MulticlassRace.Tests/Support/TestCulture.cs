using System.Globalization;
using System.Runtime.CompilerServices;

namespace MulticlassRace.Tests.Support;

internal static class TestCulture
{
    /// <summary>
    /// Every test runs with English text by default, whatever the language of the machine, so
    /// assertions on messages built by view models and services stay stable.
    /// </summary>
    [ModuleInitializer]
    internal static void UseEnglish()
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }
}
