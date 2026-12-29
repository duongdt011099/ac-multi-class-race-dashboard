using MulticlassRace.Mapping;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Championships;

public class ChampionshipService : IChampionshipService
{
    private readonly IChampionshipRepository _championshipRepository;
    private readonly IClassSettingRepository _classSettingRepository;
    private readonly IPointSettingRepository _pointSettingRepository;
    private readonly ITeamRepository _teamRepository;
    private readonly IChampionshipTeamService _championshipTeams;

    public ChampionshipService(
        IChampionshipRepository championshipRepository,
        IClassSettingRepository classSettingRepository,
        IPointSettingRepository pointSettingRepository,
        ITeamRepository teamRepository,
        IChampionshipTeamService championshipTeams)
    {
        _championshipRepository = championshipRepository;
        _classSettingRepository = classSettingRepository;
        _pointSettingRepository = pointSettingRepository;
        _teamRepository = teamRepository;
        _championshipTeams = championshipTeams;
    }

    public async Task<IEnumerable<ChampionshipModel>> GetActiveChampionshipsAsync()
    {
        var championships = await _championshipRepository.GetActiveChampionshipsAsync();

        return championships.Select(c => c.ToModel());
    }

    public async Task<ChampionshipFormModel?> GetChampionshipByIdAsync(Guid championshipId)
    {
        var championship = await _championshipRepository.GetByIdAsync(championshipId);

        return championship?.ToFormModel();
    }

    public async Task CreateChampionshipAsync(ChampionshipFormModel model)
    {
        var championship = new Championship
        {
            ChampionshipId = Guid.NewGuid(),
            ChampionshipName = model.ChampionshipName.Trim(),
            IsActive = model.IsActive
        };

        await AddAsync(championship, classSetting: null);
    }

    // The championship races with the teams as they are now. The copies are saved together with the championship, so a failure leaves nothing half made.
    private async Task AddAsync(Championship championship, ClassSetting? classSetting)
    {
        await _teamRepository.StageCopiesAsync(championship.ChampionshipId, classSetting);
        await _championshipRepository.AddAsync(championship);
        await _championshipTeams.SeparateLogosAsync();
    }

    public async Task<CreatedChampionship> CreateFromPresetAsync(ChampionshipPresetFormModel model)
    {
        var preset = ChampionshipPresets.Find(model.PresetKey)
            ?? throw new ArgumentException($"Unknown championship preset '{model.PresetKey}'.", nameof(model));

        var pointSetting = await _pointSettingRepository.GetByIdAsync(model.PointSettingId)
            ?? throw new InvalidOperationException(AppText.Get("err.pointSettingMustSelect"));

        var classSetting = await GetPresetClassSettingAsync(preset, model.ClassSettingId);

        var championship = new Championship
        {
            ChampionshipId = Guid.NewGuid(),
            ChampionshipName = model.ChampionshipName.Trim()
        };

        var season = new Season
        {
            SeasonId = Guid.NewGuid(),
            SeasonName = model.SeasonName.Trim(),
            Championship = championship,
            ClassSettingId = classSetting.ClassSettingId,
            ClassSetting = classSetting,
            NumberOfRounds = preset.Rounds.Count
        };
        championship.Seasons.Add(season);

        foreach (var (round, index) in preset.Rounds.Select((round, index) => (round, index)))
        {
            season.Races.Add(new Race
            {
                RaceId = Guid.NewGuid(),
                RaceName = round.Name,
                Country = round.Country,
                Venue = round.Circuit,
                RoundNumber = index + 1,
                Status = RaceStatus.NotStarted,
                TimedRaceMinutes = round.Minutes,
                RaceDuration = round.Minutes * 60,
                PracticeSessionMinutes = 20,
                QualifyingSessionMinutes = 20,
                PointSettingId = pointSetting.SettingId,
                PointSetting = pointSetting,
                ClassSettingId = classSetting.ClassSettingId,
                ClassSetting = classSetting,
                Season = season,
                Sessions = new List<Session>(),
                EnteredTeams = new List<Team>()
            });
        }

        await AddAsync(championship, classSetting);

        return new CreatedChampionship(championship.ChampionshipId, season.SeasonId, season.Races.Count);
    }

    private async Task<ClassSetting> GetPresetClassSettingAsync(ChampionshipPreset preset, Guid? classSettingId)
    {
        if (classSettingId is { } id)
        {
            var chosen = await _classSettingRepository.GetByIdWithItemsAsync(id);

            return chosen is { Items.Count: > 0 }
                ? chosen
                : throw new InvalidOperationException(AppText.Get("err.classSettingWithClass"));
        }

        var existing = (await _classSettingRepository.GetAllOrderedAsync()).ToList();

        return new ClassSetting
        {
            ClassSettingId = Guid.NewGuid(),
            ClassSettingName = preset.FreeClassSettingName(existing.Select(s => s.ClassSettingName)),
            IsDefault = !existing.Any(s => s.IsDefault),
            Items = preset.Classes.Select((item, index) => new ClassSettingItem
            {
                ClassSettingItemId = Guid.NewGuid(),
                Name = item.Name,
                Order = index + 1,
                Color = item.Color
            }).ToList()
        };
    }

    public async Task UpdateChampionshipAsync(ChampionshipFormModel model)
    {
        var championship = await _championshipRepository.GetByIdAsync(model.ChampionshipId);

        if (championship is null)
        {
            return;
        }

        championship.ChampionshipName = model.ChampionshipName.Trim();
        championship.IsActive = model.IsActive;

        await _championshipRepository.UpdateAsync(championship);
    }

    public async Task DeleteChampionshipAsync(Guid championshipId)
    {
        await _championshipRepository.DeleteAsync(championshipId);
    }
}