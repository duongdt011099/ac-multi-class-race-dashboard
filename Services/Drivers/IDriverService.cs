using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Drivers;

public interface IDriverService
{
    Task<IEnumerable<DriverModel>> SearchAvailableDriversAsync(string? searchTerm);
    Task<IEnumerable<DriverModel>> GetActiveDriversAsync();
    Task<DriverFormModel?> GetDriverByIdAsync(Guid driverId);
    Task CreateDriverAsync(DriverFormModel model);
    Task UpdateDriverAsync(DriverFormModel model);
    Task BatchUpdateAiAsync(IReadOnlyCollection<Guid> driverIds, AiRange? aggression, AiRange? strength);
    Task DeleteDriverAsync(Guid driverId);
    Task<PresetImportResult> ImportAssettoCorsaPresetAsync(Stream presetStream, string presetName);
    Task<PresetImportResult> ImportAssettoCorsaPresetFileAsync(string presetFilePath);
}