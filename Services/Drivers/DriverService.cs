using System.Text.Json;
using MulticlassRace.Mapping;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.ViewModels;
using MulticlassRace.Services.AssettoCorsa;

namespace MulticlassRace.Services.Drivers;

public class DriverService : IDriverService
{
    private const long MaxPresetSizeBytes = 2 * 1024 * 1024;

    private readonly IDriverRepository _driverRepository;
    private readonly AssettoCorsaPathResolver _pathResolver;
    private readonly ITeamRepository _teamRepository;
    private readonly ISeasonPlayerRepository? _playerRepository;

    public DriverService(
        IDriverRepository driverRepository,
        AssettoCorsaPathResolver pathResolver,
        ITeamRepository teamRepository,
        ISeasonPlayerRepository? playerRepository = null)
    {
        _driverRepository = driverRepository;
        _pathResolver = pathResolver;
        _teamRepository = teamRepository;
        _playerRepository = playerRepository;
    }

    public async Task<IEnumerable<DriverModel>> SearchAvailableDriversAsync(string? searchTerm)
    {
        var drivers = await _driverRepository.SearchUnassignedDriversAsync(searchTerm);
        var gamePath = await GetGamePathAsync();

        return drivers.Select(d => d.ToModel(gamePath));
    }

    public async Task<IEnumerable<DriverModel>> GetActiveDriversAsync(Guid? championshipId = null)
    {
        var drivers = await _driverRepository.GetActiveDriversAsync(championshipId);
        var gamePath = await GetGamePathAsync();

        return drivers.Select(d => d.ToModel(gamePath));
    }

    public async Task<DriverModel?> GetPlayerAsync()
    {
        var player = _playerRepository is null ? null : await _playerRepository.GetLatestAsync();

        return player?.ToModel(await GetGamePathAsync());
    }

    public async Task<DriverFormModel?> GetDriverByIdAsync(Guid driverId)
    {
        var driver = await _driverRepository.GetDriverWithDetailsAsync(driverId);

        return driver?.ToFormModel();
    }

    public async Task CreateDriverAsync(DriverFormModel model)
    {
        var driver = new Driver
        {
            DriverId = Guid.NewGuid(),
            DriverName = model.DriverName.Trim(),
            CarDisplayName = model.CarDisplayName.Trim(),
            Car = model.Car.Trim(),
            Skin = model.Skin.Trim(),
            Nationality = string.IsNullOrWhiteSpace(model.Nationality) ? null : model.Nationality.Trim(),
            Age = model.Age,
            DriverAgression = model.AggressionRange?.Min,
            DriverAgressionMax = model.AggressionRange?.StoredMax,
            DriverStrength = model.StrengthRange?.Min,
            DriverStrengthMax = model.StrengthRange?.StoredMax,
            Team = model.TeamId is { } teamId ? await _teamRepository.GetByIdAsync(teamId) : null,
            IsActive = model.IsActive
        };

        await _driverRepository.AddAsync(driver);
    }

    public async Task UpdateDriverAsync(DriverFormModel model)
    {
        var driver = await _driverRepository.GetDriverWithDetailsAsync(model.DriverId);

        if (driver is null)
        {
            return;
        }

        driver.DriverName = model.DriverName.Trim();
        driver.CarDisplayName = model.CarDisplayName.Trim();
        driver.Car = model.Car.Trim();
        driver.Skin = model.Skin.Trim();
        driver.Nationality = string.IsNullOrWhiteSpace(model.Nationality) ? null : model.Nationality.Trim();
        driver.Age = model.Age;
        (driver.DriverAgression, driver.DriverAgressionMax) = (model.AggressionRange?.Min, model.AggressionRange?.StoredMax);
        (driver.DriverStrength, driver.DriverStrengthMax) = (model.StrengthRange?.Min, model.StrengthRange?.StoredMax);
        driver.Team = model.TeamId is { } teamId ? await _teamRepository.GetByIdAsync(teamId) : null;
        driver.IsActive = model.IsActive;

        await _driverRepository.UpdateAsync(driver);
    }

    public Task BatchUpdateCarAsync(IReadOnlyCollection<Guid> driverIds, string car, string carName, IReadOnlyList<string> skins)
        => _driverRepository.UpdateCarAsync(driverIds, car, carName, skins);

    public async Task BatchUpdateAiAsync(IReadOnlyCollection<Guid> driverIds, AiRange? aggression, AiRange? strength)
    {
        if (driverIds.Count == 0 || (aggression is null && strength is null))
        {
            return;
        }

        await _driverRepository.UpdateAiAsync(driverIds, aggression, strength);
    }

    public async Task DeleteDriverAsync(Guid driverId)
    {
        // Results point at their driver, so one with results is only taken off the list.
        if (await _driverRepository.HasResultsAsync(driverId))
        {
            await _driverRepository.DeacivateDriverAsync(driverId);
            return;
        }

        await _driverRepository.DeleteAsync(driverId);
    }

    public async Task<PresetImportResult> ImportAssettoCorsaPresetAsync(Stream presetStream, string presetName)
    {
        AcGridPreset? preset;

        try
        {
            preset = await JsonSerializer.DeserializeAsync<AcGridPreset>(presetStream);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                "The selected file is not a valid Assetto Corsa grid preset.",
                ex);
        }

        if (preset is null || preset.CarIds.Count == 0 || preset.SkinIds.Count == 0)
        {
            throw new InvalidOperationException(AppText.Get("err.preset.empty"));
        }

        var count = Math.Min(preset.CarIds.Count, preset.SkinIds.Count);
        var drivers = new List<Driver>(count);

        for (var i = 0; i < count; i++)
        {
            var car = preset.CarIds[i]?.Trim() ?? string.Empty;
            var skin = preset.SkinIds[i]?.Trim() ?? string.Empty;
            var name = i < preset.Names.Count ? preset.Names[i]?.Trim() : null;

            var aggression = ParseAiValue(preset.AiAggressions, i);
            var strength = ParseAiValue(preset.AiLevels, i);

            drivers.Add(new Driver
            {
                DriverId = Guid.NewGuid(),
                DriverName = string.IsNullOrWhiteSpace(name) ? "unknown" : name,
                CarDisplayName = car,
                Car = car,
                Skin = skin,
                DriverAgression = aggression?.Min,
                DriverAgressionMax = aggression?.StoredMax,
                DriverStrength = strength?.Min,
                DriverStrengthMax = strength?.StoredMax,
                IsActive = true
            });
        }

        var added = await _driverRepository.AddMissingAsync(drivers);

        return new PresetImportResult
        {
            PresetName = presetName,
            Added = added,
            Skipped = drivers.Count - added
        };
    }

    public async Task<PresetImportResult> ImportAssettoCorsaPresetFileAsync(string presetFilePath)
    {
        if (string.IsNullOrWhiteSpace(presetFilePath) || !File.Exists(presetFilePath))
        {
            throw new InvalidOperationException(AppText.Get("err.preset.missing"));
        }

        var file = new FileInfo(presetFilePath);

        if (file.Length > MaxPresetSizeBytes)
        {
            throw new InvalidOperationException(AppText.Get("err.preset.tooLarge"));
        }

        await using var stream = file.OpenRead();
        return await ImportAssettoCorsaPresetAsync(stream, file.Name);
    }

    private async Task<string?> GetGamePathAsync()
    {
        return (await _pathResolver.GetAsync()).Path;
    }

    // A preset value is a single number, or a "min-max" range.
    private static AiRange? ParseAiValue(List<string> values, int index)
        => index < values.Count ? AiRange.Parse(values[index]) : null;

    private sealed class AcGridPreset
    {
        public List<string> CarIds { get; set; } = new();

        public List<string> SkinIds { get; set; } = new();

        public List<string?> Names { get; set; } = new();

        public List<string> AiLevels { get; set; } = new();

        public List<string> AiAggressions { get; set; } = new();
    }
}