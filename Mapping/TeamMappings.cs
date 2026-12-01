using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Mapping;

public static class TeamMappings
{
    /// <summary>
    /// The team with its class tags. Drivers are only mapped on request, because most screens list
    /// teams without them and the drivers are not always loaded. <paramref name="gamePath"/> gives the
    /// drivers their car image links.
    /// </summary>
    public static TeamModel ToModel(this Team team, bool includeDrivers = false, string? gamePath = null)
    {
        return new TeamModel
        {
            TeamId = team.TeamId,
            TeamName = team.TeamName,
            TeamLogo = team.TeamLogo,
            ClassTags = team.ClassSettingItems.ToClassTags(),
            IsActive = team.IsActive,
            Drivers = includeDrivers
                ? team.Drivers.Select(d => d.ToSummaryModel(gamePath)).ToList()
                : new List<DriverModel>()
        };
    }
}
