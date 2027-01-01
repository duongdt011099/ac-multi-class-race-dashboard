using MulticlassRace.Services.Championships;
using MulticlassRace.Builders;
using MulticlassRace.Mapping;
using MulticlassRace.Models;
using MulticlassRace.Platform;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Races;

/// <summary>Builds the grid and race.ini for a session and hands it to Assetto Corsa.</summary>
public class RaceSessionLauncher : IRaceSessionLauncher
{
    private readonly IRaceRepository _raceRepository;
    private readonly ITrackService _trackService;
    private readonly IGameSessionLauncher _gameSessionLauncher;
    private readonly SessionLaunchTracker _launchTracker;
    private readonly AssettoCorsaPathResolver _pathResolver;
    private readonly IAssettoCorsaGameConfigService? _configService;
    private readonly ISteamStatusService? _steamStatus;

    public RaceSessionLauncher(
        IRaceRepository raceRepository,
        ITrackService trackService,
        IGameSessionLauncher gameSessionLauncher,
        SessionLaunchTracker launchTracker,
        AssettoCorsaPathResolver pathResolver,
        IAssettoCorsaGameConfigService? configService = null,
        ISteamStatusService? steamStatus = null)
    {
        _raceRepository = raceRepository;
        _trackService = trackService;
        _gameSessionLauncher = gameSessionLauncher;
        _launchTracker = launchTracker;
        _pathResolver = pathResolver;
        _configService = configService;
        _steamStatus = steamStatus;
    }

    public async Task LaunchSessionAsync(
        Guid raceId,
        SessionType sessionType,
        string weather,
        double sunAngle,
        bool penalties = true,
        bool withoutSafetyCar = false,
        bool cutGrid = false)
    {
        var race = await _raceRepository.GetRaceWithClassSettingAsync(raceId);

        if (race is null)
        {
            throw new InvalidOperationException(AppText.Get("err.raceNotFound"));
        }

        SeasonRules.EnsureOpen(race.Season);

        var player = (await _raceRepository.GetPlayerAsync(raceId))?.ToModel(gamePath: null)
            ?? throw new InvalidOperationException(AppText.Get("err.playerRequired"));

        if (PlayerClassProblem.Find(player, race.ClassSettingId, race.ClassSetting?.ClassSettingName) is { } problem)
        {
            throw new InvalidOperationException(problem.Message);
        }

        if (_steamStatus is { } steam && !steam.IsRunning())
        {
            throw new InvalidOperationException(AppText.Get("err.steam"));
        }

        if (string.IsNullOrWhiteSpace(race.TrackName))
        {
            throw new InvalidOperationException(AppText.Get("sessions.needTrack"));
        }

        if (sessionType == SessionType.Race && race.TimedRaceMinutes is not > 0 && race.NumberOfLaps is not > 0)
        {
            throw new InvalidOperationException(AppText.Get("err.lapsRequiredRace"));
        }

        if (sessionType == SessionType.Practice && race.PracticeSessionMinutes == 0)
        {
            throw new InvalidOperationException(AppText.Get("sessions.practiceDisabled"));
        }

        var gamePath = (await _pathResolver.GetAsync()).Path;

        if (string.IsNullOrWhiteSpace(gamePath))
        {
            throw new InvalidOperationException(AppText.Get("err.gameFolder"));
        }

        var teams = (await _raceRepository.GetEnteredTeamsWithDriversAsync(raceId)).ToList();

        // Drivers unticked in the race's team list sit it out; they get no car in race.ini or the session file.
        var excludedDriverIds = await _raceRepository.GetExcludedDriverIdsAsync(raceId);
        bool Races(Driver d) => d.IsActive && race.Season.Includes(d) && !excludedDriverIds.Contains(d.DriverId);

        // The game cannot load a grid with a car missing.
        if (teams.Sum(t => t.Drivers.Count(d => Races(d) && string.IsNullOrWhiteSpace(d.Car))) is > 0 and var withoutCar)
        {
            throw new InvalidOperationException(AppText.Get("sessions.withoutCar", withoutCar));
        }

        var hasAiSpline = HasTrackAiSpline(gamePath, race.TrackName, race.TrackLayout);
        var rollingStartLapCompensation = sessionType == SessionType.Race && hasAiSpline;

        // The safety car leads the formation lap, so it needs the AI spline the rolling start runs on, and a
        // pit of its own: Assetto Corsa loads no more cars than the track has pits and drops the rest.
        var safetyCar = rollingStartLapCompensation && race.UseSafetyCar && !withoutSafetyCar
            ? await ResolveSafetyCarAsync(gamePath)
            : null;

        var pitCount = await _trackService.GetPitCountAsync(
            race.TrackName,
            string.IsNullOrWhiteSpace(race.TrackLayout) ? null : race.TrackLayout);

        var classOrderByItemId = RaceClassOrdering.OrderById(race);

        var drivers = teams
            .SelectMany(t => t.Drivers.Where(Races))
            .OrderBy(d => RaceClassOrdering.IndexOf(RaceClassOrdering.ClassItemOf(race, d.Team), classOrderByItemId))
            .ThenBy(d => d.Team?.TeamName)
            .ThenBy(d => d.DriverName)
            .ToList();

        var human = drivers.FirstOrDefault(d => d.IsHuman);

        if (human is null)
        {
            throw new InvalidOperationException(AppText.Get("sessions.playerNotEntered", player.DriverName));
        }

        // Best first within a class, for a grid that has to be cut: by strength until qualifying has set the order.
        var bestFirst = drivers.OrderByDescending(d => d.DriverStrength ?? 0).ToList();

        if (sessionType == SessionType.Race)
        {
            var qualifying = (await _raceRepository.GetSessionsByRaceAsync(raceId))
                .Where(s => s.SessionType == SessionType.Qualifying && s.DriverStandings.Any(d => d.Driver != null))
                .OrderByDescending(s => s.SessionDate)
                .FirstOrDefault();

            if (qualifying is null)
            {
                throw new InvalidOperationException(
                    "A qualifying session with results is required before starting the race.");
            }

            var qualifyingPositionByDriverId = qualifying.DriverStandings
                .Where(d => d.Driver != null)
                .GroupBy(d => d.Driver!.DriverId)
                .ToDictionary(g => g.Key, g => g.Min(d => d.ClassPosition));

            // Only the cars that took part in qualifying start the race. The player's car is always kept,
            // since race.ini needs it as CAR_0.
            drivers = drivers
                .Where(d => d.IsHuman || qualifyingPositionByDriverId.ContainsKey(d.DriverId))
                .OrderBy(d => RaceClassOrdering.IndexOf(RaceClassOrdering.ClassItemOf(race, d.Team), classOrderByItemId))
                .ThenBy(d => qualifyingPositionByDriverId.TryGetValue(d.DriverId, out var pos) ? pos : int.MaxValue)
                .ThenBy(d => d.Team?.TeamName)
                .ThenBy(d => d.DriverName)
                .ToList();
            bestFirst = drivers;
        }

        // Counted after qualifying: a grid that was cut there already fits the race.
        if (PitCapacity.IsExceeded(drivers.Count, pitCount))
        {
            // Qualifying leaves room for the safety car as well, so the race has the same cars.
            var keepsSafetyCarPit = sessionType == SessionType.Race
                ? safetyCar is not null
                : race.UseSafetyCar && hasAiSpline;
            var capacity = PitCapacity.StartCount(pitCount!.Value, keepsSafetyCarPit);

            if (!cutGrid)
            {
                throw new PitCapacityException(drivers.Count, pitCount.Value, capacity);
            }

            var kept = PitCapacity.Cut(
                    bestFirst,
                    capacity,
                    d => RaceClassOrdering.IndexOf(RaceClassOrdering.ClassItemOf(race, d.Team), classOrderByItemId).ToString(),
                    d => d.IsHuman)
                .ToHashSet();
            drivers = drivers.Where(kept.Contains).ToList();
        }

        SafetyCarPitCapacityException.ThrowIfSafetyCarDoesNotFit(drivers.Count, pitCount, safetyCar is not null);

        var playerStartPosition = sessionType == SessionType.Race
            ? drivers.TakeWhile(d => d.DriverId != human.DriverId).Count() + 1
            : 1;

        var raceIni = new RaceIniBuilder().Build(
            race,
            sessionType,
            human,
            drivers,
            weather,
            sunAngle,
            playerStartPosition,
            penalties,
            rollingStartLapCompensation,
            (car, skin) => ResolveSkin(gamePath, car, skin),
            safetyCar);

        var executable = GameFiles.Combine(gamePath, "acs.exe");

        if (!File.Exists(executable))
        {
            executable = GameFiles.Combine(gamePath, "AssettoCorsa.exe");
        }

        if (!File.Exists(executable))
        {
            throw new InvalidOperationException(
                $"Assetto Corsa executable not found in the configured game path: {gamePath}");
        }

        var seasonName = string.Empty;
        var championshipName = string.Empty;

        try
        {
            seasonName = race.Season?.SeasonName ?? string.Empty;
            championshipName = race.Season?.Championship?.ChampionshipName ?? string.Empty;
        }
        catch
        {
            // Season/Championship are not eagerly loaded here; the context is optional.
        }

        var sessionManifest = SessionManifestBuilder.Build(
            race, sessionType, human, drivers.Where(d => !d.IsHuman).ToList());

        await _gameSessionLauncher.LaunchAsync(gamePath, executable, raceIni, sessionManifest);

        _launchTracker.Record(new SessionLaunch(
            raceId,
            sessionType,
            race.RaceName,
            seasonName,
            championshipName,
            race.TrackName ?? string.Empty,
            DateTimeOffset.UtcNow,
            TrackLayout: race.TrackLayout));
    }

    /// <summary>The configured safety car when it is installed, otherwise the first car found in the game folder.</summary>
    private async Task<string?> ResolveSafetyCarAsync(string gamePath)
    {
        var configured = (await (_configService?.GetAsync() ?? Task.FromResult<MulticlassRace.ViewModels.AssettoCorsaGameConfigModel?>(null)))?.SafetyCar?.Trim();

        return ResolveSafetyCar(gamePath, configured);
    }

    internal static string? ResolveSafetyCar(string gamePath, string? configured)
    {
        var carsRoot = GameFiles.Combine(gamePath, "content", "cars");

        if (!Directory.Exists(carsRoot))
        {
            return null;
        }

        if (IsSafeFolderSegment(configured) && Directory.Exists(GameFiles.Combine(carsRoot, configured!)))
        {
            return configured;
        }

        return Directory.GetDirectories(carsRoot).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    internal static bool HasTrackAiSpline(string gamePath, string? trackName, string? layout)
    {
        if (!IsSafeFolderSegment(trackName) ||
            (!string.IsNullOrWhiteSpace(layout) && !IsSafeFolderSegment(layout)))
        {
            return false;
        }

        try
        {
            var tracksRoot = Path.GetFullPath(GameFiles.Combine(gamePath, "content", "tracks"));
            var trackRoot = Path.GetFullPath(GameFiles.Combine(tracksRoot, trackName!.Trim()));

            if (!IsChildPath(tracksRoot, trackRoot))
            {
                return false;
            }

            var aiDirectories = new List<string>();

            if (!string.IsNullOrWhiteSpace(layout))
            {
                var layoutRoot = Path.GetFullPath(GameFiles.Combine(trackRoot, layout.Trim()));

                if (IsChildPath(trackRoot, layoutRoot))
                {
                    aiDirectories.Add(GameFiles.Combine(layoutRoot, "ai"));
                }
            }

            aiDirectories.Add(GameFiles.Combine(trackRoot, "ai"));

            return aiDirectories.Any(directory => File.Exists(GameFiles.Combine(directory, "fast_lane.ai")));
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsSafeFolderSegment(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               value.Trim() is not "." and not ".." &&
               !value.Contains('\\') &&
               !value.Contains('/');
    }

    private static bool IsChildPath(string root, string candidate)
    {
        return candidate.StartsWith(
            root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The skin to race with: the driver's own when it is on disk, otherwise (none chosen, or the folder
    /// was removed) a random skin of the car. Null only when the car has no skins at all.
    /// </summary>
    internal static string? ResolveSkin(string gamePath, string? car, string? skin)
    {
        if (string.IsNullOrWhiteSpace(car) || car.Contains('/') || car.Contains('\\'))
        {
            return skin;
        }

        var skinsRoot = GameFiles.Combine(gamePath, "content", "cars", car, "skins");

        if (!Directory.Exists(skinsRoot))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(skin) && !skin.Contains('/') && !skin.Contains('\\')
            && Directory.Exists(GameFiles.Combine(skinsRoot, skin)))
        {
            return skin;
        }

        var skins = Directory.GetDirectories(skinsRoot).Select(Path.GetFileName).ToArray();

        return skins.Length == 0 ? null : skins[Random.Shared.Next(skins.Length)];
    }
}
