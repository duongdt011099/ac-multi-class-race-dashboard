using MulticlassRace.Infrastructure;
using MulticlassRace.Platform;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Updates;
using MulticlassRace.Web;

namespace MulticlassRace.Platforms.Linux;

/// <summary>The Linux side of the dashboard: shown in the user's browser, with the game running in Steam's Proton.</summary>
internal sealed class LinuxPlatformFactory : IPlatformFactory
{
    /// <summary>In the entry that starts the app at sign-in. Then it only runs; the user did not ask to see it.</summary>
    public const string AutostartArgument = "--autostart";

    private readonly LinuxFolders _folders = new();
    private readonly LinuxGamePaths _gamePaths;
    private readonly BrowserSignIn _signIn = new();

    public LinuxPlatformFactory() => _gamePaths = new LinuxGamePaths(new SteamLibraries(), _folders);

    public PlatformFeatures Features { get; } = new()
    {
        HasOwnWindow = false,
        InstallsUpdates = false,
        HasCaseSensitiveFiles = true,
        TextVariant = "linux",
        // Proton prepares its container and prefix before the game shows up.
        GameStartTimeout = TimeSpan.FromMinutes(2),
        GameRestartWindow = TimeSpan.FromMinutes(3)
    };

    // The program itself is in a read-only AppImage.
    public string? DataDirectory => _folders.Data;

    public IGamePaths GamePaths => _gamePaths;

    public ISingleInstance? TryClaimInstance() => LinuxSingleInstance.TryClaimOrHandOver(_folders.Runtime);

    public bool StartedAtSignIn(string[] args) => args.Contains(AutostartArgument, StringComparer.OrdinalIgnoreCase);

    public IDesktopSettings CreateDesktopSettings(bool isDevelopment)
    {
        var settings = new LinuxDesktopSettings(_folders);

        if (!isDevelopment)
        {
            settings.SyncAutostart();
        }

        return settings;
    }

    public IStartupScreen CreateStartupScreen() => new ConsoleStartupScreen();

    public void AddServices(IServiceCollection services)
    {
        services.AddSingleton(_folders);
        services.AddSingleton(_gamePaths);
        services.AddSingleton<IGameProcessMonitor, LinuxGameProcessMonitor>();
        services.AddSingleton<IGameProcessStarter, ProtonGameStarter>();
        services.AddSingleton<ISteamStatusService, LinuxSteamStatusService>();
        services.AddSingleton<IUpdateInstallerEnvironment, LinuxUpdateEnvironment>();
        services.AddSingleton<LuaAppInstaller>();
        services.AddSingleton<IGameSetup, LinuxGameSetup>();
        services.AddHostedService<LuaAppUpdateWorker>();

        // An open dashboard page keeps its connection, which would hold up quitting for half a minute.
        services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(2));
    }

    public void UseBeforeAccessGuard(IApplicationBuilder app, AppAccessToken accessToken) => _signIn.Use(app, accessToken);

    public IDashboardShell StartShell(IServiceProvider services, string dashboardUrl, AppAccessToken accessToken, bool startedAtSignIn)
    {
        var shell = new BrowserShell(dashboardUrl, _signIn, _folders, services.GetRequiredService<ILogger<BrowserShell>>());

        if (!startedAtSignIn)
        {
            shell.ShowDashboard();
        }

        return shell;
    }

    public void ReportStartupFailure(Exception exception)
    {
        var message = $"The Endurance Race dashboard could not start: {exception.Message}";
        Console.Error.WriteLine(message);
        LinuxProcess.TryStart("notify-send", "Endurance Race Dashboard", message);
    }
}
