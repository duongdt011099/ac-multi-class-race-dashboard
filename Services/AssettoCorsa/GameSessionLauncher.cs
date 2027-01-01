using Microsoft.Extensions.Logging;
using MulticlassRace.Builders;
using MulticlassRace.Platform;

namespace MulticlassRace.Services.AssettoCorsa;

/// <summary>
/// Writes the race.ini for the session and starts Assetto Corsa.
///
/// This runs in the same process and desktop session as the dashboard, which is why it works at
/// all: the game needs an interactive desktop, so this is why the dashboard runs as a normal app
/// that starts when you sign in, rather than as a Windows service.
/// </summary>
public sealed class GameSessionLauncher : IGameSessionLauncher
{
    private readonly IGameProcessStarter _starter;
    private readonly ILogger<GameSessionLauncher> _logger;

    public GameSessionLauncher(IGameProcessStarter starter, ILogger<GameSessionLauncher> logger)
    {
        _starter = starter;
        _logger = logger;
    }

    public async Task LaunchAsync(string gamePath, string executablePath, string raceIni, string? sessionManifest = null)
    {
        var gameDirectory = Path.GetFullPath(gamePath);
        var executable = Path.GetFullPath(executablePath);
        var allowedExecutables = new[]
        {
            Path.GetFullPath(GameFiles.Combine(gameDirectory, "acs.exe")),
            Path.GetFullPath(GameFiles.Combine(gameDirectory, "AssettoCorsa.exe"))
        };

        if (allowedExecutables.Contains(executable, StringComparer.OrdinalIgnoreCase) is false)
        {
            throw new InvalidOperationException(AppText.Get("err.exeOutside"));
        }

        if (File.Exists(executable) is false)
        {
            throw new InvalidOperationException(AppText.Get("err.exeMissing", executable));
        }

        var documents = PlatformContext.GamePaths.DocumentsDirectory;

        if (string.IsNullOrWhiteSpace(documents))
        {
            throw new InvalidOperationException(AppText.Get("err.noDocuments"));
        }

        var configDirectory = GameFiles.Combine(documents, "Assetto Corsa", "cfg");
        Directory.CreateDirectory(configDirectory);
        File.WriteAllText(GameFiles.Combine(configDirectory, "race.ini"), raceIni);

        if (sessionManifest is not null)
        {
            File.WriteAllText(Path.Combine(configDirectory, SessionManifestBuilder.FileName), sessionManifest);
        }

        await _starter.StartAsync(executable, gameDirectory);

        _logger.LogInformation("Started Assetto Corsa for {RaceIni}.", Path.Combine(configDirectory, "race.ini"));
    }
}
