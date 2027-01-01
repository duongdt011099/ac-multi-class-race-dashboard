namespace MulticlassRace.Platform;

/// <summary>Whether Assetto Corsa is running, however this platform runs it.</summary>
public interface IGameProcessMonitor
{
    bool IsGameRunning();
}

/// <summary>Starts the game's executable the way this platform has to.</summary>
public interface IGameProcessStarter
{
    /// <summary>Throws an <see cref="InvalidOperationException"/> with a message for the user when it cannot.</summary>
    Task StartAsync(string executablePath, string gameDirectory);
}

/// <summary>Where the game and the files it shares with the dashboard are on this platform.</summary>
public interface IGamePaths
{
    /// <summary>The Documents folder as the game sees it, or null when it is not known (yet).</summary>
    string? DocumentsDirectory { get; }

    /// <summary>The per-user application data folder as Content Manager sees it, or null when it is not known (yet).</summary>
    string? LocalAppDataDirectory { get; }

    /// <summary>The folders worth trying when nobody said where the game is, best first. They need not exist.</summary>
    IEnumerable<string> FindGameFolders();

    /// <summary>Told which game folder is used, or null when there is none. Other folders can depend on it.</summary>
    void UseGameFolder(string? gameFolder);

    /// <summary>The path under which the game can read <paramref name="file"/>, one of the dashboard's own files.</summary>
    string ShareWithGame(string file);

    /// <summary>The places a folder picker starts from, or null to list the drives.</summary>
    IReadOnlyList<string>? BrowseRoots { get; }
}
