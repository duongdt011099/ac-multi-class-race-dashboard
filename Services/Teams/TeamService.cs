using MulticlassRace.Mapping;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Teams;

public class TeamService : ITeamService
{
    private readonly ITeamRepository _teamRepository;
    private readonly AssettoCorsaPathResolver _pathResolver;

    public TeamService(ITeamRepository teamRepository, AssettoCorsaPathResolver pathResolver)
    {
        _teamRepository = teamRepository;
        _pathResolver = pathResolver;
    }

    public Task DeacivateTeamAsync(Guid teamId)
    {
        return _teamRepository.DeacivateTeamAsync(teamId);
    }

    public async Task<IEnumerable<TeamModel>> GetActiveTeamsAsync()
    {
        var teams = await _teamRepository.GetActiveTeamsAsync();

        return teams
            .Select(t => t.ToModel())
            .OrderBy(t => t.TeamName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IEnumerable<TeamModel>> GetActiveTeamsWithDriversAsync(Guid? championshipId = null, Guid? playerDriverId = null)
    {
        var teams = await _teamRepository.GetActiveTeamsWithDriversAsync(championshipId, playerDriverId);
        var gamePath = (await _pathResolver.GetAsync()).Path;

        return teams
            .Select(t => t.ToModel(includeDrivers: true, gamePath))
            .OrderBy(t => t.TeamName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<TeamModel?> GetTeamByIdAsync(Guid teamId)
    {
        var team = await _teamRepository.GetTeamDetailsAsync(teamId);

        if (team is null)
        {
            return null;
        }

        var gamePath = (await _pathResolver.GetAsync()).Path;
        var model = team.ToModel(includeDrivers: true, gamePath);

        // Players belong to a season, not to the team's own line-up.
        model.Drivers = model.Drivers.Where(d => !d.IsHuman).ToList();
        return model;
    }

    public Task CreateTeamAsync(TeamFormModel team, IReadOnlyCollection<Guid> driverIds)
    {
        return _teamRepository.CreateTeamAsync(ToTeam(team), team.ClassSettingItemIds, driverIds);
    }

    public Task UpdateTeamAsync(TeamFormModel team, IReadOnlyCollection<Guid> driverIds)
    {
        return _teamRepository.UpdateTeamAsync(ToTeam(team), team.ClassSettingItemIds, driverIds);
    }

    public async Task BatchUpdateClassesAsync(IReadOnlyCollection<Guid> teamIds, IReadOnlyCollection<Guid> classItemIds)
    {
        if (teamIds.Count == 0 || classItemIds.Count == 0)
        {
            return;
        }

        await _teamRepository.UpdateClassesAsync(teamIds, classItemIds);
    }

    private static Models.Team ToTeam(TeamFormModel model)
    {
        return new Models.Team
        {
            TeamId = model.TeamId,
            TeamName = model.TeamName,
            TeamLogo = model.TeamLogo,
            IsActive = model.IsActive
        };
    }
}