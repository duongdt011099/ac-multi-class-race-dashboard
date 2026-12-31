using System.Text.Json;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Championships;
using MulticlassRace.Services.QuickRace;
using MulticlassRace.Services.Races.ImportModels;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

public class CareerService : ICareerService
{
    /// <summary>The page and the import worker both load, change and save the whole document: one at a time.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static readonly JsonSerializerOptions CaseInsensitiveJson = new() { PropertyNameCaseInsensitive = true };

    private readonly ICareerRepository _repository;
    private readonly IQuickRaceRepository _quickRaceRepository;
    private readonly IAssettoCorsaContentService _contentService;
    private readonly ITrackService _trackService;
    private readonly CareerChangeNotifier _notifier;
    private readonly SeasonCompletionNotifier _completionNotifier;

    public CareerService(
        ICareerRepository repository,
        IQuickRaceRepository quickRaceRepository,
        IAssettoCorsaContentService contentService,
        ITrackService trackService,
        CareerChangeNotifier notifier,
        SeasonCompletionNotifier completionNotifier)
    {
        _repository = repository;
        _quickRaceRepository = quickRaceRepository;
        _contentService = contentService;
        _trackService = trackService;
        _notifier = notifier;
        _completionNotifier = completionNotifier;
    }

    public async Task<IReadOnlyList<CareerState>> GetAllAsync()
        => (await _repository.GetAllAsync()).Select(Read).OfType<CareerState>().ToList();

    public async Task<CareerState?> GetAsync(Guid careerId)
        => await _repository.GetAsync(careerId) is { } career ? Read(career) : null;

    private static CareerState? Read(Models.Career career)
    {
        var state = QuickRaceJson.TryDeserialize<CareerState>(career.StateJson);

        if (state is null)
        {
            return null;
        }

        state.Id = career.CareerId;

        // Teams could go into debt before; those debts are forgiven.
        state.Money = Math.Max(0, state.Money);
        state.Settings.CarryOver();

        // Teams that lost a driver before replacements existed get one now.
        CareerEngine.FillSeats(state);
        CareerEngine.UpgradeCrews(state);
        CareerEngine.UpgradeSkins(state);
        CareerEngine.UpgradeWeather(state, new Random(career.CareerId.GetHashCode()));
        CareerEngine.PayTeamPrizes(state);

        // Older careers get a look by chance; the same one every time until the player saves another.
        state.Look ??= CareerLooks.Random(new Random(career.CareerId.GetHashCode()));

        return state;
    }

    public async Task<CareerState> CreateAsync(CareerFormModel form)
    {
        var state = CareerEngine.Create(form, Random.Shared);
        state.Id = Guid.NewGuid();
        await FillContentAsync(state);
        CareerEngine.PrepareRoster(state);

        if (string.IsNullOrEmpty(form.TeamCar))
        {
            state.TeamModel = CareerEngine.DefaultModel(state);
        }
        else
        {
            CareerEngine.SetTeamCar(state, form.TeamCar, form.TeamCarName ?? form.TeamCar);
        }

        await Gate.WaitAsync();

        try
        {
            await SaveAsync(state);
        }
        finally
        {
            Gate.Release();
        }

        return state;
    }

    public async Task<CareerState> UpdateAsync(Guid careerId, Action<CareerState> change)
    {
        CareerState state;
        List<SeasonCompletion> completions;

        await Gate.WaitAsync();

        try
        {
            state = await GetAsync(careerId) ?? throw new InvalidOperationException(AppText.Get("career.err.noCareer"));
            var before = CareerTrophies.Remember(state);
            change(state);
            await SaveAsync(state, CareerTrophies.Earned(state, before));
            completions = CareerTrophies.NewRecords(state, before).Select(r => CareerTrophies.Completion(state, r)).ToList();
        }
        finally
        {
            Gate.Release();
        }

        // Several championships can end with the same race.
        completions.ForEach(_completionNotifier.NotifyCompleted);

        return state;
    }

    public async Task DeleteAsync(Guid careerId)
    {
        await Gate.WaitAsync();

        try
        {
            await _repository.DeleteAsync(careerId);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<CareerState> MatchContentAsync(Guid careerId)
    {
        var found = await GetAsync(careerId) ?? throw new InvalidOperationException(AppText.Get("career.err.noCareer"));
        await FillContentAsync(found);

        return await UpdateAsync(careerId, state =>
        {
            foreach (var (model, car) in found.Cars)
            {
                state.Cars.TryAdd(model, car);
            }

            foreach (var (circuit, track) in found.Tracks)
            {
                state.Tracks.TryAdd(circuit, track);
            }
        });
    }

    public async Task<IReadOnlyDictionary<string, string>> FindInstalledCarsAsync()
    {
        var cars = await _contentService.GetCarOptionsAsync();
        var found = new Dictionary<string, string>();

        foreach (var model in CareerCatalog.Models)
        {
            if (CareerContentMatcher.FindCar(model, cars) is { } car)
            {
                found[model.Key] = car;
            }
        }

        return found;
    }

    private async Task FillContentAsync(CareerState state)
    {
        var tracks = await _trackService.GetTrackOptionsAsync();

        foreach (var (model, car) in await FindInstalledCarsAsync())
        {
            state.Cars.TryAdd(model, car);
        }

        foreach (var circuit in CareerCatalog.Circuits.Keys.Where(c => !state.Tracks.ContainsKey(c)))
        {
            if (CareerContentMatcher.FindTrack(circuit, tracks) is { } track)
            {
                state.Tracks[circuit] = new CareerTrack
                {
                    TrackName = track,
                    Layout = CareerContentMatcher.FindLayout(await _trackService.GetTrackLayoutOptionsAsync(track))
                };
            }
        }
    }

    private Task SaveAsync(CareerState state, IReadOnlyCollection<Achievement>? trophies = null)
        => _repository.SaveStateJsonAsync(state.Id, QuickRaceJson.Serialize(state), trophies);

    /// <summary>The career that started a session last: only one game runs at a time, so a new result is from there.</summary>
    private async Task<CareerState?> FindLastLaunchedAsync()
        => (await GetAllAsync()).Where(c => c.Launch is not null).MaxBy(c => c.Launch!.Snapshot.LaunchedUtc);

    public async Task<bool> OwnsResultAsync()
    {
        if ((await FindLastLaunchedAsync())?.Launch is not { } launch)
        {
            return false;
        }

        var quickRace = QuickRaceJson.TryDeserialize<QuickRaceLaunchSnapshot>((await _quickRaceRepository.GetSetupAsync())?.LastLaunchJson);

        return quickRace is null || launch.Snapshot.LaunchedUtc > quickRace.LaunchedUtc;
    }

    public async Task<int> ImportResultAsync(string fullPath, SessionType sessionType)
    {
        var fileName = Path.GetFileName(fullPath);

        // Practice and qualifying are both a list of best laps.
        List<SessionResultEntry>? laps = null;
        CmSessionFile? race = null;

        try
        {
            await using var stream = File.OpenRead(fullPath);

            if (sessionType != SessionType.Race)
            {
                laps = await JsonSerializer.DeserializeAsync<List<SessionResultEntry>>(stream, CaseInsensitiveJson);
            }
            else
            {
                race = await JsonSerializer.DeserializeAsync<CmSessionFile>(stream, CaseInsensitiveJson);
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(AppText.Get("err.result.invalidRace", fileName), ex);
        }

        var count = 0;
        var career = await FindLastLaunchedAsync() ?? throw new InvalidOperationException(AppText.Get("career.err.noCareer"));

        await UpdateAsync(career.Id, state =>
        {
            var launch = state.Launch;
            var ev = state.Events.FirstOrDefault(e => e.Id == launch?.EventId);

            // A second file of the same launch (the race was restarted) must not count twice.
            if (launch is null || launch.Completed || ev is not { Status: CareerEventStatus.Pending } || launch.Snapshot.SessionType != sessionType)
            {
                throw new InvalidOperationException(AppText.Get("career.err.resultUnexpected"));
            }

            if (sessionType != SessionType.Race)
            {
                if (laps is not { Count: > 0 })
                {
                    throw new InvalidOperationException(AppText.Get("err.result.noLaps"));
                }

                var timed = QuickRaceService.BuildQualifyingRows(laps, launch.Snapshot);
                var classified = ToCareerRows(timed, launch, state.TeamName);

                if (sessionType == SessionType.Practice)
                {
                    ev.PracticeResults = classified;
                    ev.PracticeDone = true;
                }
                else
                {
                    ev.Qualifying = timed.Select(r => r.DriverName).ToList();
                    ev.QualifyingResults = classified;
                }

                launch.Completed = true;
                count = timed.Count;
                return;
            }

            var session = race?.Sessions.FirstOrDefault(s => s is { Type: 3 })
                ?? throw new InvalidOperationException(AppText.Get("err.result.noRace"));

            var rows = ToCareerRows(QuickRaceService.BuildRows(race!, session, launch.Snapshot), launch, state.TeamName);

            if (!rows.Any(r => r.IsPlayer))
            {
                throw new InvalidOperationException(AppText.Get("err.result.noDrivers"));
            }

            CareerEngine.FinishEvent(state, ev, rows, simulated: false, Random.Shared,
                race!.Incidents is { } i ? new CareerIncidents(i.Contacts, i.Walls, i.Cuts) : null);
            count = rows.Count;
        });

        _notifier.NotifyImported(sessionType);

        return count;
    }

    private static List<CareerResultRow> ToCareerRows(List<QuickRaceResultRow> rows, CareerLaunch launch, string teamName)
    {
        // The class of each car as launched: the file only knows the name the series gives it.
        var classes = launch.Snapshot.Cars.ToDictionary(c => c.DriverName, c => c.ClassColor, StringComparer.OrdinalIgnoreCase);
        var byColor = Enum.GetValues<CareerClass>().ToDictionary(CareerCatalog.ClassColor);

        return rows
            .Where(r => classes.ContainsKey(r.DriverName))
            .Select(r => new CareerResultRow
            {
                Driver = r.DriverName,
                Crew = launch.Crews.GetValueOrDefault(r.DriverName) ?? new(),
                Team = r.TeamName ?? string.Empty,
                Class = byColor[classes[r.DriverName]],
                Position = r.Position,
                ClassPosition = r.ClassPosition,
                Laps = r.LapCount,
                BestLapMs = r.BestLapTimeMs,
                PenaltySeconds = r.PenaltySeconds,
                Disqualified = r.Disqualified,
                IsPlayer = r.IsHuman,
                IsTeam = string.Equals(r.TeamName, teamName, StringComparison.OrdinalIgnoreCase)
            })
            .ToList();
    }
}
