using Microsoft.EntityFrameworkCore;
using MulticlassRace.Data;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;

namespace MulticlassRace.Repositories;

public class DriverRepository : GenericRepository<Driver>, IDriverRepository
{
    private readonly ILogger<DriverRepository> _logger;

    public DriverRepository(AppDbContext context, ILogger<DriverRepository> logger) : base(context)
    {
        _logger = logger;
    }

    public async Task<IEnumerable<Driver>> GetActiveDriversAsync(Guid? championshipId = null)
    {
        // Read-only list for display: no change tracking, and split queries so each driver row is not
        // repeated once per class item of its team.
        return await _context.Driver
            .AsNoTracking()
            .AsSplitQuery()
            .Include(d => d.Team)
                .ThenInclude(t => t!.ClassSettingItems)
                    .ThenInclude(i => i.ClassSetting)
            .Where(d => d.IsActive && !d.IsHuman && d.TeammateOfId == null && d.ChampionshipId == championshipId)
            .ToListAsync();
    }

    public async Task<IEnumerable<Driver>> GetDriversByTeamAsync(Guid teamId)
    {
        return await _context.Driver
            .Where(d => d.Team != null && d.Team.TeamId == teamId)
            .ToListAsync();
    }

    public async Task<Driver?> GetDriverWithDetailsAsync(Guid driverId)
    {
        return await _context.Driver
            .Include(d => d.Team)
                .ThenInclude(t => t!.ClassSettingItems)
                    .ThenInclude(i => i.ClassSetting)
            .FirstOrDefaultAsync(d => d.DriverId == driverId);
    }

    public Task<bool> HasResultsAsync(Guid driverId) => _context.DriverStandings.AnyAsync(s => s.Driver.DriverId == driverId);

    public async Task DeacivateDriverAsync(Guid driverId)
    {
        var driver = await _context.Driver.FirstOrDefaultAsync(d => d.DriverId == driverId);

        if (driver is not null)
        {
            driver.IsActive = false;
            await _context.SaveChangesAsync();

            return;
        }

        _logger.LogWarning("Driver with ID {DriverId} not found for deactivation.", driverId);
    }

    public async Task<IEnumerable<Driver>> SearchUnassignedDriversAsync(string? searchTerm, int limit = 10)
    {
        var drivers = await _context.Driver
            .Where(d => d.IsActive && !d.IsHuman && d.Team == null && d.ChampionshipId == null)
            .ToListAsync();

        // Matched here rather than in SQL: SQLite's text search is case-sensitive, so "giovi" would
        // not find "Giovinazzi". The unassigned drivers are few enough to filter in memory.
        var term = searchTerm?.Trim();
        var matches = string.IsNullOrEmpty(term)
            ? drivers
            : drivers.Where(d => d.DriverName.Contains(term, StringComparison.OrdinalIgnoreCase));

        return matches
            .OrderBy(d => d.DriverName, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    public async Task<int> AddMissingAsync(IEnumerable<Driver> candidates)
    {
        var existingKeys = new HashSet<string>(
            await _context.Driver
                .Where(d => !d.IsHuman && d.ChampionshipId == null)
                .Select(d => d.Car + "\u001F" + d.Skin)
                .ToListAsync(),
            StringComparer.OrdinalIgnoreCase);

        var toAdd = candidates
            .Where(d => !existingKeys.Contains(d.Car + "\u001F" + d.Skin))
            .ToList();

        if (toAdd.Count > 0)
        {
            await _context.Driver.AddRangeAsync(toAdd);
            await _context.SaveChangesAsync();
        }

        return toAdd.Count;
    }

    public async Task UpdateCarAsync(IReadOnlyCollection<Guid> driverIds, string car, string carName, IReadOnlyList<string> skins)
    {
        var drivers = await _context.Driver
            .Where(d => driverIds.Contains(d.DriverId))
            .OrderBy(d => d.DriverName)
            .ToListAsync();

        // Skins nobody else drives come first.
        var taken = (await _context.Driver
            .Where(d => d.Car == car && d.ChampionshipId == null && !driverIds.Contains(d.DriverId))
            .Select(d => d.Skin)
            .ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var order = skins.OrderBy(taken.Contains).ToList();

        for (var i = 0; i < drivers.Count; i++)
        {
            drivers[i].Car = car;
            drivers[i].CarDisplayName = carName;
            drivers[i].Skin = order.Count == 0 ? string.Empty : order[i % order.Count];
        }

        await _context.SaveChangesAsync();
    }

    public async Task UpdateAiAsync(IReadOnlyCollection<Guid> driverIds, AiRange? aggression, AiRange? strength)
    {
        var drivers = await _context.Driver
            .Where(d => driverIds.Contains(d.DriverId))
            .ToListAsync();

        foreach (var driver in drivers)
        {
            if (aggression is { } a)
            {
                (driver.DriverAgression, driver.DriverAgressionMax) = (a.Min, a.StoredMax);
            }

            if (strength is { } s)
            {
                (driver.DriverStrength, driver.DriverStrengthMax) = (s.Min, s.StoredMax);
            }
        }

        await _context.SaveChangesAsync();
    }
}
