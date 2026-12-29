using MulticlassRace.Models;

namespace MulticlassRace.Repositories.Abstractions;

public interface ICareerRepository
{
    /// <summary>Every saved career, the last one played first.</summary>
    Task<IReadOnlyList<Career>> GetAllAsync();

    Task<Career?> GetAsync(Guid careerId);

    /// <summary>Saves the career document; an unknown id becomes a new career.</summary>
    Task SaveStateJsonAsync(Guid careerId, string stateJson);

    Task DeleteAsync(Guid careerId);
}
