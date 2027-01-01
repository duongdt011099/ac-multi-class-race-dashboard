namespace MulticlassRace.Platform;

/// <summary>What a platform does differently, for the pages and services that have to know.</summary>
public sealed record PlatformFeatures
{
    /// <summary>The dashboard has its own window, whose buttons the page draws. Without it, it is a tab in a browser.</summary>
    public bool HasOwnWindow { get; init; } = true;

    /// <summary>Updates are downloaded and installed by the app. Otherwise the user only gets a link to the release.</summary>
    public bool InstallsUpdates { get; init; } = true;

    /// <summary>
    /// Texts below this key in the translation files replace the normal ones: with "linux", "linux.settings.title"
    /// is shown for "settings.title". Null when there are none.
    /// </summary>
    public string? TextVariant { get; init; }

    /// <summary>File names differ by case, while the game and its mods do not care about it.</summary>
    public bool HasCaseSensitiveFiles { get; init; }

    /// <summary>A game that has not shown up by then did not start.</summary>
    public TimeSpan GameStartTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>How long after a launch the game can still (re)appear and belong to it. Steam may close it and start it again.</summary>
    public TimeSpan GameRestartWindow { get; init; } = TimeSpan.FromSeconds(60);
}

/// <summary>
/// The platform the app is running on. Set once by <see cref="DashboardApp"/>, before anything else runs. It is
/// static because static helpers and components need it; what can be injected is registered by the
/// <see cref="IPlatformFactory"/> instead.
/// </summary>
public static class PlatformContext
{
    public static PlatformFeatures Features { get; private set; } = new();

    public static IGamePaths GamePaths { get; private set; } = new UserFolderGamePaths();

    internal static void Use(IPlatformFactory factory)
    {
        Features = factory.Features;
        GamePaths = factory.GamePaths;
    }

    /// <summary>Until a platform is set, as in tests: the user's own folders, and no idea where the game is.</summary>
    private sealed class UserFolderGamePaths : IGamePaths
    {
        public string? DocumentsDirectory => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        public string? LocalAppDataDirectory => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        public IReadOnlyList<string>? BrowseRoots => null;

        public IEnumerable<string> FindGameFolders() => [];

        public void UseGameFolder(string? gameFolder)
        {
        }

        public string ShareWithGame(string file) => file;
    }
}
