using Microsoft.EntityFrameworkCore;
using MulticlassRace.Data;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.Services.Championships;

namespace MulticlassRace.Repositories;

public class SeasonPlayerRepository : ISeasonPlayerRepository
{
    private readonly AppDbContext _context;

    public SeasonPlayerRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Driver?> GetAsync(Guid seasonId)
    {
        var playerId = await _context.Seasons
            .Where(s => s.SeasonId == seasonId)
            .Select(s => s.PlayerDriverId)
            .FirstOrDefaultAsync();

        return playerId is null ? null : await WithTeam(_context.Driver).FirstOrDefaultAsync(d => d.DriverId == playerId);
    }

    public async Task<Driver?> GetLatestAsync()
    {
        // Drivers carry no date, but SQLite numbers its rows in the order they were added.
        var latest = _context.Driver.FromSqlRaw("SELECT * FROM \"Driver\" WHERE \"IsHuman\" = 1 ORDER BY rowid DESC LIMIT 1");

        return await WithTeam(latest).FirstOrDefaultAsync();
    }

    public Task<Driver?> GetSecondDriverAsync(Guid playerDriverId) =>
        _context.Driver.AsNoTracking().FirstOrDefaultAsync(d => d.TeammateOfId == playerDriverId && d.IsActive);

    public async Task<bool> IsNameTakenAsync(Guid seasonId, string driverName)
    {
        // Compared here: SQLite only ignores case for plain Latin letters.
        var championshipId = await ChampionshipOfAsync(seasonId);
        var names = await _context.Driver.Where(d => d.IsActive && !d.IsHuman && d.TeammateOfId == null && d.ChampionshipId == championshipId).Select(d => d.DriverName).ToListAsync();

        return names.Any(n => string.Equals(n.Trim(), driverName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public async Task SaveAsync(Guid seasonId, Driver player, Driver? secondDriver, string teamName, Guid? classItemId)
    {
        var season = await _context.Seasons.FirstOrDefaultAsync(s => s.SeasonId == seasonId)
            ?? throw new InvalidOperationException(AppText.Get("err.seasonNotFound"));

        await _context.Entry(season).ReloadAsync();
        SeasonRules.EnsureOpen(season);

        var championshipId = await ChampionshipOfAsync(seasonId);
        var oldId = season.PlayerDriverId;
        var isShared = oldId is not null && await _context.Seasons.AnyAsync(s => s.SeasonId != seasonId && s.PlayerDriverId == oldId);
        var driver = oldId is null ? null : await _context.Driver.Include(d => d.Team).FirstOrDefaultAsync(d => d.DriverId == oldId);

        var oldTeam = driver?.Team;
        var oldTeamHasRivals = oldTeam is not null && await _context.Driver.AnyAsync(d => d.Team!.TeamId == oldTeam.TeamId && !d.IsHuman && d.TeammateOfId == null && d.IsActive);
        var (team, renamed) = await ResolveTeamAsync(seasonId, championshipId, oldTeam, oldTeamHasRivals, teamName, classItemId);
        await SetClassAsync(team, classItemId);
        var teamId = team.TeamId;

        if (driver is null || isShared)
        {
            driver = new Driver
            {
                DriverId = Guid.NewGuid(),
                DriverName = player.DriverName,
                CarDisplayName = player.CarDisplayName,
                Car = player.Car,
                Skin = player.Skin,
                Age = driver?.Age,
                DriverStrength = driver?.DriverStrength,
                DriverStrengthMax = driver?.DriverStrengthMax,
                DriverAgression = driver?.DriverAgression,
                DriverAgressionMax = driver?.DriverAgressionMax,
                IsHuman = true,
                ChampionshipId = championshipId
            };
            _context.Driver.Add(driver);
        }

        driver.DriverName = player.DriverName;
        driver.Nationality = player.Nationality;
        driver.CarDisplayName = player.CarDisplayName;
        driver.Car = player.Car;
        driver.Skin = player.Skin;
        driver.Team = team;
        season.PlayerDriverId = driver.DriverId;

        if (oldId is not null)
        {
            await MoveResultsAsync(seasonId, oldId.Value, driver, renamed ? team.TeamName : null);

            foreach (var trophy in await _context.Achievements.Where(a => a.SeasonId == seasonId && a.DriverId == oldId).ToListAsync())
            {
                (trophy.DriverId, trophy.DriverName) = (driver.DriverId, driver.DriverName);
            }
        }

        var (oldSecond, second) = await SaveSecondDriverAsync(seasonId, oldId, driver, isShared, secondDriver, renamed);

        // Races that already have teams get the player's team as well. Without teams, the race still asks for all of them.
        var races = await _context.Races
            .Include(r => r.EnteredTeams)
            .Include(r => r.ExcludedDrivers)
            .Where(r => r.Season.SeasonId == seasonId && r.Status != RaceStatus.Finished && r.EnteredTeams.Any())
            .AsSplitQuery()
            .ToListAsync();

        foreach (var race in races)
        {
            // Without the player nobody is left in that team.
            if (oldTeam is not null && oldTeam.TeamId != teamId && !oldTeamHasRivals && race.EnteredTeams.FirstOrDefault(t => t.TeamId == oldTeam.TeamId) is { } left)
            {
                race.EnteredTeams.Remove(left);
            }

            if (race.EnteredTeams.All(t => t.TeamId != teamId))
            {
                race.EnteredTeams.Add(team);

                // The team joins for the player only; its other drivers were not picked for this race.
                foreach (var other in await _context.Driver.Where(d => d.Team != null && d.Team.TeamId == teamId && !d.IsHuman && d.TeammateOfId == null && d.IsActive).ToListAsync())
                {
                    race.ExcludedDrivers.Add(other);
                }
            }
        }

        if (oldSecond is not null && second is not null && oldSecond.DriverId != second.DriverId)
        {
            // This season's own copy sits out the races the shared one did.
            foreach (var race in races.Where(r => r.ExcludedDrivers.Any(d => d.DriverId == oldSecond.DriverId)))
            {
                race.ExcludedDrivers.Add(second);
            }
        }

        await _context.SaveChangesAsync();
    }

    // Returns the driver whose place in the races is taken over, together with the one who takes it.
    private async Task<(Driver? Old, Driver? Current)> SaveSecondDriverAsync(
        Guid seasonId, Guid? oldPlayerId, Driver player, bool isShared, Driver? form, bool renamed)
    {
        var old = oldPlayerId is null ? null : await _context.Driver.Include(d => d.Team)
            .FirstOrDefaultAsync(d => d.TeammateOfId == oldPlayerId && d.IsActive);
        var stays = old is not null && form?.DriverId == old.DriverId;

        // A shared one still drives in the other seasons.
        if (old is not null && !stays && !isShared)
        {
            if (await _context.DriverStandings.AnyAsync(s => s.Driver.DriverId == old.DriverId))
            {
                old.IsActive = false;
            }
            else
            {
                _context.Driver.Remove(old);
            }
        }

        if (form is null)
        {
            return (null, null);
        }

        var driver = stays && !isShared ? old! : new Driver
        {
            DriverId = Guid.NewGuid(),
            DriverName = form.DriverName,
            CarDisplayName = form.CarDisplayName,
            Car = form.Car,
            Skin = form.Skin,
            DriverAgression = stays ? old!.DriverAgression : null,
            DriverAgressionMax = stays ? old!.DriverAgressionMax : null,
            ChampionshipId = player.ChampionshipId,
            TeammateOfId = player.DriverId
        };

        if (driver != old)
        {
            _context.Driver.Add(driver);
        }

        driver.DriverName = form.DriverName;
        driver.Nationality = form.Nationality;
        driver.CarDisplayName = form.CarDisplayName;
        driver.Car = form.Car;
        driver.Skin = form.Skin;
        driver.DriverStrength = form.DriverStrength;
        driver.DriverStrengthMax = form.DriverStrengthMax;
        driver.Team = player.Team;

        if (!stays)
        {
            return (null, driver);
        }

        await MoveResultsAsync(seasonId, old!.DriverId, driver, renamed ? player.Team!.TeamName : null);
        return (old, driver);
    }

    // The season table adds points up by name, so a new name counts for the races already driven too.
    private async Task MoveResultsAsync(Guid seasonId, Guid fromDriverId, Driver driver, string? newTeamName)
    {
        var standings = await _context.DriverStandings
            .Include(s => s.Driver)
            .Where(s => s.Race.Season.SeasonId == seasonId && s.Driver.DriverId == fromDriverId)
            .ToListAsync();

        foreach (var standing in standings)
        {
            (standing.Driver, standing.DriverName) = (driver, driver.DriverName);

            // A team under a new name is still the same team.
            standing.TeamName = newTeamName ?? standing.TeamName;
        }
    }

    private async Task<(Team Team, bool Renamed)> ResolveTeamAsync(Guid seasonId, Guid championshipId, Team? current, bool currentHasRivals, string name, Guid? classItemId)
    {
        var teams = await _context.Teams.Include(t => t.ClassSettingItems).Where(t => t.ChampionshipId == championshipId && t.IsActive).ToListAsync();
        var sameName = teams.Where(t => string.Equals(t.TeamName.Trim(), name, StringComparison.OrdinalIgnoreCase)).ToList();

        // Names may repeat: the player's current team comes first, then the one in the chosen class.
        if ((sameName.FirstOrDefault(t => t.TeamId == current?.TeamId)
             ?? sameName.FirstOrDefault(t => t.ClassSettingItems.Any(i => i.ClassSettingItemId == classItemId))
             ?? sameName.FirstOrDefault()) is { } existing)
        {
            return (existing, false);
        }

        var isOwn = current is not null && !currentHasRivals && current.ChampionshipId == championshipId
            && !await _context.Seasons.AnyAsync(s => s.SeasonId != seasonId && s.PlayerDriver!.Team!.TeamId == current.TeamId);

        if (isOwn)
        {
            current!.TeamName = name;
            return (current, true);
        }

        var team = new Team { TeamId = Guid.NewGuid(), TeamName = name, ChampionshipId = championshipId };
        _context.Teams.Add(team);
        return (team, false);
    }

    // One class per class setting. A team with rivals keeps the class it has: theirs would change along.
    private async Task SetClassAsync(Team team, Guid? classItemId)
    {
        if (classItemId is null || await _context.ClassSettingItems.FirstOrDefaultAsync(i => i.ClassSettingItemId == classItemId) is not { } item)
        {
            return;
        }

        if (_context.Entry(team).State != EntityState.Added)
        {
            await _context.Entry(team).Collection(t => t.ClassSettingItems).LoadAsync();
        }

        var present = team.ClassSettingItems.FirstOrDefault(i => i.ClassSettingId == item.ClassSettingId);

        if (present?.ClassSettingItemId == item.ClassSettingItemId
            || (present is not null && await _context.Driver.AnyAsync(d => d.Team!.TeamId == team.TeamId && !d.IsHuman && d.TeammateOfId == null && d.IsActive)))
        {
            return;
        }

        if (present is not null)
        {
            team.ClassSettingItems.Remove(present);
        }

        team.ClassSettingItems.Add(item);
    }

    private Task<Guid> ChampionshipOfAsync(Guid seasonId) =>
        _context.Seasons.Where(s => s.SeasonId == seasonId).Select(s => s.Championship.ChampionshipId).FirstAsync();

    private static IQueryable<Driver> WithTeam(IQueryable<Driver> drivers) => drivers
        .AsNoTracking()
        .Include(d => d.Team)
            .ThenInclude(t => t!.ClassSettingItems)
                .ThenInclude(i => i.ClassSetting);
}
