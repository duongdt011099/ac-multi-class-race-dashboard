using MulticlassRace.Models;

namespace MulticlassRace.Repositories.Abstractions;

public interface IRaceRepository : IGenericRepository<Race>
{
    Task<IEnumerable<Race>> GetRacesBySeasonAsync(Guid seasonId);
    Task<IEnumerable<Race>> GetCandidateRacesAsync(string? trackName, bool includeFinished);
    Task<Race?> GetRaceWithClassSettingAsync(Guid raceId);
    Task<IEnumerable<Session>> GetSessionsByRaceAsync(Guid raceId);
    Task<IEnumerable<Team>> GetEnteredTeamsAsync(Guid raceId);
    Task<IEnumerable<Team>> GetEnteredTeamsWithDriversAsync(Guid raceId);

    /// <summary>The player of the race's season with their team and its classes, entered in the race or not.</summary>
    Task<Driver?> GetPlayerAsync(Guid raceId);
    Task<IReadOnlySet<Guid>> GetExcludedDriverIdsAsync(Guid raceId);

    /// <summary>
    /// Sets the entered teams and, when given, the drivers of those teams that sit the race out. Without
    /// <paramref name="excludedDriverIds"/> the current exclusions are kept for the teams still entered.
    /// </summary>
    Task UpdateRaceTeamsAsync(Guid raceId, IReadOnlyCollection<Guid> teamIds, IReadOnlyCollection<Guid>? excludedDriverIds = null);
    Task SaveRaceSessionAsync(Guid raceId, Session session);
}
