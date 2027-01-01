using System.Text.RegularExpressions;

namespace MulticlassRace.Platforms.Linux;

/// <param name="Root">Steam's own folder.</param>
/// <param name="Libraries">Every folder games are installed in, Steam's own first.</param>
internal sealed record SteamInstallation(string Root, IReadOnlyList<string> Libraries)
{
    /// <summary>Flatpak and Snap keep Steam in a sandbox, which starting Proton from outside may not get into.</summary>
    public bool IsSandboxed => Root.Contains("/.var/app/", StringComparison.Ordinal) || Root.Contains("/snap/", StringComparison.Ordinal);
}

/// <summary>Reads where Steam has installed things from Steam's own files.</summary>
internal sealed class SteamLibraries
{
    public const string AssettoCorsaAppId = "244210";

    private static readonly string[] Places =
    [
        ".steam/root",
        ".steam/steam",
        ".local/share/Steam",
        ".var/app/com.valvesoftware.Steam/.local/share/Steam",
        "snap/steam/common/.local/share/Steam"
    ];

    public IReadOnlyList<SteamInstallation> FindInstallations()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        return Places
            .Select(place => Path.Combine(home, place))
            .Where(place => Directory.Exists(Path.Combine(place, "steamapps")))
            .Select(RealPath)
            .Distinct()
            .Select(root => new SteamInstallation(root, FindLibraries(root)))
            .ToList();
    }

    /// <summary>The install folder of an app, or null when it is not installed in any of these libraries.</summary>
    public static string? FindApp(IEnumerable<string> libraries, string appId) =>
        libraries
            .Select(library => (library, folder: ReadValue(Path.Combine(library, "steamapps", $"appmanifest_{appId}.acf"), "installdir")))
            .Where(app => app.folder is not null)
            .Select(app => Path.Combine(app.library, "steamapps", "common", app.folder!))
            .FirstOrDefault(Directory.Exists);

    /// <summary>The first value with this name in one of Steam's text files, or null.</summary>
    public static string? ReadValue(string file, string key) => ReadValues(file, key).FirstOrDefault();

    /// <summary>The path without symbolic links, so that one folder is not taken for two.</summary>
    public static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(full);

        if (parent is null)
        {
            return full;
        }

        full = Path.Combine(RealPath(parent), Path.GetFileName(full));

        try
        {
            return Directory.ResolveLinkTarget(full, returnFinalTarget: true) is { } target ? RealPath(target.FullName) : full;
        }
        catch (IOException)
        {
            return full;
        }
    }

    private static List<string> FindLibraries(string root) =>
        ReadValues(Path.Combine(root, "steamapps", "libraryfolders.vdf"), "path")
            .Where(Directory.Exists)
            .Select(RealPath)
            .Prepend(root)
            .Distinct()
            .ToList();

    private static List<string> ReadValues(string file, string key)
    {
        try
        {
            return Regex.Matches(File.ReadAllText(file), $"\"{Regex.Escape(key)}\"\\s+\"((?:\\\\.|[^\"\\\\])*)\"", RegexOptions.IgnoreCase)
                .Select(match => Regex.Replace(match.Groups[1].Value, @"\\(.)", "$1"))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
