using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Drivers;

public interface IDriverService
{
    Task<IEnumerable<DriverModel>> SearchAvailableDriversAsync(string? searchTerm);
    /// <summary>The driver list of the main menu, or of one championship. The player is not part of it.</summary>
    Task<IEnumerable<DriverModel>> GetActiveDriversAsync(Guid? championshipId = null);

    /// <summary>The player as set up in the latest season, for places outside a season; null before the first one.</summary>
    async Task<DriverModel?> GetPlayerAsync() => (await GetActiveDriversAsync()).FirstOrDefault(d => d.IsHuman);

    Task<DriverFormModel?> GetDriverByIdAsync(Guid driverId);
    Task CreateDriverAsync(DriverFormModel model);
    Task UpdateDriverAsync(DriverFormModel model);
    Task BatchUpdateCarAsync(IReadOnlyCollection<Guid> driverIds, string car, string carName, IReadOnlyList<string> skins);
    Task BatchUpdateAiAsync(IReadOnlyCollection<Guid> driverIds, AiRange? aggression, AiRange? strength);
    Task DeleteDriverAsync(Guid driverId);
    Task<PresetImportResult> ImportAssettoCorsaPresetAsync(Stream presetStream, string presetName);
    Task<PresetImportResult> ImportAssettoCorsaPresetFileAsync(string presetFilePath);
}