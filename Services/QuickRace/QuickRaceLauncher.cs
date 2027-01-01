using MulticlassRace.Builders;
using MulticlassRace.Models;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Drivers;
using MulticlassRace.Services.Races;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.QuickRace;

/// <summary>
/// Starts a quick race: builds race.ini and the session file from the saved quick race grid and hands
/// them to Assetto Corsa, the same way a championship race session is started.
/// </summary>
public class QuickRaceLauncher : IQuickRaceLauncher
{
    private readonly IQuickRaceService _quickRaceService;
    private readonly IQuickRaceRepository _repository;
    private readonly IDriverService _driverService;
    private readonly IAssettoCorsaContentService _contentService;
    private readonly ITrackService _trackService;
    private readonly IGameSessionLauncher _gameSessionLauncher;
    private readonly SessionLaunchTracker _launchTracker;
    private readonly AssettoCorsaPathResolver _pathResolver;
    private readonly IAssettoCorsaGameConfigService? _configService;
    private readonly ISteamStatusService? _steamStatus;

    public QuickRaceLauncher(
        IQuickRaceService quickRaceService,
        IQuickRaceRepository repository,
        IDriverService driverService,
        IAssettoCorsaContentService contentService,
        ITrackService trackService,
        IGameSessionLauncher gameSessionLauncher,
        SessionLaunchTracker launchTracker,
        AssettoCorsaPathResolver pathResolver,
        IAssettoCorsaGameConfigService? configService = null,
        ISteamStatusService? steamStatus = null)
    {
        _quickRaceService = quickRaceService;
        _repository = repository;
        _driverService = driverService;
        _contentService = contentService;
        _trackService = trackService;
        _gameSessionLauncher = gameSessionLauncher;
        _launchTracker = launchTracker;
        _pathResolver = pathResolver;
        _configService = configService;
        _steamStatus = steamStatus;
    }

    public async Task LaunchAsync(SessionType sessionType = SessionType.Race, bool withoutSafetyCar = false, bool cutGrid = false)
    {
        var setup = await _quickRaceService.GetSetupAsync();
        var settings = setup.Settings;

        var humanDriver = await _driverService.GetPlayerAsync();
        var human = QuickRaceGrid.ResolveHuman(settings, humanDriver, await _contentService.GetCarOptionsAsync());

        if (_steamStatus is { } steam && !steam.IsRunning())
        {
            throw new InvalidOperationException(AppText.Get("err.steam"));
        }

        var layouts = string.IsNullOrWhiteSpace(settings.TrackName)
            ? new List<TrackLayoutOptionModel>()
            : (await _trackService.GetTrackLayoutOptionsAsync(settings.TrackName)).ToList();

        var problem = QuickRaceGrid.ValidateSettings(settings, layouts) ?? QuickRaceGrid.ValidateGrid(setup, human);

        if (problem is not null)
        {
            throw new InvalidOperationException(problem);
        }

        var gamePath = (await _pathResolver.GetAsync()).Path;

        if (string.IsNullOrWhiteSpace(gamePath))
        {
            throw new InvalidOperationException(AppText.Get("err.gameFolder"));
        }

        var trackName = settings.TrackName!;
        var layout = string.IsNullOrWhiteSpace(settings.TrackLayout) ? null : settings.TrackLayout;

        var hasAiSpline = RaceSessionLauncher.HasTrackAiSpline(gamePath, trackName, layout);
        var rollingStartLapCompensation = sessionType == SessionType.Race && hasAiSpline;

        var safetyCar = sessionType == SessionType.Race && rollingStartLapCompensation && settings.UseSafetyCar && !withoutSafetyCar
            ? RaceSessionLauncher.ResolveSafetyCar(gamePath, (await (_configService?.GetAsync() ?? Task.FromResult<AssettoCorsaGameConfigModel?>(null)))?.SafetyCar?.Trim())
            : null;

        var pitCount = await _trackService.GetPitCountAsync(trackName, layout);
        var carCount = QuickRaceGrid.Flatten(setup).Count;

        if (PitCapacity.IsExceeded(carCount, pitCount))
        {
            // Qualifying leaves room for the safety car as well, so the race has the same cars.
            var keepsSafetyCarPit = sessionType == SessionType.Race
                ? safetyCar is not null
                : settings.UseSafetyCar && hasAiSpline;
            var capacity = PitCapacity.StartCount(pitCount!.Value, keepsSafetyCarPit);

            if (!cutGrid)
            {
                throw new PitCapacityException(carCount, pitCount.Value, capacity);
            }

            // Only in this copy: the saved grid keeps all its cars.
            QuickRaceGrid.Cut(setup, capacity);
        }

        var (launchCars, playerStartPosition) = QuickRaceGrid.BuildLaunchCars(setup, human);

        // The safety car needs a pit of its own: Assetto Corsa loads no more cars than the track has pits.
        SafetyCarPitCapacityException.ThrowIfSafetyCarDoesNotFit(launchCars.Count, pitCount, safetyCar is not null);

        var executable = Platform.GameFiles.Combine(gamePath, "acs.exe");

        if (!File.Exists(executable))
        {
            executable = Platform.GameFiles.Combine(gamePath, "AssettoCorsa.exe");
        }

        if (!File.Exists(executable))
        {
            throw new InvalidOperationException(
                $"Assetto Corsa executable not found in the configured game path: {gamePath}");
        }

        // Plain in-memory objects: the builders read a race and its drivers, and nothing here is saved.
        var race = new Race
        {
            RaceName = "Quick Race",
            Status = RaceStatus.NotStarted,
            Season = null!,
            PointSetting = null!,
            Sessions = new List<Session>(),
            EnteredTeams = new List<Team>(),
            TrackName = trackName,
            TrackLayout = layout,
            NumberOfLaps = settings.NumberOfLaps,
            TimedRaceMinutes = RaceFormRules.NormalizeTimedRaceMinutes(settings.TimedRaceMinutes),
            QualifyingSessionMinutes = RaceFormRules.ClampQualifyingMinutes(settings.QualifyingMinutes),
            UseSafetyCar = settings.UseSafetyCar
        };

        var humanAsDriver = new Driver
        {
            DriverName = human.DriverName,
            CarDisplayName = human.CarDisplayName,
            Car = human.Car,
            Skin = human.Skin,
            Nationality = humanDriver?.Nationality,
            DriverStrength = humanDriver?.DriverStrength,
            DriverStrengthMax = humanDriver?.DriverStrengthMax,
            DriverAgression = humanDriver?.DriverAgression,
            DriverAgressionMax = humanDriver?.DriverAgressionMax,
            IsHuman = true
        };

        var entriesByIndex = QuickRaceGrid.Flatten(setup).Where(c => !c.Entry.IsHuman).Select(c => c.Entry).ToList();

        var opponents = entriesByIndex
            .Select(e =>
            {
                // An opponent without a level or aggression of its own takes the quick race range.
                var strength = e.StrengthRange ?? settings.DifficultyRange;
                var aggression = e.AggressionRange ?? settings.AggressionRange;

                return new Driver
                {
                    DriverName = e.DriverName.Trim(),
                    CarDisplayName = e.CarDisplayName,
                    Car = e.Car.Trim(),
                    Skin = e.Skin,
                    Nationality = e.Nationality,
                    DriverStrength = strength.Min,
                    DriverStrengthMax = strength.StoredMax,
                    DriverAgression = aggression.Min,
                    DriverAgressionMax = aggression.StoredMax
                };
            })
            .ToList();

        var raceIni = new RaceIniBuilder().Build(
            race,
            sessionType,
            humanAsDriver,
            opponents,
            settings.Weather,
            settings.SunAngle,
            playerStartPosition,
            settings.Penalties,
            rollingStartLapCompensation,
            (car, skin) => RaceSessionLauncher.ResolveSkin(gamePath, car, skin),
            safetyCar,
            quickRace: true);

        var classes = setup.ActiveClasses
            .Where(c => c.Entries.Count > 0)
            .Select(c => (c.Name, c.Color))
            .ToList();

        var manifest = SessionManifestBuilder.BuildQuickRace(classes, launchCars, sessionType);

        // Remembered before the game starts: the result can only be read against this grid.
        await _repository.SaveLaunchJsonAsync(QuickRaceJson.Serialize(new QuickRaceLaunchSnapshot
        {
            LaunchedUtc = DateTime.UtcNow,
            SessionType = sessionType,
            TrackName = trackName,
            TrackLayout = layout,
            Cars = launchCars.ToList()
        }));

        await _gameSessionLauncher.LaunchAsync(gamePath, executable, raceIni, manifest);

        _launchTracker.Record(new SessionLaunch(
            Guid.Empty,
            sessionType,
            sessionType == SessionType.Qualifying ? "Quick Race Qualifying" : "Quick Race",
            string.Empty,
            string.Empty,
            trackName,
            DateTimeOffset.UtcNow,
            IsQuickRace: true,
            TrackLayout: layout));
    }
}
