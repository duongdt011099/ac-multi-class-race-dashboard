using Microsoft.Extensions.Options;
using MulticlassRace.BackgroundServices;
using MulticlassRace.Configuration;

namespace MulticlassRace.Services.Updates;

/// <summary>Where the startup update reports what it is doing: the splash screen.</summary>
public interface IStartupProgress
{
    /// <param name="status">The line shown to the user.</param>
    /// <param name="percent">0-100, or null for "busy, no idea how long".</param>
    /// <param name="detail">A smaller second line, such as the downloaded size.</param>
    void Report(string status, int? percent = null, string? detail = null);

    /// <summary>Makes the progress visible even when the app was started in the background.</summary>
    void Reveal();
}

/// <summary>
/// The update every start goes through, before the dashboard opens: check GitHub, and when there is a
/// newer release, download it, verify it and run its installer silently. The installer shows its own
/// splash screen while it replaces the files and then starts the new version, so the caller just exits.
///
/// Updating is required, but never at the cost of starting: being offline, a failed download or a
/// release without an installer all end in the current version opening as usual.
/// </summary>
public sealed class StartupUpdater
{
    private static readonly TimeSpan MessagePause = TimeSpan.FromSeconds(2.5);

    private readonly UpdateCheckWorker _checker;
    private readonly UpdateStateService _state;
    private readonly UpdateInstallerService _installer;
    private readonly IUpdateInstallerEnvironment _environment;
    private readonly IOptions<UpdateCheckOptions> _options;
    private readonly ILogger<StartupUpdater> _logger;

    public StartupUpdater(
        UpdateCheckWorker checker,
        UpdateStateService state,
        UpdateInstallerService installer,
        IUpdateInstallerEnvironment environment,
        IOptions<UpdateCheckOptions> options,
        ILogger<StartupUpdater> logger)
    {
        _checker = checker;
        _state = state;
        _installer = installer;
        _environment = environment;
        _options = options;
        _logger = logger;
    }

    /// <summary>The pause after a message the user should be able to read. Zero in tests.</summary>
    internal TimeSpan Pause { get; init; } = MessagePause;

    /// <summary>How long a start at sign-in keeps retrying while GitHub cannot be reached. Short, because the dashboard only opens afterwards.</summary>
    internal TimeSpan OfflineRetryWindow { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>The wait between those retries.</summary>
    internal TimeSpan OfflineRetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Plays the splash screen's update steps with a made-up release and download, so the screen can be
    /// seen without a newer release on GitHub (start the app with --update-demo). Nothing is downloaded
    /// or installed; the app then starts as usual.
    /// </summary>
    public static async Task RunDemoAsync(IStartupProgress progress, CancellationToken cancellationToken = default)
    {
        const string version = "9.9.9";
        const long total = 48L * 1024 * 1024;

        progress.Reveal();
        progress.Report(AppText.Get("startup.checking"));
        await Task.Delay(TimeSpan.FromSeconds(1.5), cancellationToken);

        for (var percent = 0; percent <= 100; percent += 2)
        {
            var received = total * percent / 100;
            progress.Report(
                AppText.Get("startup.downloading", version),
                percent,
                AppText.Get("update.progressOf", FormatSize(received), FormatSize(total)));
            await Task.Delay(80, cancellationToken);
        }

        progress.Report(AppText.Get("startup.installing", version), 100);
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
    }

    /// <param name="waitForNetwork">Keep asking for a while when GitHub cannot be reached: a start at sign-in.</param>
    /// <returns>True when the installer has been started and the app must exit to let it work.</returns>
    public async Task<bool> RunAsync(IStartupProgress progress, bool waitForNetwork, CancellationToken cancellationToken = default)
    {
        var options = _options.Value;

        if (!options.Enabled || !options.IsConfigured)
        {
            return false;
        }

        progress.Report(AppText.Get("startup.checking"));

        try
        {
            await _checker.CheckNowAsync(cancellationToken);

            // A start at sign-in runs a few seconds after logon, usually before the network is up: keep
            // asking for a moment instead of giving up at once. A start the user asked for opens without waiting.
            if (waitForNetwork && _state.Current is { CouldNotConnect: true })
            {
                _logger.LogInformation("GitHub is not reachable yet after sign-in; retrying the update check for up to {Window}.", OfflineRetryWindow);
                var giveUpAt = DateTimeOffset.UtcNow + OfflineRetryWindow;

                while (_state.Current is { CouldNotConnect: true } && DateTimeOffset.UtcNow < giveUpAt)
                {
                    await Task.Delay(OfflineRetryDelay, cancellationToken);
                    await _checker.CheckNowAsync(cancellationToken);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "The startup update check failed; starting the current version.");
            return false;
        }

        if (_state.Current is { CouldNotConnect: true })
        {
            _logger.LogInformation("GitHub could not be reached at startup; starting the current version.");
        }

        if (_state.Current is not { IsUpdateAvailable: true, Installer: not null, LatestVersion: { } version } update)
        {
            return false;
        }

        // Installing also replaces the Lua app inside the game folder, and the running game would pick
        // that up mid-session. The update is offered again from the dashboard and at the next start.
        if (_environment.IsGameRunning())
        {
            _logger.LogInformation("Update {Version} postponed: Assetto Corsa is running.", version);
            await ShowAsync(progress, AppText.Get("startup.updatePostponedGame", version), cancellationToken);
            return false;
        }

        if (_environment.HasLegacyService())
        {
            _logger.LogInformation("Update {Version} postponed: the old Windows service is still installed.", version);
            await ShowAsync(progress, AppText.Get("err.update.oldService"), cancellationToken);
            return false;
        }

        progress.Reveal();
        progress.Report(AppText.Get("startup.downloading", version), 0);

        void OnChanged()
        {
            if (_installer.Phase != UpdateInstallPhase.Downloading)
            {
                return;
            }

            var total = _installer.TotalBytes;
            var detail = total > 0
                ? AppText.Get("update.progressOf", FormatSize(_installer.ReceivedBytes), FormatSize(total))
                : null;

            progress.Report(AppText.Get("startup.downloading", version), _installer.ProgressPercent, detail);
        }

        _installer.Changed += OnChanged;

        try
        {
            await _installer.DownloadAsync(update, cancellationToken);
        }
        finally
        {
            _installer.Changed -= OnChanged;
        }

        if (_installer.Phase != UpdateInstallPhase.Ready)
        {
            _logger.LogWarning("Update {Version} could not be downloaded at startup: {Error}", version, _installer.Error);
            await ShowAsync(progress, AppText.Get("startup.updateFailed"), cancellationToken, _installer.Error);
            return false;
        }

        progress.Report(AppText.Get("startup.installing", version), 100);

        if (!_installer.TryLaunchInstaller(out var error))
        {
            await ShowAsync(progress, AppText.Get("startup.updateFailed"), cancellationToken, error);
            return false;
        }

        _logger.LogInformation("Update {Version} installer started at startup; exiting so it can replace the files.", version);
        return true;
    }

    private async Task ShowAsync(IStartupProgress progress, string message, CancellationToken cancellationToken, string? detail = null)
    {
        progress.Report(message, null, detail);

        if (Pause > TimeSpan.Zero)
        {
            await Task.Delay(Pause, cancellationToken);
        }
    }

    private static string FormatSize(long bytes) =>
        multi_class_race_dashboard.Components.UpdateNotification.FormatSize(bytes);
}
