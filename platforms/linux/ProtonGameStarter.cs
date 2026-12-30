using System.Diagnostics;
using MulticlassRace.Platform;
using MulticlassRace.Services.Localization;

namespace MulticlassRace.Platforms.Linux;

/// <summary>
/// Starts acs.exe the way Steam starts a Windows game: through the Proton version that belongs to the game's
/// prefix, inside the container that version asks for. Asking Steam itself to start the game would open Assetto
/// Corsa's own launcher instead of the session. platforms/linux/proton-test tries the same thing step by step.
/// </summary>
internal sealed class ProtonGameStarter(LinuxGamePaths paths, LinuxFolders folders, ILogger<ProtonGameStarter> logger) : IGameProcessStarter
{
    private const string Verb = "waitforexitandrun";

    /// <summary>Custom Shaders Patch is loaded through its own dwrite.dll, which Wine ignores unless told otherwise.</summary>
    private const string ShadersPatchOverride = "dwrite=n,b";

    /// <summary>A Proton that cannot run at all gives up within this time; the game itself runs for much longer.</summary>
    private static readonly TimeSpan FailureWindow = TimeSpan.FromSeconds(3);

    public async Task StartAsync(string executablePath, string gameDirectory)
    {
        if (paths.Proton is not { ProtonPath: { } protonPath } proton)
        {
            throw new InvalidOperationException(AppText.Get("err.noProton"));
        }

        List<string> command = [Path.Combine(protonPath, "proton"), Verb, executablePath];

        if (proton.RuntimeEntryPoint is { } runtime)
        {
            command = [runtime, $"--verb={Verb}", "--", .. command];
        }

        // Through a shell only for the log, which goes on after the dashboard has been closed. The command is
        // passed as arguments, so nothing in a path is ever read as shell code.
        var log = Path.Combine(folders.Data, "logs", "proton.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);

        var info = LinuxProcess.CreateStartInfo("/bin/sh", ["-c", "log=$1; shift; exec \"$@\" >\"$log\" 2>&1 </dev/null", "sh", log, .. command]);
        info.WorkingDirectory = gameDirectory;
        AddSteamEnvironment(info.Environment, proton, gameDirectory);

        logger.LogInformation("Starting Assetto Corsa with {Command}", string.Join(' ', command));

        using var process = Process.Start(info) ?? throw new InvalidOperationException(AppText.Get("err.protonFailed", log));
        using var timeout = new CancellationTokenSource(FailureWindow);

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (process.ExitCode != 0)
        {
            logger.LogWarning("Proton ended at once with exit code {ExitCode}; see {Log}.", process.ExitCode, log);
            throw new InvalidOperationException(AppText.Get("err.protonFailed", log));
        }
    }

    private static void AddSteamEnvironment(IDictionary<string, string?> environment, ProtonInstallation proton, string gameDirectory)
    {
        environment["STEAM_COMPAT_DATA_PATH"] = proton.CompatDataPath;
        environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = proton.Steam.Root;
        environment["STEAM_COMPAT_INSTALL_PATH"] = gameDirectory;
        environment["STEAM_COMPAT_LIBRARY_PATHS"] = string.Join(':', proton.Steam.Libraries.Select(library => Path.Combine(library, "steamapps")));
        environment["STEAM_COMPAT_APP_ID"] = SteamLibraries.AssettoCorsaAppId;
        environment["SteamAppId"] = SteamLibraries.AssettoCorsaAppId;
        environment["SteamGameId"] = SteamLibraries.AssettoCorsaAppId;

        environment.TryGetValue("WINEDLLOVERRIDES", out var overrides);

        if (overrides?.Contains("dwrite", StringComparison.OrdinalIgnoreCase) is not true)
        {
            environment["WINEDLLOVERRIDES"] = string.IsNullOrEmpty(overrides) ? ShadersPatchOverride : $"{overrides};{ShadersPatchOverride}";
        }
    }
}
