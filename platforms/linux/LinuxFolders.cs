namespace MulticlassRace.Platforms.Linux;

/// <summary>The dashboard's folders in the user's home, where the XDG specification puts them.</summary>
internal sealed class LinuxFolders
{
    public const string AppId = "endurance-race-dashboard";

    public LinuxFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        DataHome = Xdg("XDG_DATA_HOME", Path.Combine(home, ".local", "share"));
        ConfigHome = Xdg("XDG_CONFIG_HOME", Path.Combine(home, ".config"));
        Data = Path.Combine(DataHome, AppId);
        Runtime = Path.Combine(Xdg("XDG_RUNTIME_DIR", Data), AppId);

        // The database and the settings are the user's alone.
        const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(Data, Private);
        Directory.CreateDirectory(Runtime, Private);
    }

    public string DataHome { get; }

    public string ConfigHome { get; }

    /// <summary>The database, settings, uploads and logs.</summary>
    public string Data { get; }

    /// <summary>What only matters while the app runs.</summary>
    public string Runtime { get; }

    /// <summary>The program as the user started it: the AppImage, which can be anywhere, or the bare executable.</summary>
    public static string Executable =>
        Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } appImage
            ? appImage
            : Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, AppId);

    // The specification says to ignore a relative path.
    private static string Xdg(string variable, string fallback) =>
        Environment.GetEnvironmentVariable(variable) is { } value && Path.IsPathRooted(value) ? value : fallback;
}
