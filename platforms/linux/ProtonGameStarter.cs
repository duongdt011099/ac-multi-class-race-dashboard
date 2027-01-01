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

    /// <summary>
    /// Custom Shaders Patch finds the game's functions by their names in acs.pdb. The PDB reader of newer Wine
    /// versions leaves out some of those names, and the patch then stops with "Failed to patch Assetto Corsa". This
    /// brings back the older reader, which has them all; a Wine without it ignores the variable.
    /// </summary>
    private const string OldSymbolReader = "WINE_DBGHELP_OLD_PDB";

    /// <summary>The fonts Custom Shaders Patch takes from Windows. Without Verdana it crashes the game while loading.</summary>
    private static readonly string[] ShadersPatchFonts = ["verdana.ttf", "verdanai.ttf", "segoeui.ttf"];

    /// <summary>Comes with Wine, and is the closest thing to Verdana that every prefix has.</summary>
    private const string SubstituteFont = "tahoma.ttf";

    /// <summary>A Proton that cannot run at all gives up within this time; the game itself runs for much longer.</summary>
    private static readonly TimeSpan FailureWindow = TimeSpan.FromSeconds(3);

    public async Task StartAsync(string executablePath, string gameDirectory)
    {
        if (paths.Proton is not { ProtonPath: { } protonPath } proton)
        {
            throw new InvalidOperationException(AppText.Get("err.noProton"));
        }

        AddMissingFonts(proton);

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

    /// <summary>Only what is missing: fonts the user installed, for example with winetricks, stay.</summary>
    private void AddMissingFonts(ProtonInstallation proton)
    {
        var folder = Path.Combine(proton.CompatDataPath, "pfx", "drive_c", "windows", "Fonts");

        try
        {
            var substitute = GameFiles.Combine(folder, SubstituteFont);

            foreach (var font in ShadersPatchFonts.Select(name => GameFiles.Combine(folder, name)).Where(font => !File.Exists(font)))
            {
                File.Copy(substitute, font);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without Custom Shaders Patch the game does not need them.
            logger.LogWarning(ex, "The fonts for Custom Shaders Patch could not be added to {Folder}.", folder);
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

        environment.TryAdd(OldSymbolReader, "1");

        environment.TryGetValue("WINEDLLOVERRIDES", out var overrides);

        if (overrides?.Contains("dwrite", StringComparison.OrdinalIgnoreCase) is not true)
        {
            environment["WINEDLLOVERRIDES"] = string.IsNullOrEmpty(overrides) ? ShadersPatchOverride : $"{overrides};{ShadersPatchOverride}";
        }
    }
}
