using MulticlassRace.Models;

namespace MulticlassRace.Services.Races;

public interface IRaceSessionLauncher
{
    /// <summary>
    /// Writes the race.ini for the chosen session and starts Assetto Corsa with it. Throws
    /// <see cref="SafetyCarPitCapacityException"/> when only the safety car does not fit the pits; start
    /// again with <paramref name="withoutSafetyCar"/> to leave it out. Throws <see cref="PitCapacityException"/>
    /// when the cars themselves do not fit; start again with <paramref name="cutGrid"/> to leave some out.
    /// </summary>
    Task LaunchSessionAsync(Guid raceId, SessionType sessionType, string weather, double sunAngle, bool penalties = true, bool withoutSafetyCar = false, bool cutGrid = false);
}
