using MulticlassRace.Mapping;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.ViewModels;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Championships;

namespace MulticlassRace.Services.Races;

public class RaceService : IRaceService
{
    private readonly IRaceRepository _raceRepository;
    private readonly ISeasonRepository _seasonRepository;
    private readonly IPointSettingRepository _pointSettingRepository;
    private readonly IClassSettingRepository _classSettingRepository;
    private readonly ITrackService _trackService;

    public RaceService(
        IRaceRepository raceRepository,
        ISeasonRepository seasonRepository,
        IPointSettingRepository pointSettingRepository,
        IClassSettingRepository classSettingRepository,
        ITrackService trackService)
    {
        _raceRepository = raceRepository;
        _seasonRepository = seasonRepository;
        _pointSettingRepository = pointSettingRepository;
        _classSettingRepository = classSettingRepository;
        _trackService = trackService;
    }

    public async Task<IEnumerable<RaceModel>> GetRacesBySeasonAsync(Guid seasonId)
    {
        var races = await _raceRepository.GetRacesBySeasonAsync(seasonId);

        return races.Select(r => r.ToModel());
    }

    public async Task<RaceModel?> GetRaceByIdAsync(Guid raceId)
    {
        var race = await _raceRepository.GetRaceWithClassSettingAsync(raceId);

        return race?.ToModel();
    }

    public async Task<IEnumerable<RaceModel>> GetCandidateRacesAsync(string? trackName, SessionType sessionType)
    {
        // Race results replace a race session and may target a race already marked Finished.
        // Practice and Qualifying choices remain limited to unfinished races.
        var canonicalTrackName = await _trackService.ResolveTrackNameAsync(trackName);
        var races = await _raceRepository.GetCandidateRacesAsync(
            canonicalTrackName,
            includeFinished: sessionType == SessionType.Race);

        return races.Select(r => r.ToModel());
    }

    public async Task CreateRaceAsync(RaceFormModel model)
    {
        var season = await _seasonRepository.GetSeasonWithRacesAsync(model.SeasonId);

        if (season is null)
        {
            throw new InvalidOperationException(AppText.Get("err.seasonNotFound"));
        }

        SeasonRules.EnsureOpen(season);

        if (season.NumberOfRounds is not { } rounds)
        {
            throw new InvalidOperationException(
                "This season has no number of rounds configured yet. Set it on the Championship page before adding races.");
        }

        if (season.Races.Count >= rounds)
        {
            throw new InvalidOperationException(
                $"This season has all {rounds} rounds. Raise the number of rounds to add another race.");
        }

        var pointSetting = await _pointSettingRepository.GetByIdAsync(model.PointSettingId);

        if (pointSetting is null)
        {
            throw new InvalidOperationException(AppText.Get("err.pointSettingMustSelect"));
        }

        // The season owns the class system: a new race always uses it. A season without one (created
        // before this rule) adopts the first class setting chosen for one of its races.
        var classSettingId = season.ClassSettingId ?? model.ClassSettingId;
        var classSetting = await _classSettingRepository.GetByIdWithItemsAsync(classSettingId);

        if (classSetting is null || classSetting.Items.Count == 0)
        {
            throw new InvalidOperationException(AppText.Get("err.classSettingWithClass"));
        }

        if (season.ClassSettingId is null)
        {
            season.ClassSettingId = classSetting.ClassSettingId;
            await _seasonRepository.UpdateAsync(season);
        }

        await ValidateRaceTrackAsync(model.TrackName, model.TrackLayout);

        var race = new Race
        {
            RaceId = Guid.NewGuid(),
            RaceName = model.RaceName.Trim(),
            Country = model.Country?.Trim() ?? string.Empty,
            Status = RaceStatus.NotStarted,
            TrackName = NormalizeNullable(model.TrackName),
            TrackLayout = NormalizeNullable(model.TrackLayout),
            NumberOfLaps = model.NumberOfLaps,
            RaceDuration = model.RaceDuration,
            TimedRaceMinutes = RaceFormRules.NormalizeTimedRaceMinutes(model.TimedRaceMinutes),
            UseSafetyCar = model.UseSafetyCar,
            PracticeSessionMinutes = NormalizeSessionMinutes(model.PracticeSessionMinutes, min: 0),
            QualifyingSessionMinutes = NormalizeSessionMinutes(model.QualifyingSessionMinutes, min: 5),
            PointSettingId = pointSetting.SettingId,
            PointSetting = pointSetting,
            ClassSettingId = classSetting.ClassSettingId,
            ClassSetting = classSetting,
            Season = season,
            Sessions = new List<Session>(),
            EnteredTeams = new List<Team>()
        };

        await _raceRepository.AddAsync(race);
    }

    public async Task UpdateRaceAsync(RaceFormModel model)
    {
        var race = await _raceRepository.GetRaceWithClassSettingAsync(model.RaceId);

        if (race is null)
        {
            return;
        }

        SeasonRules.EnsureOpen(race.Season);

        // A preset race starts without a track, and its other settings can be changed before one is chosen.
        if (!string.IsNullOrWhiteSpace(race.TrackName) || !string.IsNullOrWhiteSpace(model.TrackName))
        {
            await ValidateRaceTrackAsync(model.TrackName, model.TrackLayout);
        }

        race.RaceName = model.RaceName.Trim();
        race.Country = model.Country?.Trim() ?? string.Empty;
        race.TrackName = NormalizeNullable(model.TrackName);
        race.TrackLayout = NormalizeNullable(model.TrackLayout);
        race.NumberOfLaps = model.NumberOfLaps;
        race.RaceDuration = model.RaceDuration;
        race.TimedRaceMinutes = RaceFormRules.NormalizeTimedRaceMinutes(model.TimedRaceMinutes);
        race.UseSafetyCar = model.UseSafetyCar;
        race.PracticeSessionMinutes = NormalizeSessionMinutes(model.PracticeSessionMinutes, min: 0);
        race.QualifyingSessionMinutes = NormalizeSessionMinutes(model.QualifyingSessionMinutes, min: 5);

        if (model.PointSettingId != Guid.Empty && race.PointSettingId != model.PointSettingId)
        {
            var pointSetting = await _pointSettingRepository.GetByIdAsync(model.PointSettingId);

            if (pointSetting is not null)
            {
                race.PointSettingId = pointSetting.SettingId;
                race.PointSetting = pointSetting;
            }
        }

        // A race that follows its season's class system cannot be moved off it; races from before the
        // season owned the class system (a different setting) can still be edited.
        var season = await _seasonRepository.GetByIdAsync(model.SeasonId);
        var followsSeason = season?.ClassSettingId is { } seasonClass && seasonClass == race.ClassSettingId;

        if (!followsSeason && model.ClassSettingId != Guid.Empty && race.ClassSettingId != model.ClassSettingId)
        {
            var classSetting = await _classSettingRepository.GetByIdWithItemsAsync(model.ClassSettingId);

            if (classSetting is not null)
            {
                race.ClassSettingId = classSetting.ClassSettingId;
                race.ClassSetting = classSetting;
            }
        }

        await _raceRepository.UpdateAsync(race);
    }

    public async Task DeleteRaceAsync(Guid raceId)
    {
        var race = await _raceRepository.GetRaceWithClassSettingAsync(raceId);

        if (race is not null)
        {
            SeasonRules.EnsureOpen(race.Season);
        }

        await _raceRepository.DeleteAsync(raceId);
    }

    public async Task<IEnumerable<SessionModel>> GetRaceSessionsAsync(Guid raceId)
    {
        var sessions = await _raceRepository.GetSessionsByRaceAsync(raceId);

        return sessions.Select(s => s.ToModel());
    }

    public async Task<int> GetEnteredCarCountAsync(Guid raceId)
    {
        var teams = await _raceRepository.GetEnteredTeamsWithDriversAsync(raceId);
        var excluded = await _raceRepository.GetExcludedDriverIdsAsync(raceId);
        var player = await _raceRepository.GetPlayerAsync(raceId);

        return teams
            .SelectMany(t => t.Drivers)
            .Count(d => d.IsActive && (d.IsHuman ? d.DriverId == player?.DriverId : d.TeammateOfId is null || d.TeammateOfId == player?.DriverId) && !excluded.Contains(d.DriverId));
    }

    public async Task<IEnumerable<TeamModel>> GetRaceTeamsAsync(Guid raceId)
    {
        var teams = await _raceRepository.GetEnteredTeamsAsync(raceId);

        return teams.Select(t => t.ToModel());
    }

    public async Task SaveRaceTeamsAsync(Guid raceId, IReadOnlyCollection<Guid> teamIds)
    {
        var race = await _raceRepository.GetRaceWithClassSettingAsync(raceId);

        if (race is not null)
        {
            SeasonRules.EnsureOpen(race.Season);
        }

        await _raceRepository.UpdateRaceTeamsAsync(raceId, teamIds);
    }

    public Task<IReadOnlySet<Guid>> GetExcludedDriverIdsAsync(Guid raceId)
        => _raceRepository.GetExcludedDriverIdsAsync(raceId);

    public async Task SaveRaceEntryAsync(Guid raceId, IReadOnlyCollection<Guid> teamIds, IReadOnlyCollection<Guid> excludedDriverIds)
    {
        var race = await _raceRepository.GetRaceWithClassSettingAsync(raceId);

        if (race is not null)
        {
            SeasonRules.EnsureOpen(race.Season);
        }

        await _raceRepository.UpdateRaceTeamsAsync(raceId, teamIds, excludedDriverIds);
    }

    private async Task ValidateRaceTrackAsync(string? trackName, string? trackLayout)
    {
        if (string.IsNullOrWhiteSpace(trackName))
        {
            throw new InvalidOperationException(AppText.Get("raceEdit.trackRequired"));
        }

        var layouts = (await _trackService.GetTrackLayoutsAsync(trackName.Trim())).ToList();
        if (layouts.Count == 0)
        {
            // Single-layout tracks use AC's default layout, represented by an empty value.
            return;
        }

        if (string.IsNullOrWhiteSpace(trackLayout))
        {
            if (layouts.Any(string.IsNullOrWhiteSpace))
            {
                // Tracks with extra layouts can still expose their root/default layout. It is
                // selected as a blank CONFIG_TRACK value, just like a single-layout track.
                return;
            }

            throw new InvalidOperationException(AppText.Get("raceEdit.layoutRequired"));
        }

        if (!layouts.Contains(trackLayout.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(AppText.Get("err.layoutInvalid"));
        }
    }

    private static string? NormalizeNullable(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static int NormalizeSessionMinutes(int? minutes, int min)
    {
        return Math.Clamp(minutes ?? 20, min, 90);
    }
}
