namespace MulticlassRace.Platforms.Linux;

/// <summary>Writes the .desktop files a Linux desktop reads: its application menu, and what starts at sign-in.</summary>
internal static class DesktopEntry
{
    private const string FileName = LinuxFolders.AppId + ".desktop";

    public static string MenuPath(LinuxFolders folders) => Path.Combine(folders.DataHome, "applications", FileName);

    public static string AutostartPath(LinuxFolders folders) => Path.Combine(folders.ConfigHome, "autostart", FileName);

    public static string IconPath(LinuxFolders folders) => Path.Combine(folders.Data, LinuxFolders.AppId + ".png");

    public static void Write(string path, LinuxFolders folders, string? argument = null)
    {
        // The icon in the AppImage is only there while the app runs, so the entry gets its own copy.
        var icon = Path.Combine(AppContext.BaseDirectory, LinuxFolders.AppId + ".png");

        if (File.Exists(icon))
        {
            File.Copy(icon, IconPath(folders), overwrite: true);
        }

        var command = Quote(LinuxFolders.Executable) + (argument is null ? string.Empty : " " + argument);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"""
            [Desktop Entry]
            Type=Application
            Name=Endurance Race Dashboard
            Comment=Multi-class championships for Assetto Corsa
            Exec={command}
            Icon={IconPath(folders)}
            Terminal=false
            Categories=Game;

            """.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// Quoted as the Desktop Entry specification asks: the characters a shell would act on are escaped, the
    /// backslashes of that are escaped once more because the value is a string, and % would start a field code.
    /// </summary>
    internal static string Quote(string path)
    {
        var escaped = string.Concat(path.Select(c => c is '"' or '`' or '$' or '\\' ? $"\\{c}" : c.ToString()));

        return $"\"{escaped.Replace("\\", "\\\\").Replace("%", "%%")}\"";
    }
}
