using MulticlassRace.Mapping;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Championships;

public class SeasonService : ISeasonService
{
    private readonly ISeasonRepository _seasonRepository;
    private readonly IRaceRepository _raceRepository;
    private readonly IChampionshipRepository _championshipRepository;
    private readonly ISeasonCompletionService _completionService;

    public SeasonService(
        ISeasonRepository seasonRepository,
        IRaceRepository raceRepository,
        IChampionshipRepository championshipRepository,
        ISeasonCompletionService completionService)
    {
        _seasonRepository = seasonRepository;
        _raceRepository = raceRepository;
        _championshipRepository = championshipRepository;
        _completionService = completionService;
    }

    public async Task<IEnumerable<SeasonModel>> GetSeasonsByChampionshipAsync(Guid championshipId)
    {
        var seasons = await _seasonRepository.GetSeasonsByChampionshipAsync(championshipId);

        return seasons.Select(s => s.ToModel());
    }

    public async Task SetSeasonClassSettingAsync(Guid seasonId, Guid classSettingId)
    {
        if (classSettingId == Guid.Empty)
        {
            throw new InvalidOperationException(AppText.Get("err.classSystemRequired"));
        }

        var season = await _seasonRepository.GetByIdAsync(seasonId);

        if (season is null)
        {
            throw new InvalidOperationException(AppText.Get("err.seasonNotFound"));
        }

        if (season.ClassSettingId is not null)
        {
            throw new InvalidOperationException(AppText.Get("err.classSystemFixed"));
        }

        // Races already created keep the class setting they were made with; only new races follow.
        season.ClassSettingId = classSettingId;

        await _seasonRepository.UpdateAsync(season);
    }

    public async Task CreateSeasonAsync(
        Guid championshipId,
        string seasonName,
        Guid classSettingId,
        int numberOfRounds = Season.DefaultNumberOfRounds)
    {
        if (classSettingId == Guid.Empty)
        {
            throw new InvalidOperationException(AppText.Get("err.classSystemRequired"));
        }

        var championship = await _championshipRepository.GetByIdAsync(championshipId);

        if (championship is null)
        {
            throw new InvalidOperationException(AppText.Get("err.championshipNotFound"));
        }

        var season = new Season
        {
            SeasonId = Guid.NewGuid(),
            SeasonName = seasonName.Trim(),
            Championship = championship,
            ClassSettingId = classSettingId,
            NumberOfRounds = ValidateRounds(numberOfRounds)
        };

        await _seasonRepository.AddAsync(season);
    }

    public async Task<SeasonModel> CloneSeasonAsync(Guid sourceSeasonId, string newSeasonName)
    {
        if (string.IsNullOrWhiteSpace(newSeasonName))
        {
            throw new InvalidOperationException(AppText.Get("err.seasonNameRequired"));
        }

        var source = await _seasonRepository.GetSeasonWithRacesAsync(sourceSeasonId);

        if (source is null)
        {
            throw new InvalidOperationException(AppText.Get("err.seasonNotFound"));
        }

        var clone = new Season
        {
            SeasonId = Guid.NewGuid(),
            SeasonName = newSeasonName.Trim(),
            Championship = source.Championship,
            ClassSettingId = source.ClassSettingId,
            NumberOfRounds = source.NumberOfRounds,
            PlayerDriverId = source.PlayerDriverId
        };

        foreach (var race in source.Races)
        {
            clone.Races.Add(new Race
            {
                RaceId = Guid.NewGuid(),
                RaceName = race.RaceName,
                Country = race.Country,
                Status = RaceStatus.NotStarted,
                TrackName = race.TrackName,
                TrackLayout = race.TrackLayout,
                RoundNumber = race.RoundNumber,
                Venue = race.Venue,
                NumberOfLaps = race.NumberOfLaps,
                RaceDuration = race.RaceDuration,
                TimedRaceMinutes = race.TimedRaceMinutes,
                UseSafetyCar = race.UseSafetyCar,
                PracticeSessionMinutes = race.PracticeSessionMinutes,
                QualifyingSessionMinutes = race.QualifyingSessionMinutes,
                PointSettingId = race.PointSettingId,
                PointSetting = race.PointSetting,
                ClassSettingId = race.ClassSettingId,
                ClassSetting = race.ClassSetting,
                Season = clone,
                Sessions = new List<Session>(),
                EnteredTeams = new List<Team>()
            });
        }

        await _seasonRepository.AddAsync(clone);

        return clone.ToModel();
    }

    public async Task SetSeasonRoundsAsync(Guid seasonId, int numberOfRounds)
    {
        ValidateRounds(numberOfRounds);

        var season = await _seasonRepository.GetSeasonWithRacesAsync(seasonId);

        if (season is null)
        {
            throw new InvalidOperationException(AppText.Get("err.seasonNotFound"));
        }

        if (season.IsFinished)
        {
            throw new InvalidOperationException(SeasonRules.FinishedMessage);
        }

        if (numberOfRounds < season.Races.Count)
        {
            throw new InvalidOperationException(
                $"The season already has {season.Races.Count} races. Delete races first to go below that.");
        }

        season.NumberOfRounds = numberOfRounds;
        await _seasonRepository.UpdateAsync(season);

        // Lowering the rounds to what is already raced ends the season right away.
        await _completionService.TryFinishSeasonAsync(seasonId);
    }

    public async Task DeleteSeasonAsync(Guid seasonId)
    {
        var season = await _seasonRepository.GetByIdAsync(seasonId);

        if (season?.IsFinished == true)
        {
            throw new InvalidOperationException(SeasonRules.FinishedMessage);
        }

        await _seasonRepository.DeleteAsync(seasonId);
    }

    private static int ValidateRounds(int numberOfRounds)
    {
        if (numberOfRounds < Season.MinRounds || numberOfRounds > Season.MaxRounds)
        {
            throw new InvalidOperationException(
                $"The number of rounds must be between {Season.MinRounds} and {Season.MaxRounds}.");
        }

        return numberOfRounds;
    }

    public async Task<IEnumerable<DriverStandingsModel>> GetDriverStandingsAsync(Guid seasonId)
    {
        var races = await _raceRepository.GetRacesBySeasonAsync(seasonId);

        if (races is null)
        {
            throw new InvalidOperationException(AppText.Get("err.seasonNotFound"));
        }

        var raceSessions = (await Task.WhenAll(
            races.Select(async race =>
            {
                var sessions = await _raceRepository.GetSessionsByRaceAsync(race.RaceId);

                if (sessions is null)
                {
                    throw new InvalidOperationException(AppText.Get("err.sessionsNotFound"));
                }

                return sessions.FirstOrDefault(s => s.SessionType == SessionType.Race);
            })
        ))
        .Where(session => session is not null)
        .Select(session => session!)
        .ToList();

        if (!raceSessions.Any())
        {
            return new List<DriverStandingsModel>();
        }

        var unionedDrivers = raceSessions
            .SelectMany(s => s.DriverStandings)
            .GroupBy(dr => dr.DriverName)
            .Select(g => g)
            .ToList();

        var driverStandings = unionedDrivers.Select((driverGroup, index) =>
        {
            var driverStanding = driverGroup.First();
            var sumPoints = driverGroup.Sum(d => d.Points);
            return new DriverStandingsModel
            {
                SeasonId = seasonId,
                DriverName = driverStanding.DriverName,
                DriverClass = driverStanding.TeamClassName,
                TeamLogoUrl = driverStanding.Driver.Team?.TeamLogo,
                TeamName = driverStanding.TeamName,
                Points = driverGroup.Sum(d => d.Points)
            };
        }).OrderBy(s => s.DriverClass).ThenByDescending(s => s.Points).ToList();

        return driverStandings;
    }
}