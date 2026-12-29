using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.Services.Teams;

namespace MulticlassRace.Services.Championships;

/// <summary>
/// A championship's own teams and drivers. They start as a copy of the Teams menu and live apart from it afterwards.
/// </summary>
public interface IChampionshipTeamService
{
    /// <summary>Copies the teams the championship does not have yet, by name, and returns how many were added.</summary>
    Task<int> CopyMissingAsync(Guid championshipId);

    /// <summary>Drivers copied without a car take the one chosen for them in the main menu since.</summary>
    Task FillMissingCarsAsync(Guid championshipId);

    /// <summary>
    /// Gives every copied team its own logo file, since replacing a logo on the Teams page removes the old file.
    /// Runs after each copy and once at startup, for the copies the database update made.
    /// </summary>
    Task SeparateLogosAsync();
}

public class ChampionshipTeamService : IChampionshipTeamService
{
    private readonly ITeamRepository _teams;
    private readonly ITeamLogoStorage _logos;
    private readonly ILogger<ChampionshipTeamService> _logger;

    public ChampionshipTeamService(ITeamRepository teams, ITeamLogoStorage logos, ILogger<ChampionshipTeamService> logger)
    {
        _teams = teams;
        _logos = logos;
        _logger = logger;
    }

    public async Task<int> CopyMissingAsync(Guid championshipId)
    {
        var added = await _teams.StageCopiesAsync(championshipId, classSetting: null);
        await _teams.SaveAsync();
        await SeparateLogosAsync();

        return added;
    }

    public Task FillMissingCarsAsync(Guid championshipId) => _teams.FillMissingCarsAsync(championshipId);

    public async Task SeparateLogosAsync()
    {
        foreach (var (teamId, logo) in await _teams.GetSharedLogosAsync())
        {
            // This runs at every start, so a picture that is gone must not cost an exception each time.
            if (!_logos.Exists(logo))
            {
                continue;
            }

            try
            {
                await _teams.SetLogoAsync(teamId, await _logos.UseUploadedAsync(teamId, logo));
            }
            catch (Exception ex) when (ex is InvalidLogoException or IOException or UnauthorizedAccessException)
            {
                // The team keeps pointing at the shared picture; there is nothing better to show.
                _logger.LogWarning(ex, "Could not copy the logo of team {TeamId}.", teamId);
            }
        }
    }
}
