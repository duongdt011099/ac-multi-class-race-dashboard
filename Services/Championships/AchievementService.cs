using MulticlassRace.Mapping;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Championships;

public class AchievementService : IAchievementService
{
    private readonly IAchievementRepository _achievementRepository;

    public AchievementService(IAchievementRepository achievementRepository)
    {
        _achievementRepository = achievementRepository;
    }

    public async Task<IReadOnlyList<AchievementModel>> GetForDriverAsync(Guid driverId)
    {
        return Sort(await _achievementRepository.GetByDriverAsync(driverId));
    }

    public async Task<IReadOnlyList<AchievementModel>> GetAllAsync() => Sort(await _achievementRepository.GetAllAsync());

    private static List<AchievementModel> Sort(IEnumerable<Models.Achievement> achievements)
    {
        return achievements
            .Select(a => a.ToModel())
            .OrderBy(a => a.IsSeasonTrophy ? 0 : 1)
            .ThenBy(a => a.Position)
            .ThenByDescending(a => a.EarnedAt)
            .ToList();
    }
}
