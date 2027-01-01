using MulticlassRace.Infrastructure;
using MulticlassRace.Services.Updates;
using MulticlassRace.Web;

namespace MulticlassRace.Platform;

/// <summary>
/// Makes everything the dashboard needs from the operating system. Each program has one: Windows in
/// platforms/windows, Linux in platforms/linux. The core only knows these interfaces, so neither program
/// contains the other's code. <see cref="DashboardApp"/> calls the members in the order they are listed.
/// </summary>
public interface IPlatformFactory
{
    /// <summary>How this platform differs in what the pages show and how the game behaves.</summary>
    PlatformFeatures Features { get; }

    /// <summary>
    /// The folder for the database, settings, uploads and logs, or null to keep them where the program itself
    /// is, which must then be writable.
    /// </summary>
    string? DataDirectory { get; }

    /// <summary>Where the game and its files are.</summary>
    IGamePaths GamePaths { get; }

    /// <summary>Claims the app for this process. Null when another copy is running; that one was asked to show itself.</summary>
    ISingleInstance? TryClaimInstance();

    /// <summary>Whether the computer started the app, rather than the user.</summary>
    bool StartedAtSignIn(string[] args);

    /// <param name="isDevelopment">A development build must not touch the entry that starts the installed app.</param>
    IDesktopSettings CreateDesktopSettings(bool isDevelopment);

    /// <summary>What the user sees while the app starts.</summary>
    IStartupScreen CreateStartupScreen();

    /// <summary>
    /// Registers <see cref="IGameProcessMonitor"/>, <see cref="IGameProcessStarter"/>,
    /// <see cref="Services.AssettoCorsa.ISteamStatusService"/> and <see cref="IUpdateInstallerEnvironment"/>.
    /// </summary>
    void AddServices(IServiceCollection services);

    /// <summary>
    /// Adds what has to answer a request before the access guard refuses it. Only needed when the shell cannot
    /// give its browser the access cookie itself.
    /// </summary>
    void UseBeforeAccessGuard(IApplicationBuilder app, AppAccessToken accessToken);

    /// <summary>Shows the dashboard, now that it can be reached at <paramref name="dashboardUrl"/>.</summary>
    IDashboardShell StartShell(IServiceProvider services, string dashboardUrl, AppAccessToken accessToken, bool startedAtSignIn);

    /// <summary>Tells the user that the app could not start. It has already been logged.</summary>
    void ReportStartupFailure(Exception exception);
}

/// <summary>The claim that keeps a second copy from running. Released when disposed or when the process ends.</summary>
public interface ISingleInstance : IDisposable
{
    /// <summary>
    /// Runs <paramref name="onShowRequested"/> each time another copy was started. A request made before this
    /// was called is delivered straight away.
    /// </summary>
    void ListenForShowRequests(Action onShowRequested);
}

/// <summary>The progress shown while the app starts, until it is disposed.</summary>
public interface IStartupScreen : IStartupProgress, IDisposable;

/// <summary>The way the user gets to see the dashboard: its own window, or a browser.</summary>
public interface IDashboardShell : IDisposable
{
    /// <summary>Brings the dashboard to the user. Safe to call from any thread.</summary>
    void ShowDashboard();
}
