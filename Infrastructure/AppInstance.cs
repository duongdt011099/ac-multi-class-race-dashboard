namespace MulticlassRace.Infrastructure;

/// <summary>
/// Which copy of the dashboard this process is. Normally there is only one (number 1). With
/// Dashboard:AllowMultipleInstances switched on, a developer can start more copies on one PC to try
/// the online lobby against itself; those extra copies get their own number, and with it their own
/// preferences (so a separate online nickname and player id), their own log file and a label on the
/// window and tray icon. They share the database and the game folder with the first copy.
/// Set once at startup, before anything reads it.
/// </summary>
public static class AppInstance
{
    public const string AllowMultipleSetting = "Dashboard:AllowMultipleInstances";

    public static int Number { get; private set; } = 1;

    /// <summary>A copy started next to the first one; it leaves shared background work to the first.</summary>
    public static bool IsSecondary => Number > 1;

    /// <summary>Appended to the names of files each copy keeps for itself; empty for the first copy.</summary>
    public static string FileSuffix => IsSecondary ? $"-instance{Number}" : string.Empty;

    /// <summary>Shown after the window and tray titles so the copies can be told apart; empty for the first copy.</summary>
    public static string TitleSuffix => IsSecondary ? $" (Instance {Number})" : string.Empty;

    internal static void Set(int number) => Number = Math.Max(1, number);
}
