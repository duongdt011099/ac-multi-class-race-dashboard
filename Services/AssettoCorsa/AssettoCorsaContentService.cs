using System.Text.Json;
using System.Text.RegularExpressions;
using MulticlassRace.Platform;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.AssettoCorsa;

public class AssettoCorsaContentService : IAssettoCorsaContentService
{
    private static readonly Regex CarNameFallbackPattern = new(
        "(?m)^[\\t ]*\"name\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Many cars ship a ui_car.json with raw line breaks or tabs inside a text, which is not valid JSON.
    private static readonly Regex ControlCharacters = new("[\\x00-\\x1F]", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Reading ui_car.json for every installed car is by far the slowest thing the Drivers page does, so
    // the list is kept for the life of the process. It is rebuilt when the cars folder changes (a car
    // added or removed bumps its last-write time) or when the game folder moves.
    private static readonly SemaphoreSlim CarOptionsGate = new(1, 1);
    private static (string Root, DateTime Stamp, IReadOnlyList<CarOptionModel> Cars)? _carOptionsCache;

    private readonly AssettoCorsaPathResolver _pathResolver;
    private readonly ILogger<AssettoCorsaContentService> _logger;

    public AssettoCorsaContentService(
        AssettoCorsaPathResolver pathResolver,
        ILogger<AssettoCorsaContentService> logger)
    {
        _pathResolver = pathResolver;
        _logger = logger;
    }

    public async Task<IReadOnlyList<string>> GetCarsAsync()
    {
        var carsRoot = await GetCarsRootAsync();

        return carsRoot is null
            ? Array.Empty<string>()
            : ListDirectories(carsRoot);
    }

    public async Task<IReadOnlyList<CarOptionModel>> GetCarOptionsAsync()
    {
        var carsRoot = await GetCarsRootAsync();

        if (carsRoot is null)
        {
            return Array.Empty<CarOptionModel>();
        }

        var stamp = Directory.GetLastWriteTimeUtc(carsRoot);

        await CarOptionsGate.WaitAsync();

        try
        {
            if (_carOptionsCache is { } cached && cached.Root == carsRoot && cached.Stamp == stamp)
            {
                return cached.Cars;
            }

            var carIds = ListDirectories(carsRoot).Where(id => !IsEmptyFolder(Path.Combine(carsRoot, id))).ToList();
            var options = new CarOptionModel[carIds.Count];

            await Parallel.ForEachAsync(
                Enumerable.Range(0, carIds.Count),
                new ParallelOptions { MaxDegreeOfParallelism = 8 },
                async (index, _) =>
                {
                    var carId = carIds[index];
                    options[index] = new CarOptionModel(carId, await ReadCarDisplayNameAsync(carsRoot, carId) ?? carId)
                    {
                        Tags = await ReadCarTagsAsync(GameFiles.Combine(carsRoot, carId, "ui", "ui_car.json"))
                    };
                });

            var cars = options
                .OrderBy(car => car.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(car => car.CarId, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _carOptionsCache = (carsRoot, stamp, cars);

            return cars;
        }
        finally
        {
            CarOptionsGate.Release();
        }
    }

    public async Task<string?> GetCarDisplayNameAsync(string car)
    {
        var carsRoot = await GetCarsRootAsync();

        if (carsRoot is null)
        {
            return null;
        }

        return await ReadCarDisplayNameAsync(carsRoot, car);
    }

    /// <summary>
    /// The game keeps a folder with little or nothing in it for every DLC car the player does not own. Those cannot be driven.
    /// </summary>
    private static bool IsEmptyFolder(string carDirectory) =>
        !File.Exists(GameFiles.Combine(carDirectory, "ui", "ui_car.json"))
        && !File.Exists(GameFiles.Combine(carDirectory, "data.acd"))
        && !Directory.Exists(GameFiles.Combine(carDirectory, "data"));

    /// <summary>Read as text: many mods have files that are not valid JSON.</summary>
    private static async Task<IReadOnlyList<string>> ReadCarTagsAsync(string uiCarPath)
    {
        if (!File.Exists(uiCarPath))
        {
            return [];
        }

        try
        {
            var json = await File.ReadAllTextAsync(uiCarPath);

            return Regex.Matches(Regex.Match(json, "\"tags\"\\s*:\\s*\\[([^\\]]*)\\]").Groups[1].Value, "\"([^\"]*)\"")
                .Append(Regex.Match(json, "\"class\"\\s*:\\s*\"([^\"]*)\""))
                .Select(m => m.Groups[1].Value.Trim())
                .Where(tag => tag.Length > 0)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private async Task<string?> ReadCarDisplayNameAsync(string carsRoot, string car)
    {
        if (IsSafeFolderName(car) is false)
        {
            return null;
        }

        var carDirectory = Path.GetFullPath(GameFiles.Combine(carsRoot, car.Trim()));

        if (!IsInside(carsRoot, carDirectory))
        {
            return null;
        }

        var uiCarPath = GameFiles.Combine(carDirectory, "ui", "ui_car.json");

        if (!File.Exists(uiCarPath))
        {
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(uiCarPath);

            try
            {
                // Blanked before parsing rather than after a failure: with a debugger attached every exception
                // pauses the whole app, and a hundred such cars froze the main menu for seconds.
                using var document = JsonDocument.Parse(ControlCharacters.Replace(json, " "));

                if (document.RootElement.TryGetProperty("name", out var name) &&
                    name.ValueKind == JsonValueKind.String)
                {
                    return NormalizeDisplayName(name.GetString());
                }
            }
            catch (JsonException)
            {
                // Broken in some other way, but its top-level name may still be intact and usable for display.
            }

            var match = CarNameFallbackPattern.Match(json);

            if (!match.Success)
            {
                return null;
            }

            try
            {
                return NormalizeDisplayName(JsonSerializer.Deserialize<string>($"\"{match.Groups[1].Value}\""));
            }
            catch (JsonException)
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not read the car display name from '{Path}'.", uiCarPath);
            return null;
        }
    }

    private static string? NormalizeDisplayName(string? displayName)
    {
        return string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
    }

    public async Task<IReadOnlyList<string>> GetSkinsAsync(string car)
    {
        var carsRoot = await GetCarsRootAsync();

        if (carsRoot is null || !IsSafeFolderName(car))
        {
            return Array.Empty<string>();
        }

        var skinsRoot = Path.GetFullPath(GameFiles.Combine(carsRoot, car.Trim(), "skins"));

        if (!IsInside(carsRoot, skinsRoot))
        {
            return Array.Empty<string>();
        }

        return ListDirectories(skinsRoot);
    }

    public string? BuildSkinPreviewUrl(string? car, string? skin)
    {
        if (!IsSafeFolderName(car) || !IsSafeFolderName(skin))
        {
            return null;
        }

        return $"/car-image?car={Uri.EscapeDataString(car!.Trim())}&skin={Uri.EscapeDataString(skin!.Trim())}&type=car";
    }

    private async Task<string?> GetCarsRootAsync()
    {
        var gamePath = (await _pathResolver.GetAsync()).Path;

        if (string.IsNullOrWhiteSpace(gamePath))
        {
            return null;
        }

        var carsRoot = Path.GetFullPath(GameFiles.Combine(gamePath, "content", "cars"));

        return Directory.Exists(carsRoot) ? carsRoot : null;
    }

    private IReadOnlyList<string> ListDirectories(string path)
    {
        try
        {
            return Directory.GetDirectories(path)
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read car content folder '{Path}'.", path);
            return Array.Empty<string>();
        }
    }

    private static bool IsSafeFolderName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();

        return trimmed != "."
            && trimmed != ".."
            && !trimmed.Contains('\\')
            && !trimmed.Contains('/');
    }

    private static bool IsInside(string root, string candidate)
    {
        return candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
