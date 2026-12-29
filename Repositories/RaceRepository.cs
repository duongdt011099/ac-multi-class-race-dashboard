using Microsoft.EntityFrameworkCore;
using MulticlassRace.Data;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;

namespace MulticlassRace.Repositories;

public class RaceRepository : GenericRepository<Race>, IRaceRepository
{
    public RaceRepository(AppDbContext context) : base(context)
    {
    }

    // Read-only list for the page. Untracked so a result imported in another scope (the Lua import
    // worker) is not hidden behind an entity this circuit's context already tracks with the old status.
    public async Task<IEnumerable<Race>> GetRacesBySeasonAsync(Guid seasonId)
    {
        return await _context.Races
            .AsNoTracking()
            .Include(r => r.Sessions)
                .ThenInclude(s => s.DriverStandings)
            .Include(r => r.PointSetting)
            .Include(r => r.ClassSetting)
            .Where(r => r.Season.SeasonId == seasonId)
            .OrderBy(r => r.RoundNumber == null)
            .ThenBy(r => r.RoundNumber)
            .ThenBy(r => r.RaceName)
            .ToListAsync();
    }

    public async Task<Race?> GetRaceWithClassSettingAsync(Guid raceId)
    {
        var race = await _context.Races
            .Include(r => r.Season)
            .Include(r => r.ClassSetting)
                .ThenInclude(c => c.Items)
            .FirstOrDefaultAsync(r => r.RaceId == raceId);

        // An import decides on the race status and the season's finished flag, and either may have been
        // changed by another scope since this context first tracked them, so read them fresh.
        if (race is not null)
        {
            await _context.Entry(race).ReloadAsync();
            await _context.Entry(race.Season).ReloadAsync();
        }

        return race;
    }

    public async Task<IEnumerable<Session>> GetSessionsByRaceAsync(Guid raceId)
    {
        return await _context.Set<Session>()
            .Include(s => s.DriverStandings)
                .ThenInclude(d => d.Driver)
                .ThenInclude(t => t.Team)
            .Where(s => s.RaceId == raceId)
            .OrderBy(s => s.SessionType)
            .ThenBy(s => s.SessionDate)
            .ToListAsync();
    }

    public async Task<IEnumerable<Race>> GetCandidateRacesAsync(string? trackName, bool includeFinished)
    {
        var query = _context.Races
            .Include(r => r.Sessions)
            .Include(r => r.Season)
                .ThenInclude(s => s.Championship)
            .Include(r => r.PointSetting)
            .Include(r => r.ClassSetting)
            .AsQueryable();

        if (!includeFinished)
        {
            query = query.Where(r => r.Status != RaceStatus.Finished);
        }

        // Races of a finished season are read-only, so they are never offered as an import target.
        query = query.Where(r => !r.Season.IsFinished);

        if (!string.IsNullOrWhiteSpace(trackName))
        {
            var normalized = trackName.Trim();
            query = query.Where(r => r.TrackName == normalized);
        }

        return await query
            .OrderBy(r => r.Season.Championship.ChampionshipName)
            .ThenBy(r => r.Season.SeasonName)
            .ThenBy(r => r.RaceName)
            .ToListAsync();
    }

    public async Task<IEnumerable<Team>> GetEnteredTeamsAsync(Guid raceId)
    {
        return await _context.Races
            .Where(r => r.RaceId == raceId)
            .SelectMany(r => r.EnteredTeams)
            .Include(t => t.ClassSettingItems)
                .ThenInclude(i => i.ClassSetting)
            .OrderBy(t => t.TeamName)
            .ToListAsync();
    }

    public async Task<IEnumerable<Team>> GetEnteredTeamsWithDriversAsync(Guid raceId)
    {
        return await _context.Races
            .Where(r => r.RaceId == raceId)
            .SelectMany(r => r.EnteredTeams)
            .Include(t => t.ClassSettingItems)
                .ThenInclude(i => i.ClassSetting)
            .Include(t => t.Drivers)
            .OrderBy(t => t.TeamName)
            .ToListAsync();
    }

    public async Task<Driver?> GetPlayerAsync(Guid raceId)
    {
        var playerId = await _context.Races.Where(r => r.RaceId == raceId).Select(r => r.Season.PlayerDriverId).FirstOrDefaultAsync();

        return await _context.Driver
            .AsNoTracking()
            .Include(d => d.Team)
                .ThenInclude(t => t!.ClassSettingItems)
                    .ThenInclude(i => i.ClassSetting)
            .FirstOrDefaultAsync(d => d.DriverId == playerId);
    }

    public async Task<IReadOnlySet<Guid>> GetExcludedDriverIdsAsync(Guid raceId)
    {
        var ids = await _context.Races
            .Where(r => r.RaceId == raceId)
            .SelectMany(r => r.ExcludedDrivers)
            .Select(d => d.DriverId)
            .ToListAsync();

        return ids.ToHashSet();
    }

    public async Task UpdateRaceTeamsAsync(Guid raceId, IReadOnlyCollection<Guid> teamIds, IReadOnlyCollection<Guid>? excludedDriverIds = null)
    {
        var race = await _context.Races
            .Include(r => r.EnteredTeams)
            .Include(r => r.ExcludedDrivers)
            .FirstOrDefaultAsync(r => r.RaceId == raceId);

        if (race is null)
        {
            return;
        }

        var requestedIds = teamIds.ToList();
        var currentIds = race.EnteredTeams.Select(t => t.TeamId).ToHashSet();

        foreach (var team in race.EnteredTeams.Where(t => !requestedIds.Contains(t.TeamId)).ToList())
        {
            race.EnteredTeams.Remove(team);
        }

        var toAdd = requestedIds.Where(id => !currentIds.Contains(id)).ToList();

        if (toAdd.Count > 0)
        {
            var teams = await _context.Teams
                .Where(t => toAdd.Contains(t.TeamId))
                .ToListAsync();

            foreach (var team in teams)
            {
                race.EnteredTeams.Add(team);
            }
        }

        // Only drivers of a team still entered can be left out; the rest of the list is dropped.
        var wantedExcluded = excludedDriverIds?.ToHashSet()
            ?? race.ExcludedDrivers.Select(d => d.DriverId).ToHashSet();

        var keptExcluded = await _context.Driver
            .Where(d => wantedExcluded.Contains(d.DriverId) && d.Team != null && requestedIds.Contains(d.Team.TeamId))
            .Select(d => d.DriverId)
            .ToListAsync();

        foreach (var driver in race.ExcludedDrivers.Where(d => !keptExcluded.Contains(d.DriverId)).ToList())
        {
            race.ExcludedDrivers.Remove(driver);
        }

        var currentExcluded = race.ExcludedDrivers.Select(d => d.DriverId).ToHashSet();
        var excludedToAdd = keptExcluded.Where(id => !currentExcluded.Contains(id)).ToList();

        if (excludedToAdd.Count > 0)
        {
            var drivers = await _context.Driver
                .Where(d => excludedToAdd.Contains(d.DriverId))
                .ToListAsync();

            foreach (var driver in drivers)
            {
                race.ExcludedDrivers.Add(driver);
            }
        }

        await _context.SaveChangesAsync();
    }

    public async Task SaveRaceSessionAsync(Guid raceId, Session session)
    {
        var existing = await _context.Set<Session>()
            .Where(s => s.RaceId == raceId && s.SessionType == session.SessionType)
            .Include(s => s.DriverStandings)
            .ToListAsync();

        if (existing.Count > 0)
        {
            var standings = existing.SelectMany(s => s.DriverStandings).ToList();

            if (standings.Count > 0)
            {
                _context.DriverStandings.RemoveRange(standings);
            }

            _context.Set<Session>().RemoveRange(existing);
            await _context.SaveChangesAsync();
        }

        await _context.Set<Session>().AddAsync(session);
        await _context.SaveChangesAsync();
    }
}
