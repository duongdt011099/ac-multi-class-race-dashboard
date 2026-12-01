using MulticlassRace.Models;

namespace MulticlassRace.Repositories.Abstractions;

public interface ITeamRepository : IGenericRepository<Team>
{
    Task<IEnumerable<Team>> GetActiveTeamsAsync();
    Task<IEnumerable<Team>> GetActiveTeamsWithDriversAsync();
    Task<Team?> GetTeamDetailsAsync(Guid teamId);
    Task DeacivateTeamAsync(Guid teamId);
    Task CreateTeamAsync(Team team, IReadOnlyCollection<Guid> classItemIds, IReadOnlyCollection<Guid> driverIds);
    Task UpdateClassesAsync(IReadOnlyCollection<Guid> teamIds, IReadOnlyCollection<Guid> classItemIds);
    Task UpdateTeamAsync(Team team, IReadOnlyCollection<Guid> classItemIds, IReadOnlyCollection<Guid> driverIds);
}
