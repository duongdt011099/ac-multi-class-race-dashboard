using MulticlassRace.Infrastructure;
using MulticlassRace.Platform;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Updates;
using MulticlassRace.Web;

namespace MulticlassRace.Platforms.Windows;

/// <summary>The Windows side of the dashboard: its own WebView2 window, a tray icon, and an Inno Setup installer.</summary>
internal sealed class WindowsPlatformFactory : IPlatformFactory
{
    public PlatformFeatures Features { get; } = new();

    // Everything the app writes is next to the executable; the installer picks a folder where that works.
    public string? DataDirectory => null;

    public IGamePaths GamePaths { get; } = new WindowsGamePaths();

    public ISingleInstance? TryClaimInstance() => DashboardInstance.TryClaimOrHandOver();

    // Every start opens the dashboard window, also the one at sign-in. Shortcuts carry --open-dashboard and
    // the sign-in entry does not, which only tells the two apart.
    public bool StartedAtSignIn(string[] args) =>
        !args.Any(argument => string.Equals(argument, "--open-dashboard", StringComparison.OrdinalIgnoreCase));

    // The sign-in entry is refreshed on every start, so it follows the executable if the install folder
    // moved; never from a development build, which would point the real entry at the build output.
    public IDesktopSettings CreateDesktopSettings(bool isDevelopment)
    {
        var settings = new DesktopSettings();

        if (!isDevelopment)
        {
            settings.SyncStartWithWindows();
        }

        return settings;
    }

    public IStartupScreen CreateStartupScreen() => SplashScreen.Start(visible: true);

    public void AddServices(IServiceCollection services)
    {
        services.AddSingleton<IGameProcessMonitor, WindowsGameProcessMonitor>();
        services.AddSingleton<IGameProcessStarter, WindowsGameProcessStarter>();
        services.AddSingleton<ISteamStatusService, WindowsSteamStatusService>();
        services.AddSingleton<IUpdateInstallerEnvironment, WindowsUpdateInstallerEnvironment>();
    }

    // The window puts the cookie into its own browser.
    public void UseBeforeAccessGuard(IApplicationBuilder app, AppAccessToken accessToken)
    {
    }

    // The window lives on the tray thread. The tray icon is also how the window is shown again after being
    // closed, and how the app is exited.
    public IDashboardShell StartShell(IServiceProvider services, string dashboardUrl, AppAccessToken accessToken, bool startedAtSignIn) =>
        DashboardTray.Start(
            services.GetRequiredService<ILogger<DashboardTray>>(),
            services.GetRequiredService<IHostApplicationLifetime>(),
            dashboardUrl,
            accessToken,
            services.GetRequiredService<IDesktopSettings>())
        ?? throw new InvalidOperationException("The dashboard window could not be created, so there is no way to open the dashboard.");

    public void ReportStartupFailure(Exception exception) => StartupFailure.Report(exception);
}
