namespace MulticlassRace.ViewModels;

/// <summary>
/// Why the player cannot take part in a race: their driver has no team, or the team holds no class of
/// the race's class setting. Such a team is not offered in the race's team list, so without this the
/// session would start without the player's own car.
/// </summary>
public sealed record PlayerClassProblem(Guid DriverId, string DriverName, Guid? TeamId, string? TeamName, string ClassSettingName)
{
    public bool HasTeam => TeamId is not null;

    public string Message => HasTeam
        ? AppText.Get("sessions.playerNoClass", DriverName, TeamName ?? "", ClassSettingName)
        : AppText.Get("sessions.playerNoTeam", DriverName);

    /// <summary>The page that fixes it, with the team's (or driver's) editor open.</summary>
    public string FixUrl => HasTeam ? $"teams?edit={TeamId}" : $"drivers?edit={DriverId}";

    /// <summary>Null when the player can race, or when there is no human driver or class setting to check.</summary>
    public static PlayerClassProblem? Find(DriverModel? human, Guid? classSettingId, string? classSettingName)
    {
        if (human is null || classSettingId is null || human.ClassTags.Any(t => t.ClassSettingId == classSettingId))
        {
            return null;
        }

        return new PlayerClassProblem(human.DriverId, human.DriverName, human.TeamId, human.TeamName, classSettingName ?? "");
    }
}
