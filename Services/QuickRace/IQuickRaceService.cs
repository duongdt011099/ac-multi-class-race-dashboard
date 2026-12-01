using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.QuickRace;

/// <summary>Quick Race: a one-off race with its own grid, no championship, classes or points.</summary>
public interface IQuickRaceService
{
    Task<QuickRaceSetupModel> GetSetupAsync();

    Task SaveSetupAsync(QuickRaceSetupModel setup);

    /// <summary>Finished quick races, newest first.</summary>
    Task<IReadOnlyList<QuickRaceHistoryItem>> GetHistoryAsync();

    Task<QuickRaceResultModel?> GetResultAsync(Guid resultId);

    Task DeleteResultAsync(Guid resultId);

    /// <summary>Saved grids, by name.</summary>
    Task<IReadOnlyList<QuickRacePresetItem>> GetPresetsAsync();

    /// <summary>The saved grid of a preset; null when it was deleted.</summary>
    Task<QuickRacePresetGrid?> GetPresetGridAsync(Guid presetId);

    /// <summary>
    /// Saves the grid of <paramref name="setup"/> as a preset: over the preset <paramref name="overwriteId"/>
    /// when given, otherwise as a new one. The name must be unique among the other presets.
    /// </summary>
    Task<QuickRacePresetItem> SavePresetAsync(string name, QuickRaceSetupModel setup, Guid? overwriteId = null);

    Task DeletePresetAsync(Guid presetId);

    /// <summary>
    /// Reads a race result file written by the Lua app (or Content Manager) and stores it in the history.
    /// The cars are matched against the grid that was last launched.
    /// </summary>
    Task<QuickRaceResultModel> ImportResultFromPathAsync(string fullPath, string? fileName);

    /// <summary>
    /// Stores a result that did not come from a file of this PC (an online race) in the history. Null when a result
    /// of that <paramref name="fileName"/> is there already.
    /// </summary>
    Task<QuickRaceResultModel?> SaveResultAsync(string fileName, DateTime raceDate, string? trackName, string? trackLayout, IReadOnlyList<QuickRaceResultRow> rows);

    /// <summary>
    /// Reads a qualifying result and puts the cars of the saved grid in qualifying order. Returns the
    /// qualifying order, so the page can celebrate a pole position.
    /// </summary>
    Task<QuickRaceQualifyingModel> ImportQualifyingFromPathAsync(string fullPath, string? fileName);
}

public interface IQuickRaceLauncher
{
    /// <summary>
    /// Builds race.ini and the session file from the saved quick race setup and starts Assetto Corsa.
    /// Throws <see cref="MulticlassRace.Services.Races.SafetyCarPitCapacityException"/> when only the safety
    /// car does not fit the pits; start again with <paramref name="withoutSafetyCar"/> to leave it out.
    /// </summary>
    Task LaunchAsync(SessionType sessionType = SessionType.Race, bool withoutSafetyCar = false);
}
