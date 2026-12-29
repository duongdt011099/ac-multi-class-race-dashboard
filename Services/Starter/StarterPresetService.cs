using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.Services.Browser;
using MulticlassRace.Services.Career;

namespace MulticlassRace.Services.Starter;

public interface IStarterPresetService
{
    /// <summary>Raised once the first-start question is answered, so the guided tour does not talk over it.</summary>
    event Action? Answered;

    /// <summary>Whether to ask how to begin: there is no team and no driver yet, and the user did not choose to add their own.</summary>
    Task<bool> ShouldAskAsync();

    /// <summary>The teams and drivers the preset would add.</summary>
    StarterRoster Preview();

    /// <summary>Adds the preset, without cars. Teams and drivers that already exist by name are left alone.</summary>
    Task<(int Teams, int Drivers)> CreateAsync();

    /// <summary>The user adds their own teams and drivers; the question is not asked again.</summary>
    Task ChooseManualAsync();
}

public class StarterPresetService : IStarterPresetService
{
    private const string ManualKey = "wec.starter.manual";

    private readonly ITeamRepository _teams;
    private readonly IDriverRepository _drivers;
    private readonly BrowserStorage _storage;

    public StarterPresetService(ITeamRepository teams, IDriverRepository drivers, BrowserStorage storage)
    {
        _teams = teams;
        _drivers = drivers;
        _storage = storage;
    }

    public event Action? Answered;

    public async Task<bool> ShouldAskAsync()
        => await _storage.GetAsync(ManualKey) is null
            && !(await _teams.GetActiveTeamsAsync()).Any()
            && !(await _drivers.GetActiveDriversAsync()).Any();

    public StarterRoster Preview() => StarterPreset.Build();

    public async Task<(int Teams, int Drivers)> CreateAsync()
    {
        var roster = Preview();
        var teamNames = (await _teams.GetActiveTeamsAsync()).Select(t => t.TeamName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var driverNames = (await _drivers.GetActiveDriversAsync()).Select(d => d.DriverName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var teams = roster.Teams
            .Where(t => !teamNames.Contains(t.Name))
            .Select(t => (
                new Team
                {
                    TeamId = Guid.NewGuid(),
                    TeamName = t.Name,
                    Drivers = t.Drivers.Where(d => !driverNames.Contains(d.Name)).Select(ToEntity).ToList()
                },
                StarterPreset.ClassNames(t.Class)))
            .ToList();
        var reserves = roster.Reserves.Where(d => !driverNames.Contains(d.Name)).Select(ToEntity).ToList();

        await _teams.AddRosterAsync(teams, reserves);
        Answered?.Invoke();

        return (teams.Count, teams.Sum(t => t.Item1.Drivers.Count) + reserves.Count);

        Driver ToEntity(CareerDriver d)
        {
            // The same strength and aggression a new career gives them.
            var settings = new ViewModels.CareerSettings();

            return new Driver
            {
                DriverId = Guid.NewGuid(),
                DriverName = d.Name,
                Nationality = d.Nationality,
                Car = string.Empty,
                CarDisplayName = string.Empty,
                Skin = string.Empty,
                DriverStrength = CareerRules.AiLevel(d.Rating, settings.AiLevel),
                DriverAgression = settings.AiAggression
            };
        }
    }

    public async Task ChooseManualAsync()
    {
        await _storage.SetAsync(ManualKey, "1");
        Answered?.Invoke();
    }
}

public static class StarterServiceRegistration
{
    public static IServiceCollection AddStarterServices(this IServiceCollection services)
    {
        // One per window, so the popup and the guided tour share it.
        services.AddScoped<IStarterPresetService, StarterPresetService>();

        return services;
    }
}
