namespace MulticlassRace.Infrastructure;

/// <summary>
/// Where the app writes its log. It lives next to the executable so there is one folder to look in
/// when something goes wrong, and the installer only has to leave that folder alone.
/// </summary>
internal static class AppPaths
{
    public static string LogsDirectory => Path.Combine(AppContext.BaseDirectory, "logs");

    /// <summary>Extra copies (multiple instances allowed) write their own log so they do not fight over one file.</summary>
    public static string LogFilePath => Path.Combine(LogsDirectory, $"dashboard{AppInstance.FileSuffix}.log");
}
