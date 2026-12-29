using Microsoft.EntityFrameworkCore;
using MulticlassRace.Data;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;

namespace MulticlassRace.Repositories;

public class TeamRepository : GenericRepository<Team>, ITeamRepository
{
    private readonly ILogger<TeamRepository> _logger;

    public TeamRepository(AppDbContext context, ILogger<TeamRepository> logger) : base(context)
    {
        _logger = logger;
    }

    public async Task DeacivateTeamAsync(Guid teamId)
    {
        var team = await _context.Teams.FirstOrDefaultAsync(t => t.TeamId == teamId);

        if (team is not null)
        {
            team.IsActive = false;
            await _context.SaveChangesAsync();

            return;
        }

        _logger.LogWarning("Team with ID {TeamId} not found for deactivation.", teamId);
    }

    public async Task<IEnumerable<Team>> GetActiveTeamsAsync(Guid? championshipId = null)
    {
        return await _context.Teams
        .AsNoTracking()
        .AsSplitQuery()
        .Include(team => team.ClassSettingItems)
            .ThenInclude(item => item.ClassSetting)
        .Where(t => t.IsActive && t.ChampionshipId == championshipId)
        .ToListAsync();
    }

    public async Task<IEnumerable<Team>> GetActiveTeamsWithDriversAsync(Guid? championshipId = null, Guid? playerDriverId = null)
    {
        return await _context.Teams
            .AsNoTracking()
            .AsSplitQuery()
            .Include(team => team.ClassSettingItems)
                .ThenInclude(item => item.ClassSetting)
            .Include(team => team.Drivers.Where(d => d.IsHuman ? d.DriverId == playerDriverId : d.TeammateOfId == null || d.TeammateOfId == playerDriverId))
            .Where(t => t.IsActive && t.ChampionshipId == championshipId)
            .ToListAsync();
    }

    public async Task<int> StageCopiesAsync(Guid championshipId, ClassSetting? classSetting)
    {
        var ownTeams = await _context.Teams.Where(t => t.ChampionshipId == championshipId).Select(t => t.TeamName).ToListAsync();
        var ownDrivers = await _context.Driver.Where(d => d.ChampionshipId == championshipId && d.IsActive).Select(d => d.DriverName).ToListAsync();
        var teamNames = ownTeams.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var driverNames = ownDrivers.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The copies link to the same class items, so those have to be the tracked ones.
        var items = await _context.ClassSettingItems.ToDictionaryAsync(i => i.ClassSettingItemId);
        var teams = (await GetActiveTeamsAsync()).Where(t => !teamNames.Contains(t.TeamName)).ToList();
        var copies = new Dictionary<Guid, Team>();

        foreach (var team in teams)
        {
            var copy = new Team
            {
                TeamId = Guid.NewGuid(),
                TeamName = team.TeamName,
                TeamLogo = team.TeamLogo,
                ChampionshipId = championshipId,
                ClassSettingItems = team.ClassSettingItems.Select(i => items[i.ClassSettingItemId]).ToList()
            };

            if (classSetting is not null && copy.ClassSettingItems.All(i => i.ClassSettingId != classSetting.ClassSettingId)
                && classSetting.Items.FirstOrDefault(i => copy.ClassSettingItems.Any(own => string.Equals(own.Name, i.Name, StringComparison.OrdinalIgnoreCase))) is { } match)
            {
                copy.ClassSettingItems.Add(match);
            }

            copies[team.TeamId] = copy;
            _context.Teams.Add(copy);
        }

        // Drivers without a team come along only the first time, as reserves.
        var takeReserves = ownTeams.Count == 0 && ownDrivers.Count == 0;
        var drivers = await _context.Driver.AsNoTracking().Include(d => d.Team)
            .Where(d => d.ChampionshipId == null && d.IsActive && !d.IsHuman).ToListAsync();

        foreach (var driver in drivers)
        {
            var team = driver.Team is null ? null : copies.GetValueOrDefault(driver.Team.TeamId);

            // Results are matched by name, so nobody joins a second time.
            if ((team is null && !takeReserves) || driverNames.Contains(driver.DriverName))
            {
                continue;
            }

            _context.Driver.Add(new Driver
            {
                DriverId = Guid.NewGuid(),
                ChampionshipId = championshipId,
                Team = team,
                DriverName = driver.DriverName,
                CarDisplayName = driver.CarDisplayName,
                Car = driver.Car,
                Skin = driver.Skin,
                Nationality = driver.Nationality,
                Age = driver.Age,
                DriverAgression = driver.DriverAgression,
                DriverAgressionMax = driver.DriverAgressionMax,
                DriverStrength = driver.DriverStrength,
                DriverStrengthMax = driver.DriverStrengthMax
            });
        }

        return teams.Count;
    }

    public async Task FillMissingCarsAsync(Guid championshipId)
    {
        var missing = await _context.Driver.Where(d => d.ChampionshipId == championshipId && !d.IsHuman && d.Car == "").ToListAsync();

        if (missing.Count == 0)
        {
            return;
        }

        var cars = (await _context.Driver.AsNoTracking()
                .Where(d => d.ChampionshipId == null && d.IsActive && !d.IsHuman && d.Car != "").ToListAsync())
            .GroupBy(d => d.DriverName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var driver in missing)
        {
            if (cars.TryGetValue(driver.DriverName, out var source))
            {
                (driver.Car, driver.CarDisplayName, driver.Skin) = (source.Car, source.CarDisplayName, source.Skin);
            }
        }

        await _context.SaveChangesAsync();
    }

    public Task SaveAsync() => _context.SaveChangesAsync();

    public async Task<IReadOnlyList<(Guid TeamId, string Logo)>> GetSharedLogosAsync()
    {
        var teams = await _context.Teams
            .Where(t => t.ChampionshipId != null && t.TeamLogo != null && t.TeamLogo != "")
            .Select(t => new { t.TeamId, Logo = t.TeamLogo! })
            .ToListAsync();

        // A team's own file is named after its id.
        return teams.Where(t => !t.Logo.Contains(t.TeamId.ToString(), StringComparison.OrdinalIgnoreCase))
            .Select(t => (t.TeamId, t.Logo)).ToList();
    }

    public async Task SetLogoAsync(Guid teamId, string logo)
    {
        if (await _context.Teams.FirstOrDefaultAsync(t => t.TeamId == teamId) is { } team)
        {
            team.TeamLogo = logo;
            await _context.SaveChangesAsync();
        }
    }

    public async Task<Team?> GetTeamDetailsAsync(Guid teamId)
    {
        return await _context.Teams
            .Include(t => t.ClassSettingItems)
                .ThenInclude(item => item.ClassSetting)
            .Include(t => t.Drivers)
            .FirstOrDefaultAsync(t => t.TeamId == teamId);
    }

    public async Task AddRosterAsync(IReadOnlyCollection<(Team Team, string[] ClassNames)> teams, IReadOnlyCollection<Driver> reserves)
    {
        var items = await _context.ClassSettingItems.OrderBy(i => i.Order).ToListAsync();

        foreach (var (team, classNames) in teams)
        {
            // At most one class per setting.
            team.ClassSettingItems = items
                .Where(i => classNames.Contains(i.Name, StringComparer.OrdinalIgnoreCase))
                .DistinctBy(i => i.ClassSettingId)
                .ToList();
            _context.Teams.Add(team);
        }

        _context.Driver.AddRange(reserves);
        await _context.SaveChangesAsync();
    }

    public async Task CreateTeamAsync(Team team, IReadOnlyCollection<Guid> classItemIds, IReadOnlyCollection<Guid> driverIds)
    {
        var classItems = await ResolveClassItemsAsync(classItemIds);

        foreach (var item in classItems)
        {
            team.ClassSettingItems.Add(item);
        }

        var requestedIds = driverIds.ToList();
        var drivers = await _context.Driver 
            .Where(d => requestedIds.Contains(d.DriverId) && d.Team == null && d.ChampionshipId == team.ChampionshipId)
            .ToListAsync();

        foreach (var driver in drivers)
        {
            driver.Team = team;
            team.Drivers.Add(driver);
        }

        await _context.Teams.AddAsync(team);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateTeamAsync(Team team, IReadOnlyCollection<Guid> classItemIds, IReadOnlyCollection<Guid> driverIds)
    {
        var existing = await _context.Teams
            .Include(t => t.ClassSettingItems)
            .Include(t => t.Drivers)
            .FirstOrDefaultAsync(t => t.TeamId == team.TeamId);

        if (existing is null)
        {
            _logger.LogWarning("Team with ID {TeamId} not found for update.", team.TeamId);
            return;
        }

        var classItems = await ResolveClassItemsAsync(classItemIds);

        existing.TeamName = team.TeamName;
        existing.TeamLogo = team.TeamLogo;
        existing.IsActive = team.IsActive;

        existing.ClassSettingItems.Clear();

        foreach (var item in classItems)
        {
            existing.ClassSettingItems.Add(item);
        }

        var requestedIds = driverIds.ToList();
        var currentIds = existing.Drivers.Select(d => d.DriverId).ToHashSet();

        foreach (var driver in existing.Drivers.Where(d => !d.IsHuman && !requestedIds.Contains(d.DriverId)).ToList())
        {
            existing.Drivers.Remove(driver);
            driver.Team = null;
        }

        var toAdd = await _context.Driver
            .Where(d => requestedIds.Contains(d.DriverId) && !currentIds.Contains(d.DriverId) && d.Team == null && d.ChampionshipId == existing.ChampionshipId)
            .ToListAsync();

        foreach (var driver in toAdd)
        {
            driver.Team = existing;
            existing.Drivers.Add(driver);
        }

        await _context.SaveChangesAsync();
    }

    public async Task UpdateClassesAsync(IReadOnlyCollection<Guid> teamIds, IReadOnlyCollection<Guid> classItemIds)
    {
        var classItems = await ResolveClassItemsAsync(classItemIds);

        var teams = await _context.Teams
            .Include(t => t.ClassSettingItems)
            .Where(t => teamIds.Contains(t.TeamId))
            .ToListAsync();

        foreach (var team in teams)
        {
            team.ClassSettingItems.Clear();

            foreach (var item in classItems)
            {
                team.ClassSettingItems.Add(item);
            }
        }

        await _context.SaveChangesAsync();
    }

    private async Task<List<ClassSettingItem>> ResolveClassItemsAsync(IEnumerable<Guid> itemIds)
    {
        var requested = itemIds.Distinct().ToList();

        if (requested.Count == 0)
        {
            return new List<ClassSettingItem>();
        }

        var items = await _context.ClassSettingItems
            .Include(i => i.ClassSetting)
            .Where(i => requested.Contains(i.ClassSettingItemId))
            .ToListAsync();

        var found = items.Select(i => i.ClassSettingItemId).ToHashSet();

        if (found.Count != requested.Count)
        {
            throw new InvalidOperationException("One or more selected class items no longer exist.");
        }

        var duplicateSetting = items
            .GroupBy(i => i.ClassSettingId)
            .FirstOrDefault(g => g.Count() > 1);

        if (duplicateSetting is not null)
        {
            var settingName = duplicateSetting.First().ClassSetting.ClassSettingName;
            throw new InvalidOperationException(
                $"A team can only have one class from the same setting ('{settingName}').");
        }

        return items
            .OrderBy(i => i.ClassSetting.ClassSettingName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Order)
            .ToList();
    }
}