using MulticlassRace.Platform;

namespace MulticlassRace.Platforms.Linux;

/// <summary>
/// The game is in a Steam library, and it keeps its documents in the Proton prefix, not in the user's own
/// Documents folder.
/// </summary>
internal sealed class LinuxGamePaths(SteamLibraries steam) : IGamePaths
{
    private readonly Lock _gate = new();
    private string? _gameFolder;
    private ProtonInstallation? _proton;
    private string? _documents;

    /// <summary>Null until the game was found and has been started with Proton once.</summary>
    public ProtonInstallation? Proton
    {
        get
        {
            lock (_gate)
            {
                // Looked for again until it is complete: the user may be starting the game for the first time right now.
                if (_proton?.ProtonPath is null && _gameFolder is not null)
                {
                    _proton = ProtonInstallation.Find(steam.FindInstallations(), _gameFolder);
                }

                return _proton;
            }
        }
    }

    public string? DocumentsDirectory
    {
        get
        {
            lock (_gate)
            {
                return _documents ??= Proton?.FindDocuments();
            }
        }
    }

    public string? LocalAppDataDirectory => Proton is { } proton ? Path.Combine(proton.UserDirectory, "AppData", "Local") : null;

    public IEnumerable<string> FindGameFolders() =>
        steam.FindInstallations()
            .SelectMany(installation => installation.Libraries)
            .Distinct()
            .Select(library => SteamLibraries.FindApp([library], SteamLibraries.AssettoCorsaAppId)
                ?? Path.Combine(library, "steamapps", "common", "assettocorsa"));

    public void UseGameFolder(string? gameFolder)
    {
        lock (_gate)
        {
            _gameFolder = gameFolder;
            _proton = null;
            _documents = null;
        }
    }

    public IReadOnlyList<string> BrowseRoots =>
        new[] { "/mnt", "/media", "/run/media" }
            .Where(Directory.Exists)
            .Prepend("/")
            .Prepend(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
            .ToList();
}
