using MulticlassRace.Models;

namespace MulticlassRace.Repositories.Abstractions;

public interface ITeamRepository : IGenericRepository<Team>
{
    /// <param name="championshipId">Null for the teams of the main menu.</param>
    Task<IEnumerable<Team>> GetActiveTeamsAsync(Guid? championshipId = null);

    /// <param name="playerDriverId">The player to include with their team; players of other seasons never are.</param>
    Task<IEnumerable<Team>> GetActiveTeamsWithDriversAsync(Guid? championshipId = null, Guid? playerDriverId = null);

    /// <summary>
    /// Adds copies of the main menu's teams and drivers to a championship without saving, so they are stored together
    /// with whatever else is being saved. Teams it already has by name are left out. A copy without a class in
    /// <paramref name="classSetting"/> gets the one named like a class it has.
    /// </summary>
    Task<int> StageCopiesAsync(Guid championshipId, ClassSetting? classSetting);

    /// <summary>
    /// Championship drivers copied before they had a car take the one their namesake in the main menu has by now.
    /// A car already set is never changed.
    /// </summary>
    Task FillMissingCarsAsync(Guid championshipId);

    Task SaveAsync();

    /// <summary>Championship teams whose logo is still the file of another team.</summary>
    Task<IReadOnlyList<(Guid TeamId, string Logo)>> GetSharedLogosAsync();

    Task SetLogoAsync(Guid teamId, string logo);

    Task<Team?> GetTeamDetailsAsync(Guid teamId);
    Task DeacivateTeamAsync(Guid teamId);
    Task CreateTeamAsync(Team team, IReadOnlyCollection<Guid> classItemIds, IReadOnlyCollection<Guid> driverIds);
    /// <summary>
    /// Adds teams with their drivers, and drivers without a team, in one save. Each team gets the class of every class
    /// setting that goes by one of its names.
    /// </summary>
    Task AddRosterAsync(IReadOnlyCollection<(Team Team, string[] ClassNames)> teams, IReadOnlyCollection<Driver> reserves);

    Task UpdateClassesAsync(IReadOnlyCollection<Guid> teamIds, IReadOnlyCollection<Guid> classItemIds);
    Task UpdateTeamAsync(Team team, IReadOnlyCollection<Guid> classItemIds, IReadOnlyCollection<Guid> driverIds);
}
