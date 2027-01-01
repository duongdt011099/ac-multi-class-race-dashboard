using Microsoft.Win32;
using MulticlassRace.Platform;

namespace MulticlassRace.Platforms.Windows;

/// <summary>The game and the dashboard share the user's own folders; Steam's place is in the registry.</summary>
public sealed class WindowsGamePaths : IGamePaths
{
    private static readonly string[] GameFolderNames = ["Assetto Corsa", "assettocorsa"];

    public string? DocumentsDirectory { get; } = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public string? LocalAppDataDirectory { get; } = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public IReadOnlyList<string>? BrowseRoots => null;

    public void UseGameFolder(string? gameFolder)
    {
    }

    public string ShareWithGame(string file) => file;

    /// <summary>
    /// The places Assetto Corsa ends up when nobody is asked. Steam is checked first because it owns
    /// the library location in the registry, and the game is rarely installed under Program Files.
    /// </summary>
    public IEnumerable<string> FindGameFolders()
    {
        foreach (var steamPath in SteamPaths())
        {
            // Both spellings are in the wild: retail Steam installs use "Assetto Corsa", while plenty
            // of existing installs - including a lot of sim racing setups - use "assettocorsa".
            foreach (var folderName in GameFolderNames)
            {
                yield return Path.Combine(steamPath, "steamapps", "common", folderName);
            }
        }

        foreach (var programFiles in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        })
        {
            if (string.IsNullOrWhiteSpace(programFiles))
            {
                continue;
            }

            foreach (var folderName in GameFolderNames)
            {
                yield return Path.Combine(programFiles, "Steam", "steamapps", "common", folderName);
            }
        }

        foreach (var folderName in GameFolderNames)
        {
            yield return Path.Combine("C:\\", folderName);
        }
    }

    /// <summary>
    /// Steam is a 32-bit program, so on a 64-bit machine it records its path in the 32-bit view of the
    /// registry. Both views are read rather than assuming, because getting this wrong silently costs
    /// auto-detection.
    /// </summary>
    private static IEnumerable<string> SteamPaths()
    {
        foreach (var path in new[]
        {
            ReadSteamPath(RegistryHive.CurrentUser, RegistryView.Default),
            ReadSteamPath(RegistryHive.LocalMachine, RegistryView.Registry32),
            ReadSteamPath(RegistryHive.LocalMachine, RegistryView.Registry64)
        })
        {
            if (string.IsNullOrWhiteSpace(path) is false)
            {
                yield return path.Trim();
            }
        }
    }

    private static string? ReadSteamPath(RegistryHive hive, RegistryView view)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(@"Software\Valve\Steam");

            return key?.GetValue("SteamPath") as string;
        }
        catch
        {
            // No permission, or no Steam on this machine. Auto-detection is best effort by nature.
            return null;
        }
    }
}
