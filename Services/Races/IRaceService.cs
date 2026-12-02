using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Races;

/// <summary>Races: listing, editing, entered teams and the sessions recorded for them.</summary>
public interface IRaceService
{
    Task<IEnumerable<RaceModel>> GetRacesBySeasonAsync(Guid seasonId);
    Task<RaceModel?> GetRaceByIdAsync(Guid raceId);
    Task<IEnumerable<RaceModel>> GetCandidateRacesAsync(string? trackName, SessionType sessionType);
    Task CreateRaceAsync(RaceFormModel model);
    Task UpdateRaceAsync(RaceFormModel model);
    Task DeleteRaceAsync(Guid raceId);
    Task<IEnumerable<SessionModel>> GetRaceSessionsAsync(Guid raceId);
    Task<IEnumerable<TeamModel>> GetRaceTeamsAsync(Guid raceId);
    Task<int> GetEnteredCarCountAsync(Guid raceId);
    Task SaveRaceTeamsAsync(Guid raceId, IReadOnlyCollection<Guid> teamIds);

    /// <summary>The drivers of entered teams that sit this race out.</summary>
    Task<IReadOnlySet<Guid>> GetExcludedDriverIdsAsync(Guid raceId);

    /// <summary>Saves the entered teams together with the drivers of those teams that sit the race out.</summary>
    Task SaveRaceEntryAsync(Guid raceId, IReadOnlyCollection<Guid> teamIds, IReadOnlyCollection<Guid> excludedDriverIds);
}
