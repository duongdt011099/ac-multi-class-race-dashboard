using MulticlassRace.Builders;
using MulticlassRace.Models;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Races;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>
/// Starts a career session the way a quick race is started, with the career's own grid. Its result file is a
/// quick race file to the Lua app; <see cref="ICareerService.OwnsResultAsync"/> tells the two apart.
/// </summary>
public class CareerLauncher : ICareerLauncher
{
    /// <summary>A field that fits nearly every track, for one that does not say how many pits it has.</summary>
    private const int UnknownPits = 24;

    private readonly ICareerService _careerService;
    private readonly IAssettoCorsaContentService _contentService;
    private readonly ITrackService _trackService;
    private readonly IGameSessionLauncher _gameSessionLauncher;
    private readonly SessionLaunchTracker _launchTracker;
    private readonly AssettoCorsaPathResolver _pathResolver;
    private readonly IAssettoCorsaGameConfigService _configService;
    private readonly ISteamStatusService _steamStatus;
    private readonly IWebHostEnvironment _environment;

    public CareerLauncher(
        ICareerService careerService,
        IAssettoCorsaContentService contentService,
        ITrackService trackService,
        IGameSessionLauncher gameSessionLauncher,
        SessionLaunchTracker launchTracker,
        AssettoCorsaPathResolver pathResolver,
        IAssettoCorsaGameConfigService configService,
        ISteamStatusService steamStatus,
        IWebHostEnvironment environment)
    {
        _careerService = careerService;
        _contentService = contentService;
        _trackService = trackService;
        _gameSessionLauncher = gameSessionLauncher;
        _launchTracker = launchTracker;
        _pathResolver = pathResolver;
        _configService = configService;
        _steamStatus = steamStatus;
        _environment = environment;
    }

    public async Task LaunchAsync(Guid careerId, SessionType sessionType, bool cutGrid = false)
    {
        var state = await _careerService.GetAsync(careerId) ?? throw Problem("career.err.noCareer");

        if (!state.IsRaceWeek || state.NextSession is not { } today)
        {
            throw Problem("career.err.notRaceWeek");
        }

        if (today.Type != sessionType)
        {
            throw Problem("career.err.notToday");
        }

        var ev = today.Event;

        if (!state.Garage[0].CanRace)
        {
            throw Problem("career.err.broken");
        }

        if (!state.Tracks.TryGetValue(ev.Circuit, out var track) || string.IsNullOrWhiteSpace(track.TrackName))
        {
            throw new InvalidOperationException(AppText.Get("career.err.noTrack", ev.Circuit));
        }

        if (!_steamStatus.IsRunning())
        {
            throw Problem("err.steam");
        }

        var gamePath = (await _pathResolver.GetAsync()).Path;

        if (string.IsNullOrWhiteSpace(gamePath))
        {
            throw Problem("err.gameFolder");
        }

        var executable = new[] { "acs.exe", "AssettoCorsa.exe" }.Select(f => Platform.GameFiles.Combine(gamePath, f)).FirstOrDefault(File.Exists)
            ?? throw Problem("err.gameFolder");

        var layout = string.IsNullOrWhiteSpace(track.Layout) ? null : track.Layout;
        var isRace = sessionType == SessionType.Race;
        var rollingStart = isRace && RaceSessionLauncher.HasTrackAiSpline(gamePath, track.TrackName, layout);
        var pitCount = await _trackService.GetPitCountAsync(track.TrackName, layout);
        var pits = pitCount ?? UnknownPits;

        var capacity = Capacity(state, pits);
        var safetyCar = rollingStart && state.Settings.SafetyCar && pits > 1
            ? RaceSessionLauncher.ResolveSafetyCar(gamePath, (await _configService.GetAsync())?.SafetyCar?.Trim())
            : null;

        var grid = CareerEngine.BuildGrid(state, ev, capacity);
        var carIds = CarIds(state, grid);

        if (!carIds.ContainsKey(state.TeamModel))
        {
            throw new InvalidOperationException(AppText.Get("career.err.noCar", CareerEngine.CarName(state, state.TeamModel)));
        }

        // A class with no installed car at all is left out of the race.
        grid = grid.Where(c => InstalledCar(state, c, carIds) is not null).ToList();

        if (!cutGrid)
        {
            var field = CareerEngine.BuildGrid(state, ev, state.Settings.GridLimit);
            var fieldCarIds = CarIds(state, field);
            var entered = field.Count(c => InstalledCar(state, c, fieldCarIds) is not null);

            if (pitCount is > 0 && entered > capacity)
            {
                throw new PitCapacityException(entered, pits, grid.Count);
            }
        }

        var skins = await AssignSkinsAsync(state, grid, carIds);
        var handicaps = new Dictionary<Driver, (int Ballast, int Restrictor)>(ReferenceEqualityComparer.Instance);
        var drivers = new List<(CareerGridCar Car, Driver Driver)>();

        foreach (var car in grid)
        {
            var driver = new Driver
            {
                DriverName = car.Driver,
                CarDisplayName = LiveryOf(state, car) is { Car: not null } livery ? livery.CarName ?? livery.Car : CareerEngine.CarName(state, car.Model),
                Car = InstalledCar(state, car, carIds)!,
                Skin = skins[car],
                Nationality = car.Nationality,
                DriverStrength = CareerRules.AiLevel(car.Rating, state.Settings.AiLevel),
                DriverAgression = state.Settings.AiAggression,
                IsHuman = car.IsPlayer
            };

            handicaps[driver] = car.IsPlayer
                ? CareerRules.Handicap(state.Garage[0])
                : (0, CareerRules.BaseRestrictor);
            drivers.Add((car, driver));
        }

        var human = drivers.First(d => d.Car.IsPlayer);
        var opponents = drivers.Where(d => !d.Car.IsPlayer).ToList();

        var raceMinutes = CareerRules.RaceMinutes(ev.RealMinutes, state.Settings.LengthPercent);

        // Plain in-memory objects: the builder reads a race and its drivers, and nothing here is saved.
        var race = new Race
        {
            RaceName = ev.Name,
            Status = RaceStatus.NotStarted,
            Season = null!,
            PointSetting = null!,
            Sessions = new List<Session>(),
            EnteredTeams = new List<Team>(),
            TrackName = track.TrackName,
            TrackLayout = layout,
            TimedRaceMinutes = raceMinutes,
            PracticeSessionMinutes = RaceFormRules.ClampPracticeMinutes(state.Settings.PracticeMinutes),
            QualifyingSessionMinutes = RaceFormRules.ClampQualifyingMinutes(state.Settings.QualifyingMinutes),
            UseSafetyCar = safetyCar is not null
        };

        var raceIni = new RaceIniBuilder().Build(
            race,
            sessionType,
            human.Driver,
            opponents.Select(o => o.Driver).ToList(),
            ev.Weather,
            ev.SunAngle,
            playerStartPosition: drivers.IndexOf(human) + 1,
            rollingStartLapCompensation: rollingStart,
            resolveSkin: (car, skin) => RaceSessionLauncher.ResolveSkin(gamePath, car, skin),
            safetyCar: safetyCar,
            quickRace: true,
            handicap: driver => handicaps.GetValueOrDefault(driver),
            date: today.Date,
            temperature: CareerClimate.Temperature(ev.Circuit, today.Date, ev.Weather, ev.SunAngle));

        var launchCars = opponents.Prepend(human)
            .Select((entry, index) => new QuickRaceLaunchCar
            {
                Index = index,
                DriverName = entry.Car.Driver,
                Car = entry.Driver.Car,
                Skin = entry.Driver.Skin,
                CarDisplayName = entry.Driver.CarDisplayName,
                TeamName = entry.Car.Team,
                ClassName = CareerCatalog.ClassName(entry.Car.Class, ev.Series),
                ClassColor = CareerCatalog.ClassColor(entry.Car.Class),
                IsHuman = entry.Car.IsPlayer
            })
            .ToList();

        var classes = grid.Select(c => c.Class).Distinct().OrderByDescending(c => c)
            .Select(c => (CareerCatalog.ClassName(c, ev.Series), CareerCatalog.ClassColor(c)))
            .ToList();

        var manifest = SessionManifestBuilder.BuildQuickRace(classes, launchCars, sessionType, new SessionCrews(
            opponents.Prepend(human)
                .Select((entry, index) => (index, entry.Car.Crew))
                .Where(c => c.Crew.Count > 1)
                .ToDictionary(c => c.index, c => (IReadOnlyList<SessionDriver>)c.Crew
                    .Select(name => new SessionDriver(name, Platform.PlatformContext.GamePaths.ShareWithGame(CareerPhotos.DiskPath(_environment.WebRootPath, name)),
                        CareerRules.AiLevel(name == state.DriverName ? state.Rating : CareerEngine.RatingOf(state, name), state.Settings.AiLevel),
                        Countries.GetNationCode(name == state.DriverName ? state.Nationality : CareerEngine.FindDriver(state, name)?.Nationality)))
                    .ToList()),
            CareerRules.MaxStintMinutes(raceMinutes)));

        // Remembered before the game starts: the result can only be read against this grid.
        await _careerService.UpdateAsync(careerId, s => s.Launch = new CareerLaunch
        {
            EventId = ev.Id,
            Crews = grid.ToDictionary(c => c.Driver, c => c.Crew.ToList()),
            Snapshot = new QuickRaceLaunchSnapshot
            {
                LaunchedUtc = DateTime.UtcNow,
                SessionType = sessionType,
                TrackName = track.TrackName,
                TrackLayout = layout,
                Cars = launchCars
            }
        });

        await _gameSessionLauncher.LaunchAsync(gamePath, executable, raceIni, manifest);

        _launchTracker.Record(new SessionLaunch(
            Guid.Empty, sessionType, ev.Name, state.Year.ToString(), state.TeamName, track.TrackName, DateTimeOffset.UtcNow, IsQuickRace: true,
            TrackLayout: layout, IsCareer: true));
    }

    /// <summary>
    /// The cars a track with this many pits has room for. One pit is kept for the safety car in every session, so
    /// qualifying and the race have the same field.
    /// </summary>
    internal static int Capacity(CareerState state, int pits)
        => Math.Min(state.Settings.GridLimit, PitCapacity.StartCount(pits, state.Settings.SafetyCar));

    private static InvalidOperationException Problem(string key) => new(AppText.Get(key));

    /// <summary>
    /// The installed car of each model on the grid. A model that is not installed borrows a car of its class, taken
    /// in turn so the field stays varied; a class without any installed car is not in the result.
    /// </summary>
    internal static Dictionary<string, string> CarIds(CareerState state, IReadOnlyList<CareerGridCar> grid)
    {
        var result = new Dictionary<string, string>();

        foreach (var cls in grid.GroupBy(c => c.Class))
        {
            var installed = CareerCatalog.Models
                .Where(m => m.Class == cls.Key)
                .Select(m => state.Cars.GetValueOrDefault(m.Key))
                .OfType<string>()
                .Distinct()
                .ToList();
            var borrowed = 0;

            foreach (var model in cls.Select(c => c.Model).Distinct())
            {
                if (state.Cars.TryGetValue(model, out var car))
                {
                    result[model] = car;
                }
                else if (installed.Count > 0)
                {
                    result[model] = installed[borrowed++ % installed.Count];
                }
            }
        }

        return result;
    }

    private static CareerLivery? LiveryOf(CareerState state, CareerGridCar car)
        => car.LiveryKey is { } key ? state.Liveries.GetValueOrDefault(key) : null;

    /// <summary>The car chosen for this team, otherwise the one that stands in for its model.</summary>
    internal static string? InstalledCar(CareerState state, CareerGridCar car, IReadOnlyDictionary<string, string> carIds)
        => LiveryOf(state, car)?.Car ?? carIds.GetValueOrDefault(car.Model);

    /// <summary>
    /// The skin chosen for a team, otherwise different ones for cars of the same model for as long as there are enough.
    /// The player's cars have their own.
    /// </summary>
    private async Task<Dictionary<CareerGridCar, string>> AssignSkinsAsync(
        CareerState state, IReadOnlyList<CareerGridCar> grid, IReadOnlyDictionary<string, string> carIds)
    {
        var result = new Dictionary<CareerGridCar, string>();

        foreach (var group in grid.GroupBy(c => InstalledCar(state, c, carIds)!))
        {
            var skins = await _contentService.GetSkinsAsync(group.Key);
            var taken = group.Select(ChosenSkin).OfType<string>().ToHashSet();
            var rivalSkins = skins.Where(s => !taken.Contains(s)).DefaultIfEmpty(skins.FirstOrDefault() ?? string.Empty).ToList();
            var next = 0;

            // By name, so an entry keeps its colours from race to race whatever the start order.
            foreach (var car in group.OrderBy(c => c.Team, StringComparer.Ordinal).ThenBy(c => c.Driver, StringComparer.Ordinal))
            {
                result[car] = ChosenSkin(car) ?? rivalSkins[next++ % rivalSkins.Count];
            }

            string? ChosenSkin(CareerGridCar car) => car.GarageIndex is { } own ? CareerEngine.TeamSkin(state, own, skins) : car.Crew.Select(d => state.Roster?.Skins.GetValueOrDefault(d))
                .Prepend(LiveryOf(state, car)?.Skin)
                .FirstOrDefault(s => s is not null && skins.Contains(s));
        }

        return result;
    }
}
