using MulticlassRace.Platform;

namespace MulticlassRace.Platforms.Linux;

/// <summary>
/// What Steam made to run Assetto Corsa: the prefix (the game's own "Windows"), the Proton version that made it,
/// and the runtime container that Proton asks for.
/// </summary>
/// <param name="CompatDataPath">The folder with the prefix and what Proton remembers about it.</param>
/// <param name="ProtonPath">Null when it cannot be told which Proton belongs to the prefix.</param>
/// <param name="RuntimeEntryPoint">Null when this Proton runs without a container, or it is not installed.</param>
internal sealed record ProtonInstallation(
    SteamInstallation Steam,
    string CompatDataPath,
    string? ProtonPath,
    string? RuntimeEntryPoint)
{
    public string UserDirectory => Path.Combine(CompatDataPath, "pfx", "drive_c", "users", "steamuser");

    /// <summary>Null when the game has never been started with Proton.</summary>
    public static ProtonInstallation? Find(IReadOnlyList<SteamInstallation> installations, string gameFolder)
    {
        var game = SteamLibraries.RealPath(gameFolder);

        // The prefix is in the library the game is in. A game that was moved out of Steam still has its old one.
        var candidates =
            from steam in installations
            from library in steam.Libraries
            let compatData = Path.Combine(library, "steamapps", "compatdata", SteamLibraries.AssettoCorsaAppId)
            where Directory.Exists(Path.Combine(compatData, "pfx"))
            orderby game.StartsWith(library + "/", StringComparison.Ordinal) descending
            select (steam, compatData);

        foreach (var (steam, compatData) in candidates)
        {
            var proton = FindProton(compatData);

            return new ProtonInstallation(steam, compatData, proton, proton is null ? null : FindRuntime(steam, proton));
        }

        return null;
    }

    /// <summary>The Documents folder in the prefix: the one the game already uses, else the one there is.</summary>
    public string? FindDocuments()
    {
        var folders = new[] { "Documents", "My Documents" }
            .Select(name => GameFiles.Combine(UserDirectory, name))
            .Where(Directory.Exists)
            .ToList();

        return folders.FirstOrDefault(folder => Directory.Exists(GameFiles.Combine(folder, "Assetto Corsa"))) ?? folders.FirstOrDefault();
    }

    /// <summary>
    /// Proton writes down which version last used the prefix, as paths into its own folder. Starting the game
    /// with another version could change the prefix, or fail on it.
    /// </summary>
    private static string? FindProton(string compatData)
    {
        try
        {
            foreach (var line in File.ReadLines(Path.Combine(compatData, "config_info")).Where(Path.IsPathRooted))
            {
                for (var folder = line.TrimEnd('/'); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
                {
                    if (File.Exists(Path.Combine(folder, "proton")))
                    {
                        return folder;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never started, or not readable: the same to the user.
        }

        return null;
    }

    private static string? FindRuntime(SteamInstallation steam, string proton)
    {
        var appId = SteamLibraries.ReadValue(Path.Combine(proton, "toolmanifest.vdf"), "require_tool_appid");
        var folder = appId is null ? null : SteamLibraries.FindApp(steam.Libraries, appId);
        var entryPoint = folder is null ? null : Path.Combine(folder, "_v2-entry-point");

        return File.Exists(entryPoint) ? entryPoint : null;
    }
}
