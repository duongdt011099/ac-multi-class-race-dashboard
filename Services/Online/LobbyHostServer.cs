using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace MulticlassRace.Services.Online;

/// <summary>
/// The lobby's own little web server, started when the user creates a lobby and stopped when they close
/// it. It is deliberately separate from the dashboard's server: that one listens on loopback only and
/// answers nothing without the window's secret, and it must stay that way. This one listens on every
/// network adapter and serves the lobby hub and nothing else.
/// </summary>
public sealed class LobbyHostServer : IAsyncDisposable, IDisposable
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILanAddressProvider _addresses;
    private readonly IGameContentFolders? _content;
    private readonly ILobbyCarCatalog _cars;
    private readonly ILogger<LobbyHostServer> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WebApplication? _app;
    private CancellationTokenSource? _sweepStop;
    private Task? _sweep;
    private bool _disposed;

    /// <param name="content">The host's game content, served to drivers who need it; null serves nothing.</param>
    /// <param name="cars">The cars drivers can pick; by default the ones in <paramref name="content"/>.</param>
    public LobbyHostServer(ILoggerFactory loggerFactory, ILanAddressProvider addresses, IGameContentFolders? content = null,
        ILobbyCarCatalog? cars = null)
    {
        _cars = cars ?? (content is null ? EmptyCarCatalog.Instance : new GameCarCatalog(content));
        _loggerFactory = loggerFactory;
        _addresses = addresses;
        _content = content;
        _logger = loggerFactory.CreateLogger<LobbyHostServer>();
    }

    public bool IsRunning => _app is not null;

    /// <summary>The port a lobby opens on unless told otherwise; tests use 0 to get a free one.</summary>
    public int ListenPort { get; init; } = LobbyProtocol.DefaultPort;

    /// <summary>The port actually listened on (differs from the requested one only when 0 was asked for).</summary>
    public int Port { get; private set; }

    /// <summary>The secret the host's own client presents to become the host of this lobby.</summary>
    public string HostKey { get; private set; } = string.Empty;

    /// <exception cref="LobbyStartException">The port is taken or the server could not start.</exception>
    public async Task StartAsync(int? requestedPort = null)
    {
        var port = requestedPort ?? ListenPort;

        await _gate.WaitAsync();

        try
        {
            if (_app is not null)
            {
                return;
            }

            HostKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var hostAddress = _addresses.GetAddresses().FirstOrDefault()?.Address ?? "127.0.0.1";

            // An empty builder reads no appsettings.json or environment: the dashboard's own Kestrel
            // endpoint (loopback, random port) lives there and must not leak into this server.
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
            builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.ListenAnyIP(port));
            builder.Logging.AddProvider(new ForwardingLoggerProvider(_loggerFactory));
            builder.Services.AddRouting();
            builder.Services.AddSignalR(options =>
            {
                options.MaximumReceiveMessageSize = 16 * 1024;
                options.EnableDetailedErrors = false;
            });
            builder.Services.AddSingleton(new LobbyState(HostKey, hostAddress));
            builder.Services.AddSingleton<LobbyConnections>();
            builder.Services.AddSingleton<LobbyBroadcaster>();
            builder.Services.AddSingleton(_cars);

            var app = builder.Build();
            app.UseWebSockets();
            app.MapHub<LobbyHub>(LobbyProtocol.HubPath);
            MapContentEndpoints(app);

            try
            {
                await app.StartAsync();
            }
            catch (Exception ex)
            {
                await app.DisposeAsync();
                throw new LobbyStartException(DescribeStartFailure(ex, port), ex);
            }

            _app = app;
            Port = ReadPort(app) ?? port;

            _sweepStop = new CancellationTokenSource();
            _sweep = SweepAsync(app.Services, _sweepStop.Token);

            _logger.LogInformation("Online lobby started on port {Port}", Port);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The race's grid as the hosted lobby has it, Steam IDs included; empty when no lobby is hosted.</summary>
    public IReadOnlyList<LobbyRaceEntry> RaceEntries() =>
        _app?.Services.GetRequiredService<LobbyState>().RaceEntries() ?? Array.Empty<LobbyRaceEntry>();

    /// <summary>Tells every driver the lobby is closing, then stops listening.</summary>
    public async Task StopAsync(string reason = "The host closed the lobby.")
    {
        await _gate.WaitAsync();

        try
        {
            var app = _app;

            if (app is null)
            {
                return;
            }

            _app = null;

            try
            {
                await app.Services.GetRequiredService<LobbyBroadcaster>().CloseAsync(reason);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not tell the drivers the lobby is closing");
            }

            _sweepStop?.Cancel();

            if (_sweep is not null)
            {
                await _sweep;
            }

            _sweepStop?.Dispose();
            _sweepStop = null;
            _sweep = null;

            using var stopTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await app.StopAsync(stopTimeout.Token);
            await app.DisposeAsync();
            _logger.LogInformation("Online lobby stopped");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// The files of the race (the track and the cars the drivers picked), for drivers who do not have them. Only joined
    /// drivers (download token) get anything, only what the current race needs is served, and every path is
    /// checked to stay inside that track's or car's folder.
    /// </summary>
    private void MapContentEndpoints(WebApplication app)
    {
        async Task<string?> ContentFolderAsync(HttpContext context, string kind, string? id)
        {
            var state = context.RequestServices.GetRequiredService<LobbyState>();

            if (_content is null || !LobbyContentRules.IsKnownKind(kind) || !LobbyContentRules.IsSafeId(id)
                || !state.IsDownloadAllowed(context.Request.Headers[LobbyContentDownloader.TokenHeader])
                || !state.IsContentNeeded(kind, id))
            {
                return null;
            }

            var root = await _content.GetContentRootAsync();
            return root is null ? null : Path.Combine(root, kind, id!);
        }

        app.MapGet("/content/{kind}/manifest", async (HttpContext context, string kind, string? id) =>
        {
            var folder = await ContentFolderAsync(context, kind, id);
            var manifest = folder is null ? null : await Task.Run(() => LobbyContentRules.BuildManifest(folder, id!));
            return manifest is null ? Microsoft.AspNetCore.Http.Results.NotFound() : Microsoft.AspNetCore.Http.Results.Json(manifest);
        });

        app.MapGet("/content/{kind}/file", async (HttpContext context, string kind, string? id, string? path) =>
        {
            var folder = await ContentFolderAsync(context, kind, id);

            if (folder is null || path is null || !LobbyContentRules.IsAllowedFile(path)
                || !LobbyContentRules.TryResolve(folder, path, out var fullPath))
            {
                return Microsoft.AspNetCore.Http.Results.NotFound();
            }

            var file = new FileInfo(fullPath);

            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || LobbyContentRules.PassesThroughLink(folder, fullPath))
            {
                return Microsoft.AspNetCore.Http.Results.NotFound();
            }

            return Microsoft.AspNetCore.Http.Results.File(fullPath, "application/octet-stream", enableRangeProcessing: true);
        });
    }

    /// <summary>Frees the places of drivers who dropped and did not come back within the grace period.</summary>
    private async Task SweepAsync(IServiceProvider services, CancellationToken token)
    {
        var state = services.GetRequiredService<LobbyState>();
        var broadcaster = services.GetRequiredService<LobbyBroadcaster>();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));

        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                if (state.RemoveExpired())
                {
                    await broadcaster.PublishAsync();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The lobby stopped removing dropped drivers");
        }
    }

    private static int? ReadPort(WebApplication app)
    {
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
        var first = addresses?.FirstOrDefault();

        // Kestrel reports a wildcard bind as http://[::]:port, which Uri parses fine.
        return first is not null && Uri.TryCreate(first.Replace("://+", "://localhost").Replace("://*", "://localhost"), UriKind.Absolute, out var uri)
            ? uri.Port
            : null;
    }

    private static string DescribeStartFailure(Exception ex, int port)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is IOException { InnerException: SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } }
                or SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
                || e.GetType().Name == "AddressInUseException")
            {
                return $"Port {port} is already in use, so the lobby cannot open. Close the other program using it (or another lobby) and try again.";
            }

            if (e is SocketException { SocketErrorCode: SocketError.AccessDenied })
            {
                return $"Windows did not allow the dashboard to use port {port}.";
            }
        }

        return $"The lobby could not start: {ex.Message}";
    }

    /// <summary>For containers disposed synchronously; with no lobby open this does no waiting at all.</summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync("The host's dashboard was closed.");
    }

    /// <summary>Sends the lobby server's log to the dashboard's own log.</summary>
    private sealed class ForwardingLoggerProvider(ILoggerFactory target) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => target.CreateLogger(categoryName);

        public void Dispose()
        {
        }
    }
}

public sealed class LobbyStartException(string message, Exception inner) : Exception(message, inner);
