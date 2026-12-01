using System.Security.Cryptography;
using MulticlassRace.Builders;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.QuickRace;
using MulticlassRace.Services.Races;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Online;

/// <summary>
/// The race of the lobby. The host's Start fixes the grid, starts Assetto Corsa's own race server on the host's PC and
/// tells the lobby where it is; every driver's dashboard (the host's too) then opens the game straight into it. A
/// singleton beside <see cref="LobbyClient"/>: it is created with the Online page, which is where every lobby starts.
/// </summary>
public sealed class OnlineRace : IDisposable
{
    private readonly LobbyClient _lobby;
    private readonly IOnlineRaceServer _server;
    private readonly AssettoCorsaPathResolver _paths;
    private readonly IServiceScopeFactory _scopes;
    private readonly IGameSessionLauncher _game;
    private readonly ISteamStatusService _steamStatus;
    private readonly ISteamIdentity _steam;
    private readonly ILogger<OnlineRace> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _resultGate = new(1, 1);

    private string? _launchedRaceId;
    private string? _hostedRaceId;
    private string? _savedResultId;

    // The race the host's server is running, to read its result files against.
    private IReadOnlyList<OnlineGridCar>? _grid;
    private AcServerResultFile? _qualifying;
    private string? _resultTrack;
    private string? _resultLayout;

    public OnlineRace(
        LobbyClient lobby,
        IOnlineRaceServer server,
        AssettoCorsaPathResolver paths,
        IServiceScopeFactory scopes,
        IGameSessionLauncher game,
        ISteamStatusService steamStatus,
        ISteamIdentity steam,
        ILogger<OnlineRace> logger)
    {
        _lobby = lobby;
        _server = server;
        _paths = paths;
        _scopes = scopes;
        _game = game;
        _steamStatus = steamStatus;
        _steam = steam;
        _logger = logger;
        _lobby.Changed += OnLobbyChanged;
        _server.Exited += OnServerExited;
        _server.ResultWritten += OnResultWritten;
    }

    /// <summary>Raised from any thread when <see cref="IsBusy"/> or <see cref="GameError"/> change.</summary>
    public event Action? Changed;

    /// <summary>The host is starting or ending the race.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Why this PC could not open the game for the race; cleared by the next try.</summary>
    public string? GameError { get; private set; }

    /// <summary>The lobby result this dashboard saved in its Quick Race history.</summary>
    public string? SavedResultId { get; private set; }

    /// <summary>Why the last race result could not be read (host) or saved; cleared when one is saved.</summary>
    public string? ResultError { get; private set; }

    /// <summary>How long the host waits for a result file the server has only just created.</summary>
    internal TimeSpan ResultReadTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Host only. Starts the race: the lobby fixes the grid, the race server starts, and everyone joins it. Null when
    /// the race is on, otherwise why not (the lobby is back as it was).
    /// </summary>
    public async Task<string?> StartAsync()
    {
        if (!_lobby.IsHost)
        {
            return "Only the host starts the race.";
        }

        await _gate.WaitAsync();
        SetBusy(true);

        try
        {
            if (!_steamStatus.IsRunning())
            {
                return "Steam is not running. Start Steam before starting the race.";
            }

            var location = await _paths.GetAsync();

            if (!location.IsConfigured)
            {
                return "The Assetto Corsa folder is not configured. Reinstall the dashboard and point it at the game.";
            }

            if (_lobby.Snapshot?.Settings is not { TrackId: { } trackId } settings)
            {
                return "Pick a track first.";
            }

            if (await PitProblemAsync(trackId, settings.LayoutId, _lobby.Snapshot.Drivers.Count) is { } pits)
            {
                return pits;
            }

            var begin = await _lobby.BeginRaceAsync();

            if (begin.Error is not null || begin.RaceId is not { } raceId)
            {
                return begin.Error ?? "The lobby did not start the race.";
            }

            _hostedRaceId = raceId;
            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            var snapshot = _lobby.Snapshot ?? throw new InvalidOperationException("The lobby closed.");
            var entries = _lobby.RaceEntries()
                .Select(e => (Entry: e, Skin: RaceSessionLauncher.ResolveSkin(location.Path!, e.Car, e.Skin) ?? string.Empty))
                .ToList();

            var race = new AcServerRace(
                $"{_lobby.Me?.Name ?? "Host"}'s race",
                settings,
                entries.Select(x => new AcServerEntry(x.Entry.Name, x.Entry.Car, x.Skin, x.Entry.ClassName, x.Entry.SteamId)).ToList(),
                password,
                Convert.ToHexString(RandomNumberGenerator.GetBytes(12)));

            // The server's result files name cars by their place on the entry list.
            var colors = snapshot.ClassList
                .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Color, StringComparer.OrdinalIgnoreCase);
            _grid = entries
                .Select(x => new OnlineGridCar(
                    x.Entry.Name,
                    x.Entry.SteamId,
                    x.Entry.Car,
                    x.Skin,
                    x.Entry.ClassName ?? string.Empty,
                    x.Entry.ClassName is { } className && colors.TryGetValue(className, out var color) ? color : RaceFormat.UnknownClassColor,
                    snapshot.Drivers.FirstOrDefault(d => d.SlotId == x.Entry.SlotId)?.CarName))
                .ToList();
            _qualifying = null;
            _resultTrack = settings.TrackName ?? trackId;
            _resultLayout = settings.LayoutName ?? settings.LayoutId;

            try
            {
                await _server.StartAsync(race);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The race server did not start");
                _hostedRaceId = null;
                await TryEndAsync(ex.Message);
                return ex.Message;
            }

            await _lobby.RaceStartedAsync(raceId, race.TcpPort, race.HttpPort, password);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Starting the online race failed");
            _hostedRaceId = null;
            await _server.StopAsync();
            await TryEndAsync(ex.Message);
            return $"Could not start the race: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
            _gate.Release();
        }
    }

    /// <summary>Host only. Stops the race server and takes everyone back to the lobby.</summary>
    public async Task EndAsync()
    {
        await _gate.WaitAsync();
        SetBusy(true);

        try
        {
            _hostedRaceId = null;
            await _server.StopAsync();
            await TryEndAsync(problem: null);
        }
        finally
        {
            SetBusy(false);
            _gate.Release();
        }
    }

    /// <summary>Opens the game for the running race again (it was closed, or did not open).</summary>
    public Task JoinAgainAsync() =>
        _lobby.Snapshot?.Race is { Phase: LobbyRacePhase.Running } race ? LaunchGameAsync(race) : Task.CompletedTask;

    /// <summary>The track's pits limit the grid: Assetto Corsa loads no more cars than it has pits.</summary>
    private async Task<string?> PitProblemAsync(string trackId, string? layoutId, int cars)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var pits = await scope.ServiceProvider.GetRequiredService<ITrackService>().GetPitCountAsync(trackId, layoutId);
            return pits is > 0 && cars > pits
                ? $"The track has {pits} pits, too few for {cars} drivers. Pick another track or layout."
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Counting the track's pits failed");
            return null;
        }
    }

    private async Task TryEndAsync(string? problem)
    {
        try
        {
            await _lobby.EndRaceAsync(problem);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Telling the lobby the race ended failed");
        }
    }

    private void OnLobbyChanged()
    {
        var snapshot = _lobby.Snapshot;

        if (snapshot?.LastResult is { } result && result.ResultId != _savedResultId)
        {
            _savedResultId = result.ResultId;
            _ = SaveToHistoryAsync(result);
        }

        // The host closed the lobby (or lost it) with the race server still up.
        if (!_lobby.InLobby && _server.IsRunning)
        {
            _hostedRaceId = null;
            _ = _server.StopAsync();
        }

        if (snapshot?.Race is not { Phase: LobbyRacePhase.Running } race || race.RaceId == _launchedRaceId)
        {
            return;
        }

        if (_lobby.MySlotId is not { } me || !race.SlotIds.Contains(me))
        {
            return;
        }

        _launchedRaceId = race.RaceId;
        _ = LaunchGameAsync(race);
    }

    private void OnServerExited(string? problem)
    {
        if (_hostedRaceId is null)
        {
            return;
        }

        _hostedRaceId = null;
        _ = TryEndAsync(problem);
    }

    private void OnResultWritten(string path) => _ = ImportResultAsync(path);

    /// <summary>
    /// Host: a session of the race ended. Qualifying is kept for the race's grid positions; the race's result is saved
    /// here and shared with the lobby, so every driver keeps it too. One file at a time, in the order they came.
    /// </summary>
    internal async Task ImportResultAsync(string path)
    {
        await _resultGate.WaitAsync();

        try
        {
            if (_grid is not { } grid)
            {
                return;
            }

            var file = await ReadResultAsync(path);

            if (file is null)
            {
                _logger.LogWarning("The race server's result {Path} could not be read", path);
                ResultError = $"The race result could not be read. It is in {path}.";
                Raise();
                return;
            }

            if (file.IsQualifying)
            {
                _qualifying = file;
                return;
            }

            if (!file.IsRace || AcServerResults.Build(file, _qualifying, grid, _resultTrack, _resultLayout, DateTime.UtcNow) is not { } result)
            {
                return;
            }

            _savedResultId = result.ResultId;
            await SaveToHistoryAsync(result);

            if (_lobby.InLobby)
            {
                await _lobby.ShareResultAsync(result);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Importing the race server's result {Path} failed", path);
        }
        finally
        {
            _resultGate.Release();
        }
    }

    /// <summary>The server may still be writing the file when it is first seen: read until it is whole.</summary>
    private async Task<AcServerResultFile?> ReadResultAsync(string path)
    {
        var deadline = DateTime.UtcNow + ResultReadTimeout;

        while (true)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);

                if (AcServerResults.TryRead(await reader.ReadToEndAsync()) is { Type: not null } file)
                {
                    return file;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            if (DateTime.UtcNow >= deadline)
            {
                return null;
            }

            await Task.Delay(300);
        }
    }

    /// <summary>Keeps a race this driver was in, in the Quick Race history.</summary>
    private async Task SaveToHistoryAsync(LobbyRaceResult result)
    {
        try
        {
            var me = result.Rows.FirstOrDefault(IsMine);

            if (me is null)
            {
                return;
            }

            var rows = result.Rows.Select(r => new QuickRaceResultRow
            {
                Position = r.Position,
                ClassPosition = r.ClassPosition,
                DriverName = r.Name,
                Car = r.Car,
                Skin = r.Skin ?? string.Empty,
                CarDisplayName = string.IsNullOrWhiteSpace(r.CarName) ? r.Car : r.CarName,
                ClassName = r.ClassName,
                ClassColor = r.ClassColor,
                LapCount = r.Laps,
                BestLapTimeMs = r.BestLapMs,
                QualifyingPosition = r.QualifyingPosition,
                QualifyingTimeMs = r.QualifyingTimeMs,
                IsHuman = ReferenceEquals(r, me)
            }).ToList();

            using var scope = _scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IQuickRaceService>().SaveResultAsync(
                OnlineResultFileName(result.ResultId),
                result.FinishedUtc.ToLocalTime(),
                result.TrackName,
                result.LayoutName,
                rows);

            SavedResultId = result.ResultId;
            ResultError = null;
            Raise();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Saving the online race result failed");
            ResultError = $"The race result could not be saved: {ex.Message}";
            Raise();
        }
    }

    /// <summary>This driver's row of a result: by Steam account, or by name when either has none.</summary>
    public bool IsMine(LobbyResultRow row)
    {
        var mySteamId = _steam.GetSteamId();

        return row.SteamId is not null && mySteamId is not null
            ? row.SteamId == mySteamId
            : _lobby.Me?.Name is { } myName && string.Equals(row.Name, myName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>How an online result is named in the Quick Race history, so it is saved once.</summary>
    public static string OnlineResultFileName(string resultId) => $"online-{resultId}";

    private async Task LaunchGameAsync(LobbyRace race)
    {
        GameError = null;
        Raise();

        try
        {
            if (!_steamStatus.IsRunning())
            {
                throw new InvalidOperationException("Steam is not running. Start Steam, then join the race again.");
            }

            var location = await _paths.GetAsync();

            if (!location.IsConfigured)
            {
                throw new InvalidOperationException("The Assetto Corsa folder is not configured. Reinstall the dashboard and point it at the game.");
            }

            if (_lobby.Me is not { Car: { } car } me || _lobby.Snapshot?.Settings.TrackId is not { } track || _lobby.HostAddress is not { } host)
            {
                throw new InvalidOperationException("The race has no car or track for you.");
            }

            var executable = Path.Combine(location.Path!, "acs.exe");

            if (!File.Exists(executable))
            {
                executable = Path.Combine(location.Path!, "AssettoCorsa.exe");
            }

            var ini = OnlineRaceIniBuilder.Build(new OnlineRaceJoin(
                host,
                race.TcpPort,
                race.HttpPort,
                race.Password ?? string.Empty,
                me.Name,
                car.Car,
                car.Skin,
                track,
                _lobby.Snapshot.Settings.LayoutId,
                _steam.GetSteamId()));

            await _game.LaunchAsync(location.Path!, executable, ini);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Opening the game for the online race failed");
            GameError = ex.Message;
            Raise();
        }
    }

    private void SetBusy(bool busy)
    {
        IsBusy = busy;
        Raise();
    }

    private void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "An online race listener failed");
        }
    }

    public void Dispose()
    {
        _lobby.Changed -= OnLobbyChanged;
        _server.Exited -= OnServerExited;
        _server.ResultWritten -= OnResultWritten;
    }
}
