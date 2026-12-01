using System.IO.Enumeration;
using MulticlassRace.Services.AssettoCorsa;

namespace MulticlassRace.Services.Online;

/// <summary>Where a driver stands with the files the race needs: the host's track and the cars on the grid.</summary>
public enum ContentSyncState
{
    /// <summary>Joined, not checked yet.</summary>
    Pending,
    Checking,
    Downloading,
    Ready,
    Failed
}

public sealed record LobbyContentStatus(ContentSyncState State, long DoneBytes = 0, long TotalBytes = 0, string? Error = null)
{
    public static readonly LobbyContentStatus Pending = new(ContentSyncState.Pending);

    public static readonly LobbyContentStatus Ready = new(ContentSyncState.Ready);

    public int Percent => TotalBytes <= 0 ? (State == ContentSyncState.Ready ? 100 : 0) : (int)Math.Clamp(DoneBytes * 100 / TotalBytes, 0, 100);
}

/// <summary>What a driver tells the lobby about their download. <see cref="ContentKey"/> says which set of content it is
/// about, so a late report about a track or cars the host has since changed is ignored.</summary>
public sealed record LobbyContentReport(string ContentKey, ContentSyncState State, long DoneBytes, long TotalBytes, string? Error);

/// <summary>A piece of game content the race needs, as a folder under content\{Kind}.</summary>
/// <param name="Kind"><see cref="LobbyContentRules.TracksFolder"/> or <see cref="LobbyContentRules.CarsFolder"/>.</param>
/// <param name="Name">What to call it on screen (the track or car's display name).</param>
public sealed record LobbyContentItem(string Kind, string Id, string? Name = null)
{
    /// <summary>The content of a race, as one string: equal keys mean the same files are needed.</summary>
    public static string KeyOf(IEnumerable<LobbyContentItem> items) =>
        string.Join("|", items.Select(i => $"{i.Kind}/{i.Id}".ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal));
}

/// <param name="Path">Relative to the track folder, with forward slashes.</param>
public sealed record LobbyContentFile(string Path, long Size);

public sealed record LobbyContentManifest(string Id, IReadOnlyList<LobbyContentFile> Files)
{
    public long TotalBytes => Files.Sum(f => f.Size);
}

/// <summary>The game's content folder (tracks, cars) on this PC.</summary>
public interface IGameContentFolders
{
    /// <summary>The "content" folder of the Assetto Corsa install; null when the game folder is not set up.</summary>
    Task<string?> GetContentRootAsync();
}

public sealed class GameContentFolders(AssettoCorsaPathResolver resolver) : IGameContentFolders
{
    public async Task<string?> GetContentRootAsync()
    {
        var location = await resolver.GetAsync();
        return location.IsConfigured ? Path.Combine(location.Path!, "content") : null;
    }
}

/// <summary>
/// The safety rules of sharing game content between dashboards. A host serves files out of its game folder and a
/// driver writes what it receives into theirs, so both sides check every name: ids are plain folder names, paths
/// stay inside the track folder, links are never followed, and files Windows would run are never sent or written.
/// </summary>
public static class LobbyContentRules
{
    public const string TracksFolder = "tracks";

    public const string CarsFolder = "cars";

    public static bool IsKnownKind(string? kind) => kind is TracksFolder or CarsFolder;

    /// <summary>A track folder with more files than this is not a track.</summary>
    public const int MaxFiles = 50_000;

    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh",
        ".scr", ".msi", ".msp", ".msix", ".appx", ".lnk", ".url", ".reg", ".hta", ".cpl", ".jar", ".sys", ".pif", ".inf"
    };

    public static bool IsSafeId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && id.Length <= 128 && id.Trim() == id
        && id != "." && id != ".." && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public static bool IsAllowedFile(string relativePath) => !BlockedExtensions.Contains(Path.GetExtension(relativePath));

    /// <summary>The full path of <paramref name="relativePath"/> inside <paramref name="folder"/>, or false when it would leave it.</summary>
    public static bool TryResolve(string folder, string? relativePath, out string fullPath)
    {
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Length > 400 || Path.IsPathRooted(relativePath)
            || relativePath.Contains(':') || relativePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        var segments = relativePath.Split('/', '\\');

        if (segments.Any(s => s.Length == 0 || s == "." || s == ".." || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
        {
            return false;
        }

        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, Path.Combine(segments)));

        if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        fullPath = candidate;
        return true;
    }

    /// <summary>
    /// True when a folder between <paramref name="folder"/> and <paramref name="fullPath"/> is a link (junction or
    /// symbolic link): following it could read or write outside the track. The track folder itself may be a link.
    /// </summary>
    public static bool PassesThroughLink(string folder, string fullPath)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);

        for (var dir = Path.GetDirectoryName(fullPath); dir is not null && dir.Length > root.Length; dir = Path.GetDirectoryName(dir))
        {
            var info = new DirectoryInfo(dir);

            if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Every file of a track folder that may be shared; null when the folder does not exist.</summary>
    public static LobbyContentManifest? BuildManifest(string folder, string id)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Device | FileAttributes.System
        };

        var files = new FileSystemEnumerable<LobbyContentFile>(root,
                (ref FileSystemEntry entry) => new LobbyContentFile(
                    Path.GetRelativePath(root, entry.ToFullPath()).Replace('\\', '/'), entry.Length),
                options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory
            }
            .Where(f => IsAllowedFile(f.Path) && !f.Path.EndsWith(LobbyContentDownloader.PartialSuffix, StringComparison.OrdinalIgnoreCase))
            .Take(MaxFiles + 1)
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return files.Count > MaxFiles ? null : new LobbyContentManifest(id, files);
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0} KB",
        _ => $"{bytes} B"
    };
}
