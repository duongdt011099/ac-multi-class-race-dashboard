using MulticlassRace.Models;

namespace MulticlassRace.Repositories.Abstractions;

public interface ISeasonPlayerRepository
{
    /// <summary>The player of a season with their team and its classes; null when none is chosen yet.</summary>
    Task<Driver?> GetAsync(Guid seasonId);

    /// <summary>The player set up last in any season, to start a new season (or a quick race) with.</summary>
    Task<Driver?> GetLatestAsync();

    /// <summary>The second driver of a player; null when they race alone.</summary>
    Task<Driver?> GetSecondDriverAsync(Guid playerDriverId);

    /// <summary>True when an active driver of the season's championship has this name.</summary>
    Task<bool> IsNameTakenAsync(Guid seasonId, string driverName);

    /// <summary>
    /// Saves the player of one season. Seasons may share a player (cloned ones, and all from before players belonged
    /// to seasons); then this season gets a player of its own and its results and trophies move along.
    /// The team goes by its name: one the championship has is joined, otherwise the player's own team is renamed. A new
    /// team is made when there is none, or when rivals or another season use it too.
    /// The second driver races for the same team. One with an empty id is new and takes the place of the last one, whose
    /// results stay; null leaves the player alone.
    /// </summary>
    Task SaveAsync(Guid seasonId, Driver player, Driver? secondDriver, string teamName, Guid? classItemId);
}
