namespace MulticlassRace.Infrastructure;

/// <summary>
/// Where the app keeps what it writes. By default that is next to the executable, so there is one folder to
/// look in when something goes wrong, and the installer only has to leave those files alone. A platform whose
/// program folder is read-only names another one.
/// </summary>
internal static class AppPaths
{
    private static string? _ownDirectory;

    /// <summary>Set once at startup, before anything reads a path. Null keeps the default.</summary>
    public static void UseDataDirectory(string? directory) => _ownDirectory = directory;

    public static string DataDirectory => _ownDirectory ?? AppContext.BaseDirectory;

    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");

    public static string LogFilePath => Path.Combine(LogsDirectory, "dashboard.log");

    public static string BackupsDirectory => Path.Combine(DataDirectory, "backups");

    /// <summary>The folder a relative database path is in.</summary>
    public static string DatabaseDirectory(string contentRootPath) => _ownDirectory ?? contentRootPath;

    /// <summary>Uploaded pictures, or null to keep them below wwwroot.</summary>
    public static string? OwnUploadsDirectory => _ownDirectory is null ? null : Path.Combine(_ownDirectory, "uploads");

    /// <summary>Small remembered choices (see BrowserStorage), or null for their usual place in the user's profile.</summary>
    public static string? OwnBrowserStoragePath => _ownDirectory is null ? null : Path.Combine(_ownDirectory, "browser-storage.json");
}
