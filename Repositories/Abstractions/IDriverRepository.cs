using MulticlassRace.Models;

namespace MulticlassRace.Repositories.Abstractions;

public interface IDriverRepository : IGenericRepository<Driver>
{
    Task<IEnumerable<Driver>> GetActiveDriversAsync(Guid? championshipId = null);
    Task<IEnumerable<Driver>> GetDriversByTeamAsync(Guid teamId);
    Task<Driver?> GetDriverWithDetailsAsync(Guid driverId);
    /// <summary>Deleting such a driver would take their results along.</summary>
    Task<bool> HasResultsAsync(Guid driverId);
    Task DeacivateDriverAsync(Guid driverId);
    Task<IEnumerable<Driver>> SearchUnassignedDriversAsync(string? searchTerm, int limit = 10);
    Task<int> AddMissingAsync(IEnumerable<Driver> candidates);
    /// <summary>Puts every driver in the same car, each in another of its skins for as long as there are enough.</summary>
    Task UpdateCarAsync(IReadOnlyCollection<Guid> driverIds, string car, string carName, IReadOnlyList<string> skins);

    Task UpdateAiAsync(IReadOnlyCollection<Guid> driverIds, AiRange? aggression, AiRange? strength);
}
