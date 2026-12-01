using System.Text.Json;
using System.Text.RegularExpressions;

namespace MulticlassRace.Services.Online;

/// <summary>The cars (and their skins) the host has, which is what drivers in the lobby can race.</summary>
public interface ILobbyCarCatalog
{
    Task<IReadOnlyList<LobbyCarOption>> GetCarsAsync();

    /// <summary>The skin folders of a car the host has; empty when it has none or the car is unknown.</summary>
    Task<IReadOnlyList<string>> GetSkinsAsync(string car);
}

/// <summary>A host without a game folder: no cars to offer.</summary>
public sealed class EmptyCarCatalog : ILobbyCarCatalog
{
    public static readonly EmptyCarCatalog Instance = new();

    public Task<IReadOnlyList<LobbyCarOption>> GetCarsAsync() => Task.FromResult<IReadOnlyList<LobbyCarOption>>(Array.Empty<LobbyCarOption>());

    public Task<IReadOnlyList<string>> GetSkinsAsync(string car) => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
}

/// <summary>
/// Reads the host's content\cars folder. Car names come from each car's ui\ui_car.json; the list is kept until the cars
/// folder changes, because reading hundreds of those files on every picker open is slow.
/// </summary>
public sealed partial class GameCarCatalog(IGameContentFolders folders) : ILobbyCarCatalog
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (string Root, DateTime Stamp, IReadOnlyList<LobbyCarOption> Cars)? _cache;

    [GeneratedRegex("\"name\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex NameFallback();

    public async Task<IReadOnlyList<LobbyCarOption>> GetCarsAsync()
    {
        var root = await CarsRootAsync();

        if (root is null)
        {
            return Array.Empty<LobbyCarOption>();
        }

        var stamp = Directory.GetLastWriteTimeUtc(root);
        await _gate.WaitAsync();

        try
        {
            if (_cache is { } cached && cached.Root == root && cached.Stamp == stamp)
            {
                return cached.Cars;
            }

            var cars = new List<LobbyCarOption>();

            foreach (var dir in SafeDirectories(root))
            {
                var id = Path.GetFileName(dir);

                // A car without physics (an unowned DLC leaves only its "ui" folder) cannot be raced or served.
                if (LobbyContentRules.IsSafeId(id) && (File.Exists(Path.Combine(dir, "data.acd")) || Directory.Exists(Path.Combine(dir, "data"))))
                {
                    cars.Add(new LobbyCarOption(id, await ReadNameAsync(dir) ?? id));
                }
            }

            var sorted = cars
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Car, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _cache = (root, stamp, sorted);
            return sorted;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<string>> GetSkinsAsync(string car)
    {
        var root = await CarsRootAsync();

        if (root is null || !LobbyContentRules.IsSafeId(car) || !LobbyContentRules.TryResolve(root, car, out var carFolder))
        {
            return Array.Empty<string>();
        }

        var skins = Path.Combine(carFolder, "skins");

        return Directory.Exists(skins)
            ? SafeDirectories(skins).Select(Path.GetFileName).OfType<string>().Where(LobbyContentRules.IsSafeId)
                .Order(StringComparer.OrdinalIgnoreCase).ToList()
            : Array.Empty<string>();
    }

    private async Task<string?> CarsRootAsync()
    {
        var content = await folders.GetContentRootAsync();

        if (content is null)
        {
            return null;
        }

        var root = Path.Combine(content, LobbyContentRules.CarsFolder);
        return Directory.Exists(root) ? root : null;
    }

    /// <summary>Folders only, never links: a linked folder could point anywhere on the host's PC.</summary>
    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try
        {
            return new DirectoryInfo(folder)
                .EnumerateDirectories()
                .Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .Select(d => d.FullName)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private static async Task<string?> ReadNameAsync(string carFolder)
    {
        var file = Path.Combine(carFolder, "ui", "ui_car.json");

        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(file);

            try
            {
                using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });

                if (document.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                {
                    return Clean(name.GetString());
                }
            }
            catch (JsonException)
            {
                // Some shipped cars have invalid JSON further down; the name near the top is usually still fine.
            }

            var match = NameFallback().Match(json);
            return match.Success ? Clean(Regex.Unescape(match.Groups[1].Value)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string? Clean(string? name)
    {
        var value = name?.Trim();
        return string.IsNullOrEmpty(value) ? null : value.Length <= 128 ? value : value[..128];
    }
}
