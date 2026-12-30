using MulticlassRace.Platform;
using MulticlassRace.Platforms.Windows;

await DashboardApp.RunAsync(new WebApplicationOptions { Args = args }, new WindowsPlatformFactory());
