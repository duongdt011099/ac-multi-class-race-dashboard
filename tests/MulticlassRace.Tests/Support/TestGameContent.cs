using Microsoft.Extensions.Logging.Abstractions;
using MulticlassRace.Services.Online;

namespace MulticlassRace.Tests.Support;

/// <summary>A pretend Assetto Corsa "content" folder in the temp directory, one per dashboard in a test.</summary>
public sealed class TestGameContent : IGameContentFolders, IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "mcr-tests", "content-" + Guid.NewGuid().ToString("N"));

    public TestGameContent()
    {
        Directory.CreateDirectory(Root);
    }

    public string Root => Path.Combine(_base, "content");

    public Task<string?> GetContentRootAsync() => Task.FromResult<string?>(Root);

    public string TrackFolder(string id) => Path.Combine(Root, LobbyContentRules.TracksFolder, id);

    /// <summary>A track whose files hold predictable bytes, so a copy can be compared byte for byte.</summary>
    public void AddTrack(string id, params (string Path, int Size)[] files)
    {
        foreach (var (path, size) in files)
        {
            var full = System.IO.Path.Combine(TrackFolder(id), path.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, Enumerable.Range(0, size).Select(i => (byte)((i * 31 + path.Length) % 251)).ToArray());
        }
    }

    public void AddCar(string id, params (string Path, int Size)[] files)
    {
        foreach (var (path, size) in files)
        {
            var full = System.IO.Path.Combine(Root, LobbyContentRules.CarsFolder, id, path.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, new byte[size]);
        }
    }

    public static readonly (string, int)[] SmallTrack =
    {
        ("ui/ui_track.json", 200), ("data/surfaces.ini", 1_000), ("track.kn5", 300_000), ("extension/ext_config.ini", 50)
    };

    public LobbyContentDownloader Downloader() => new(this, NullLogger<LobbyContentDownloader>.Instance);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_base, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
