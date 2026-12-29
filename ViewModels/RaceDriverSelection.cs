using MulticlassRace.Services.Localization;

namespace MulticlassRace.ViewModels;

/// <summary>
/// Which teams and which of their drivers are entered in a race. A selected team races with all of its
/// active drivers except the ones unticked here, so a driver added to the team later joins by default.
/// Every team's driver list starts closed and opens from its own button, selected or not. Ticking a
/// driver of a team that is not entered enters the team with just that driver; unticking a team's last
/// driver takes the team out of the race.
/// </summary>
public sealed class RaceDriverSelection
{
    private readonly HashSet<Guid> _teamIds;
    private readonly HashSet<Guid> _excludedDriverIds;
    private readonly HashSet<Guid> _expandedTeamIds = new();

    public RaceDriverSelection()
        : this(Array.Empty<Guid>(), Array.Empty<Guid>())
    {
    }

    public RaceDriverSelection(IEnumerable<Guid> teamIds, IEnumerable<Guid> excludedDriverIds)
    {
        _teamIds = teamIds.ToHashSet();
        _excludedDriverIds = excludedDriverIds.ToHashSet();
    }

    public IReadOnlySet<Guid> SelectedTeamIds => _teamIds;

    public bool HasTeams => _teamIds.Count > 0;

    public bool IsTeamSelected(Guid teamId) => _teamIds.Contains(teamId);

    /// <summary>The drivers that can race for the team: its active ones, by name.</summary>
    public static IReadOnlyList<DriverModel> DriversOf(TeamModel team)
    {
        return team.Drivers
            .Where(d => d.IsActive)
            .OrderBy(d => d.DriverName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool IsDriverSelected(TeamModel team, Guid driverId)
        => IsDriverSelected(team.TeamId, driverId);

    public bool IsDriverSelected(Guid teamId, Guid driverId)
        => _teamIds.Contains(teamId) && !_excludedDriverIds.Contains(driverId);

    public int SelectedDriverCount(TeamModel team)
        => _teamIds.Contains(team.TeamId) ? DriversOf(team).Count(d => !_excludedDriverIds.Contains(d.DriverId)) : 0;

    /// <summary>Such as "2 / 3 drivers"; "0 / 3 drivers" for a team that is not entered.</summary>
    public string DriverCountLabel(TeamModel team)
    {
        var total = DriversOf(team).Count;

        return AppText.Get(total == 1 ? "raceTeams.driverCountOne" : "raceTeams.driverCount", SelectedDriverCount(team), total);
    }

    /// <summary>Whether the team's driver list is open; only its button opens or closes it.</summary>
    public bool IsExpanded(Guid teamId) => _expandedTeamIds.Contains(teamId);

    public void ToggleExpanded(Guid teamId)
    {
        if (!_expandedTeamIds.Remove(teamId))
        {
            _expandedTeamIds.Add(teamId);
        }
    }

    /// <summary>Selecting a team enters all of its drivers; deselecting takes it out.</summary>
    public void ToggleTeam(TeamModel team)
    {
        if (_teamIds.Contains(team.TeamId))
        {
            RemoveTeam(team);
        }
        else
        {
            AddTeam(team);
        }
    }

    /// <summary>Ticks or unticks every team given (the visible ones).</summary>
    public void SetTeams(IEnumerable<TeamModel> teams, bool selected)
    {
        foreach (var team in teams)
        {
            if (selected && !_teamIds.Contains(team.TeamId))
            {
                AddTeam(team);
            }
            else if (!selected)
            {
                RemoveTeam(team);
            }
        }
    }

    /// <summary>
    /// Ticks or unticks one driver. Ticking a driver of a team that is not entered enters the team with
    /// only that driver. Unticking the last ticked driver takes the team out of the race.
    /// </summary>
    public void ToggleDriver(TeamModel team, Guid driverId)
    {
        if (!_teamIds.Contains(team.TeamId))
        {
            _teamIds.Add(team.TeamId);

            foreach (var driver in team.Drivers)
            {
                _excludedDriverIds.Add(driver.DriverId);
            }

            _excludedDriverIds.Remove(driverId);
            return;
        }

        if (!_excludedDriverIds.Add(driverId))
        {
            _excludedDriverIds.Remove(driverId);
            return;
        }

        if (SelectedDriverCount(team) == 0)
        {
            RemoveTeam(team);
        }
    }

    /// <summary>Enters the driver, with the rest of the team when the team is not in the race yet.</summary>
    public void EnterDriver(TeamModel team, Guid driverId)
    {
        if (!_teamIds.Contains(team.TeamId))
        {
            AddTeam(team);
        }

        _excludedDriverIds.Remove(driverId);
    }

    /// <summary>The unticked drivers of the selected teams, which is what gets saved.</summary>
    public IReadOnlyCollection<Guid> ExcludedDriverIds(IEnumerable<TeamModel> teams)
    {
        return teams
            .Where(t => _teamIds.Contains(t.TeamId))
            .SelectMany(t => t.Drivers)
            .Select(d => d.DriverId)
            .Where(_excludedDriverIds.Contains)
            .ToList();
    }

    private void AddTeam(TeamModel team)
    {
        _teamIds.Add(team.TeamId);
        ClearExclusions(team);
    }

    private void RemoveTeam(TeamModel team)
    {
        _teamIds.Remove(team.TeamId);
        ClearExclusions(team);
    }

    private void ClearExclusions(TeamModel team)
    {
        foreach (var driver in team.Drivers)
        {
            _excludedDriverIds.Remove(driver.DriverId);
        }
    }
}
