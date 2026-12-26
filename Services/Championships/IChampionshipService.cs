using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Championships;

public interface IChampionshipService
{
    Task<IEnumerable<ChampionshipModel>> GetActiveChampionshipsAsync();
    Task<ChampionshipFormModel?> GetChampionshipByIdAsync(Guid championshipId);
    Task CreateChampionshipAsync(ChampionshipFormModel model);

    /// <summary>
    /// Creates a championship with one season and all races of a real calendar. The races have no track yet:
    /// the user picks one for each, since the real circuits may not be installed.
    /// </summary>
    Task<CreatedChampionship> CreateFromPresetAsync(ChampionshipPresetFormModel model);

    Task UpdateChampionshipAsync(ChampionshipFormModel model);
    Task DeleteChampionshipAsync(Guid championshipId);
}