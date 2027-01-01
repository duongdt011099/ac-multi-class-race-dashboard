using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>Career mode: the saved careers, each changed through <see cref="CareerEngine"/>.</summary>
public interface ICareerService
{
    /// <summary>Every saved career, the last one played first.</summary>
    Task<IReadOnlyList<CareerState>> GetAllAsync();

    Task<CareerState?> GetAsync(Guid careerId);

    /// <summary>Starts a career and matches the real cars and circuits to the installed ones.</summary>
    Task<CareerState> CreateAsync(CareerFormModel form);

    /// <summary>The installed car (folder id) of every real model that has one, to choose from before a career exists.</summary>
    Task<IReadOnlyDictionary<string, string>> FindInstalledCarsAsync();

    /// <summary>Loads the career, applies the change and saves it. Nothing is saved when the change throws.</summary>
    Task<CareerState> UpdateAsync(Guid careerId, Action<CareerState> change);

    Task DeleteAsync(Guid careerId);

    /// <summary>Fills in cars and tracks installed since; choices already made are kept.</summary>
    Task<CareerState> MatchContentAsync(Guid careerId);

    /// <summary>
    /// Whether a result the game just wrote belongs to a career: career sessions use the quick race file name,
    /// so the most recent of the two launches owns it.
    /// </summary>
    Task<bool> OwnsResultAsync();

    /// <summary>Reads the result into the career that launched the session. Returns the number of cars in it.</summary>
    Task<int> ImportResultAsync(string fullPath, SessionType sessionType);
}

public interface ICareerLauncher
{
    /// <summary>
    /// Starts the next event in Assetto Corsa. Throws <see cref="MulticlassRace.Services.Races.PitCapacityException"/>
    /// when the field is larger than the pits of the track; start again with <paramref name="cutGrid"/> to cut it.
    /// </summary>
    Task LaunchAsync(Guid careerId, SessionType sessionType, bool cutGrid = false);
}
