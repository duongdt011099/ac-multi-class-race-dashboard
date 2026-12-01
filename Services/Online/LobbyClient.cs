using Microsoft.AspNetCore.SignalR.Client;

namespace MulticlassRace.Services.Online;

public enum LobbyConnectionStatus
{
    /// <summary>Not in a lobby.</summary>
    Idle,
    Connecting,
    Connected,

    /// <summary>The connection dropped; the client is trying to get back in and the lobby holds the place.</summary>
    Reconnecting
}

/// <summary>Creating or joining a lobby failed; the message is written for the user.</summary>
public sealed class LobbyJoinException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// This dashboard's seat in a lobby, whether it hosts it or joined it: the host connects to its own lobby
/// over loopback with the same client, so both sides go through one code path. It is a singleton because
/// the lobby belongs to the app, not to a page: leaving the Online tab does not leave the lobby.
/// </summary>
public sealed class LobbyClient : IAsyncDisposable, IDisposable
{
    private const int LocalChatLimit = 200;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(6);

    private static readonly TimeSpan[] ReconnectDelays =
        new[] { 0, 2, 5, 10, 10 }.Select(s => TimeSpan.FromSeconds(s)).ToArray();

    private readonly LobbyHostServer _server;
    private readonly LobbyContentDownloader? _downloader;
    private readonly ISteamIdentity? _steam;
    private readonly ILogger<LobbyClient> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _stateGate = new();
    private readonly List<LobbyChatMessage> _chat = new();

    private HubConnection? _connection;
    private LobbyJoinRequest? _request;
    private string? _endReason;

    // Download of the race's files from the host (drivers only).
    private Uri? _lobbyUri;
    private string? _downloadToken;
    private string? _syncKey;
    private bool _syncStarted;
    private CancellationTokenSource? _syncCancel;
    private LobbyContentReport? _lastReport;

    /// <param name="downloader">Fetches the host's track for a driver who joins; null fetches nothing (and the driver can never get ready).</param>
    /// <param name="steam">Who is signed in to Steam here; the race server seats this driver in their car by it.</param>
    public LobbyClient(LobbyHostServer server, ILogger<LobbyClient> logger, LobbyContentDownloader? downloader = null, ISteamIdentity? steam = null)
    {
        _server = server;
        _logger = logger;
        _downloader = downloader;
        _steam = steam;
    }

    /// <summary>Raised from any thread whenever something on this page of state changed.</summary>
    public event Action? Changed;

    public LobbyConnectionStatus Status { get; private set; } = LobbyConnectionStatus.Idle;

    public bool IsHost { get; private set; }

    public string? MySlotId { get; private set; }

    public LobbySnapshot? Snapshot { get; private set; }

    /// <summary>Where this client is connected, as the user typed it (or the host's port when hosting).</summary>
    public string? LobbyAddress { get; private set; }

    /// <summary>The host's address as this PC reaches it (127.0.0.1 for the host itself): where the race server is.</summary>
    public string? HostAddress => _lobbyUri?.Host;

    /// <summary>The port the hosted lobby listens on; only meaningful while hosting.</summary>
    public int HostPort => _server.Port;

    /// <summary>Why the last lobby ended without the user leaving it (kicked, closed, connection lost).</summary>
    public string? EndedReason { get; private set; }

    public bool InLobby => Status != LobbyConnectionStatus.Idle;

    public IReadOnlyList<LobbyChatMessage> Chat
    {
        get
        {
            lock (_stateGate)
            {
                return _chat.ToList();
            }
        }
    }

    public LobbyDriver? Me => Snapshot?.Drivers.FirstOrDefault(d => d.SlotId == MySlotId);

    /// <summary>Opens a lobby on this PC and takes the host's seat in it.</summary>
    public async Task HostAsync(string nickname, string playerId, LobbyRaceSettings settings, int? port = null,
        IReadOnlyList<LobbyClass>? classes = null)
    {
        await _gate.WaitAsync();

        try
        {
            EnsureIdle();

            try
            {
                await _server.StartAsync(port);
            }
            catch (LobbyStartException ex)
            {
                throw new LobbyJoinException(ex.Message, ex);
            }

            try
            {
                await ConnectAsync("127.0.0.1", _server.Port,
                    new LobbyJoinRequest(nickname, playerId, LobbyProtocol.Version, _server.HostKey, SteamId()), isHost: true);
            }
            catch
            {
                await _server.StopAsync();
                throw;
            }

            LobbyAddress = $"127.0.0.1:{_server.Port}";
            await InvokeAsync("UpdateRaceSettings", settings);

            if (classes is { Count: > 0 })
            {
                await InvokeAsync("UpdateClasses", classes.ToList());
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Joins the lobby at <paramref name="address"/> (an IP or host name, optionally with :port).</summary>
    public async Task JoinAsync(string address, string nickname, string playerId)
    {
        if (!MulticlassRace.Services.Online.LobbyAddress.TryParse(address, out var host, out var port, out var error))
        {
            throw new LobbyJoinException(error!);
        }

        await _gate.WaitAsync();

        try
        {
            EnsureIdle();
            await ConnectAsync(host, port, new LobbyJoinRequest(nickname, playerId, LobbyProtocol.Version, SteamId: SteamId()), isHost: false);
            LobbyAddress = port == LobbyProtocol.DefaultPort ? host : $"{host}:{port}";
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Leaves the lobby; for the host this closes it for everyone.</summary>
    public async Task LeaveAsync()
    {
        await _gate.WaitAsync();

        try
        {
            var connection = _connection;
            var wasHost = IsHost;

            if (connection is not null)
            {
                _connection = null;

                try
                {
                    if (connection.State == HubConnectionState.Connected && !wasHost)
                    {
                        await connection.InvokeAsync("Leave");
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Leaving the lobby could not be announced");
                }

                await connection.DisposeAsync();
            }

            if (wasHost)
            {
                await _server.StopAsync();
            }

            Reset(endedReason: null);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task SetReadyAsync(bool ready) => InvokeAsync("SetReady", ready);

    /// <summary>Starts the download of the race's files again after it failed.</summary>
    public void RetryDownload()
    {
        _syncStarted = false;
        EnsureContentSync();
    }

    /// <summary>Null when the message was sent, otherwise why it was not.</summary>
    public async Task<string?> SendChatAsync(string text)
    {
        var connection = _connection;

        if (connection is null || connection.State != HubConnectionState.Connected)
        {
            return "Not connected to the lobby.";
        }

        return await connection.InvokeAsync<string?>("SendChat", text);
    }

    public Task KickAsync(string slotId) => InvokeAsync("Kick", slotId);

    /// <summary>Puts a driver in a class, in front of (or behind) another driver; the host places anyone, a driver only changes their own class.</summary>
    public Task MoveDriverAsync(string slotId, string classId, string? beforeSlotId) => InvokeAsync("MoveDriver", slotId, classId, beforeSlotId);

    private async Task<string?> InvokeWithAnswerAsync(string method, params object?[] args)
    {
        var connection = _connection;

        if (connection is null || connection.State != HubConnectionState.Connected)
        {
            return "Not connected to the lobby.";
        }

        return (string?)await connection.InvokeCoreAsync(method, typeof(string), args);
    }

    /// <summary>The cars the host has; empty when not connected.</summary>
    public async Task<IReadOnlyList<LobbyCarOption>> GetCarsAsync()
    {
        var connection = _connection;

        return connection is { State: HubConnectionState.Connected }
            ? await connection.InvokeAsync<IReadOnlyList<LobbyCarOption>>("GetCars")
            : Array.Empty<LobbyCarOption>();
    }

    public async Task<IReadOnlyList<string>> GetSkinsAsync(string car)
    {
        var connection = _connection;

        return connection is { State: HubConnectionState.Connected }
            ? await connection.InvokeAsync<IReadOnlyList<string>>("GetSkins", car)
            : Array.Empty<string>();
    }

    /// <summary>Races this car (one the host has). Null when it was taken, otherwise why not.</summary>
    public Task<string?> ChooseCarAsync(string car, string? skin) => InvokeWithAnswerAsync("ChooseCar", car, skin);

    /// <summary>Host only: fixes the grid for a race. Its id, or why it cannot start.</summary>
    public async Task<LobbyRaceBegin> BeginRaceAsync()
    {
        var connection = _connection;

        if (connection is null || connection.State != HubConnectionState.Connected)
        {
            return new LobbyRaceBegin(null, "Not connected to the lobby.");
        }

        return await connection.InvokeAsync<LobbyRaceBegin>("BeginRace");
    }

    /// <summary>Host only: the race server is up; every driver on the grid joins it.</summary>
    public Task RaceStartedAsync(string raceId, int tcpPort, int httpPort, string password) =>
        InvokeAsync("RaceStarted", raceId, tcpPort, httpPort, password);

    /// <summary>Host only: the race is over, or could not start.</summary>
    public Task EndRaceAsync(string? problem = null) => InvokeAsync("EndRace", problem);

    /// <summary>Host only: the race's result, read from the race server's files, for everyone's history.</summary>
    public Task ShareResultAsync(LobbyRaceResult result) => InvokeAsync("ShareResult", result);

    /// <summary>The cars of the race in grid order, Steam IDs included; only the host has them.</summary>
    public IReadOnlyList<LobbyRaceEntry> RaceEntries() => IsHost ? _server.RaceEntries() : Array.Empty<LobbyRaceEntry>();

    private string? SteamId()
    {
        try
        {
            return _steam?.GetSteamId();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Reading the Steam ID failed");
            return null;
        }
    }

    public Task UpdateRaceSettingsAsync(LobbyRaceSettings settings) => InvokeAsync("UpdateRaceSettings", settings);

    /// <summary>Host only: the classes drivers can pick from.</summary>
    public Task UpdateClassesAsync(IReadOnlyList<LobbyClass> classes) => InvokeAsync("UpdateClasses", classes.ToList());

    /// <summary>Moves a driver to a class: yourself, or anyone when you are the host.</summary>
    public Task MoveToClassAsync(string slotId, string classId) => InvokeAsync("MoveToClass", slotId, classId);

    /// <summary>Forgets why the last lobby ended, once the user has seen it.</summary>
    public void ClearEndedReason()
    {
        EndedReason = null;
        Raise();
    }

    private async Task InvokeAsync(string method, params object?[] args)
    {
        var connection = _connection;

        if (connection is null || connection.State != HubConnectionState.Connected)
        {
            throw new InvalidOperationException("Not connected to the lobby.");
        }

        await connection.InvokeCoreAsync(method, args);
    }

    private void EnsureIdle()
    {
        if (_connection is not null)
        {
            throw new LobbyJoinException("Leave the current lobby first.");
        }
    }

    private async Task ConnectAsync(string host, int port, LobbyJoinRequest request, bool isHost)
    {
        var connection = new HubConnectionBuilder()
            .WithUrl($"http://{host}:{port}{LobbyProtocol.HubPath}")
            .WithAutomaticReconnect(ReconnectDelays)
            .Build();

        connection.On<LobbySnapshot>(LobbyProtocol.LobbyUpdated, snapshot =>
        {
            if (connection != _connection) return;
            Snapshot = snapshot;
            EnsureContentSync();
            Raise();
        });

        connection.On<LobbyChatMessage>(LobbyProtocol.ChatReceived, message =>
        {
            if (connection != _connection) return;
            AddChat(message);
            Raise();
        });

        connection.On<string>(LobbyProtocol.Kicked, reason =>
        {
            if (connection != _connection) return;

            // Stopped from here, or the automatic reconnect would knock on the door it was just shown.
            _endReason = reason;
            _ = connection.StopAsync();
        });

        connection.On<string>(LobbyProtocol.LobbyClosed, reason =>
        {
            if (connection != _connection) return;
            _endReason = reason;
            _ = connection.StopAsync();
        });

        connection.Reconnecting += _ =>
        {
            if (connection == _connection)
            {
                Status = LobbyConnectionStatus.Reconnecting;
                Raise();
            }

            return Task.CompletedTask;
        };

        connection.Reconnected += async newConnectionId =>
        {
            if (connection != _connection) return;

            // A new connection is a stranger to the lobby until it joins again; the player id gets the same place back.
            try
            {
                var result = await connection.InvokeAsync<LobbyJoinResult>("Join", request);

                if (!result.Accepted)
                {
                    _endReason = result.Error;
                    _ = connection.StopAsync();
                    return;
                }

                Accept(result);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Rejoining the lobby after a reconnect failed");
                _endReason = "Lost connection to the lobby.";
                _ = connection.StopAsync();
            }
        };

        connection.Closed += async error =>
        {
            if (connection != _connection) return;

            _connection = null;
            var reason = _endReason ?? "Lost connection to the lobby.";

            if (IsHost)
            {
                await _server.StopAsync();
            }

            // Not awaited: disposing waits for the connection's own loop, which is the one running this handler.
            _ = Task.Run(() => connection.DisposeAsync().AsTask());
            Reset(reason);
        };

        Status = LobbyConnectionStatus.Connecting;
        EndedReason = null;
        _endReason = null;
        _request = request;
        IsHost = isHost;
        _connection = connection;
        _lobbyUri = new Uri($"http://{host}:{port}/");
        Raise();

        try
        {
            using var timeout = new CancellationTokenSource(ConnectTimeout);
            await connection.StartAsync(timeout.Token);
        }
        catch (Exception ex)
        {
            _connection = null;
            await connection.DisposeAsync();
            Reset(endedReason: null);
            throw new LobbyJoinException(
                $"Could not reach a lobby at {host}:{port}. Check the address, that the host has the lobby open, and that their firewall allows TCP port {port}.", ex);
        }

        LobbyJoinResult joined;

        try
        {
            joined = await connection.InvokeAsync<LobbyJoinResult>("Join", request);
        }
        catch (Exception ex)
        {
            _connection = null;
            await connection.DisposeAsync();
            Reset(endedReason: null);
            throw new LobbyJoinException("The lobby did not answer. Make sure you and the host run the same dashboard version.", ex);
        }

        if (!joined.Accepted)
        {
            _connection = null;
            await connection.DisposeAsync();
            Reset(endedReason: null);
            throw new LobbyJoinException(joined.Error ?? "The lobby turned the request down.");
        }

        Accept(joined);
    }

    private void Accept(LobbyJoinResult result)
    {
        lock (_stateGate)
        {
            _chat.Clear();
            _chat.AddRange(result.ChatHistory ?? Array.Empty<LobbyChatMessage>());
        }

        MySlotId = result.SlotId;
        Snapshot = result.Snapshot;
        _downloadToken = result.DownloadToken ?? _downloadToken;
        Status = LobbyConnectionStatus.Connected;

        // Back after a reconnect: the lobby may have missed the last progress report.
        if (_lastReport is not null)
        {
            _ = SendReportAsync(_lastReport);
        }

        EnsureContentSync();
        Raise();
    }

    /// <summary>
    /// Starts (or restarts) fetching the host's track whenever the host picks another one. Runs in the background;
    /// progress goes to the lobby, which shows it under the driver's name to everyone.
    /// </summary>
    private void EnsureContentSync()
    {
        var items = Snapshot?.ContentList ?? Array.Empty<LobbyContentItem>();
        var key = LobbyContentItem.KeyOf(items);

        if (IsHost || _downloader is null || _downloadToken is null || _lobbyUri is null || _connection is null)
        {
            return;
        }

        if (_syncStarted && _syncKey == key)
        {
            return;
        }

        _syncCancel?.Cancel();
        _syncCancel = new CancellationTokenSource();
        _syncStarted = true;
        _syncKey = key;
        _lastReport = null;

        var cancel = _syncCancel.Token;
        var lobby = _lobbyUri;
        var token = _downloadToken;

        _ = Task.Run(async () =>
        {
            try
            {
                await _downloader.SyncAsync(lobby, token, items, report =>
                {
                    if (cancel.IsCancellationRequested)
                    {
                        return Task.CompletedTask;
                    }

                    _lastReport = report;
                    return SendReportAsync(report);
                }, cancel);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Fetching the race's files failed");
            }
        });
    }

    private async Task SendReportAsync(LobbyContentReport report)
    {
        var connection = _connection;

        if (connection is null || connection.State != HubConnectionState.Connected)
        {
            return;
        }

        try
        {
            await connection.InvokeAsync("ReportContent", report);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Download progress could not be sent to the lobby");
        }
    }

    private void AddChat(LobbyChatMessage message)
    {
        lock (_stateGate)
        {
            if (_chat.Any(m => m.Id == message.Id))
            {
                return;
            }

            _chat.Add(message);

            if (_chat.Count > LocalChatLimit)
            {
                _chat.RemoveRange(0, _chat.Count - LocalChatLimit);
            }
        }
    }

    private void Reset(string? endedReason)
    {
        lock (_stateGate)
        {
            _chat.Clear();
        }

        Status = LobbyConnectionStatus.Idle;
        IsHost = false;
        MySlotId = null;
        Snapshot = null;
        LobbyAddress = null;
        _request = null;
        _syncCancel?.Cancel();
        _syncCancel = null;
        _syncStarted = false;
        _syncKey = null;
        _downloadToken = null;
        _lobbyUri = null;
        _lastReport = null;
        EndedReason = endedReason;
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
            _logger.LogDebug(ex, "A lobby listener failed");
        }
    }

    /// <summary>For containers disposed synchronously; with no lobby open this does no waiting at all.</summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        try
        {
            await LeaveAsync();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Leaving the lobby on shutdown failed");
        }
    }
}
