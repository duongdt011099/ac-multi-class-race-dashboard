using MulticlassRace.Platform;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Updates;

namespace MulticlassRace.Platforms.Linux;

/// <summary>Programs in Wine are normal Linux processes, so the game can be found among them.</summary>
internal sealed class LinuxGameProcessMonitor : IGameProcessMonitor
{
    private static readonly string[] GameExecutables = ["acs.exe", "AssettoCorsa.exe"];

    public bool IsGameRunning() => LinuxProcess.RunningCommands().Any(IsGame);

    // Only the program itself counts. Proton's own scripts also have acs.exe on their command line, further along.
    internal static bool IsGame(string command)
    {
        var path = command.Trim().Trim('"');
        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

        return GameExecutables.Contains(name, StringComparer.OrdinalIgnoreCase);
    }
}

internal sealed class LinuxSteamStatusService : ISteamStatusService
{
    public bool IsRunning() => LinuxProcess.IsRunning("steam");
}

/// <summary>The app does not replace itself yet; the update dialog links to the release.</summary>
internal sealed class LinuxUpdateEnvironment(IGameProcessMonitor game) : IUpdateInstallerEnvironment
{
    public bool IsGameRunning() => game.IsGameRunning();

    public bool HasLegacyService() => false;

    public void Launch(string installerPath, string arguments) => throw new NotSupportedException();
}
