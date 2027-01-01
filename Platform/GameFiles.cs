namespace MulticlassRace.Platform;

/// <summary>
/// Builds paths inside the game folder. Mods are made on Windows, where "UI/ui_car.json" and "ui/ui_car.json"
/// are the same file, so on a platform where they are not, the name that is really on disk is looked up.
/// </summary>
public static class GameFiles
{
    /// <summary>
    /// The path of <paramref name="segments"/> below <paramref name="root"/>. What does not exist keeps the
    /// name it was asked for, so the result can be used with File.Exists like any other path.
    /// </summary>
    public static string Combine(string root, params string[] segments)
    {
        var path = root;

        foreach (var segment in segments)
        {
            var next = Path.Combine(path, segment);

            path = PlatformContext.Features.HasCaseSensitiveFiles && !Path.Exists(next)
                ? FindIgnoringCase(path, segment) ?? next
                : next;
        }

        return path;
    }

    private static string? FindIgnoringCase(string directory, string name)
    {
        try
        {
            return Directory.Exists(directory)
                ? Directory.EnumerateFileSystemEntries(directory)
                    .FirstOrDefault(entry => string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
