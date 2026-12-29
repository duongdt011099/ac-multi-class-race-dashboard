using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Championships;

public interface IAchievementService
{
    /// <summary>The trophies of one driver, season trophies first (best first), then race wins, newest first.</summary>
    Task<IReadOnlyList<AchievementModel>> GetForDriverAsync(Guid driverId);

    /// <summary>Every trophy the player won, whatever name they raced under, in the same order.</summary>
    Task<IReadOnlyList<AchievementModel>> GetAllAsync();
}
