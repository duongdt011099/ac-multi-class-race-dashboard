using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.SignalR;

namespace MulticlassRace.Services.Online;

/// <summary>
/// The lobby as the network sees it. It only translates: who is calling, from where, and what they asked
/// for go into <see cref="LobbyState"/>, and what changed goes back out through <see cref="LobbyBroadcaster"/>.
/// Drivers that are connected but not (or no longer) joined hear nothing.
/// </summary>
public sealed class LobbyHub(LobbyState state, LobbyConnections connections, LobbyBroadcaster broadcaster, ILobbyCarCatalog cars) : Hub
{
    public override Task OnConnectedAsync()
    {
        connections.Add(Context);
        return base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        connections.Remove(Context.ConnectionId);

        if (state.Disconnected(Context.ConnectionId))
        {
            await broadcaster.PublishAsync();
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task<LobbyJoinResult> Join(LobbyJoinRequest request)
    {
        var remote = RemoteAddress();

        // The host key is only ever presented by the host's own dashboard, which connects over loopback.
        if (request.HostKey is not null && (remote is null || !IPAddress.IsLoopback(remote)))
        {
            return LobbyJoinResult.Rejected("Only the dashboard that created this lobby can host it.");
        }

        var result = state.Join(request, Context.ConnectionId, FormatAddress(remote));

        if (!result.Accepted)
        {
            return result;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, LobbyProtocol.JoinedGroup);

        // Everyone but the newcomer: the join result already carries the lobby as it is now.
        await broadcaster.PublishAsync(exceptConnectionId: Context.ConnectionId);
        return result;
    }

    public async Task Leave()
    {
        if (state.Leave(Context.ConnectionId))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, LobbyProtocol.JoinedGroup);
            await broadcaster.PublishAsync();
        }
    }

    public async Task SetReady(bool ready)
    {
        if (state.SetReady(Context.ConnectionId, ready))
        {
            await broadcaster.PublishAsync();
        }
    }

    /// <summary>Null when the message went out, otherwise why it did not.</summary>
    public async Task<string?> SendChat(string text)
    {
        var error = state.Chat(Context.ConnectionId, text);

        if (error is null)
        {
            await broadcaster.PublishAsync(includeSnapshot: false);
        }

        return error;
    }

    public async Task Kick(string slotId)
    {
        var outcome = state.Kick(Context.ConnectionId, slotId);

        if (outcome is null)
        {
            return;
        }

        if (outcome.ConnectionId is { } kicked)
        {
            await Groups.RemoveFromGroupAsync(kicked, LobbyProtocol.JoinedGroup);
            await Clients.Client(kicked).SendAsync(LobbyProtocol.Kicked, "The host removed you from the lobby.");
            connections.Abort(kicked);
        }

        await broadcaster.PublishAsync();
    }

    public async Task UpdateRaceSettings(LobbyRaceSettings settings)
    {
        if (state.UpdateSettings(Context.ConnectionId, settings))
        {
            await broadcaster.PublishAsync();
        }
    }

    public async Task UpdateClasses(List<LobbyClass> classes)
    {
        if (state.UpdateClasses(Context.ConnectionId, classes))
        {
            await broadcaster.PublishAsync();
        }
    }

    public async Task MoveDriver(string slotId, string classId, string? beforeSlotId)
    {
        if (state.MoveDriver(Context.ConnectionId, slotId, classId, beforeSlotId))
        {
            await broadcaster.PublishAsync();
        }
    }

    /// <summary>Host only. The race's id when it is starting (the host then starts the race server), otherwise why not.</summary>
    public async Task<LobbyRaceBegin> BeginRace()
    {
        var begin = state.BeginRace(Context.ConnectionId);

        if (begin.Error is null)
        {
            await broadcaster.PublishAsync();
        }

        return begin;
    }

    /// <summary>Host only: the race server is up, so every driver on the grid joins it.</summary>
    public async Task RaceStarted(string raceId, int tcpPort, int httpPort, string password)
    {
        if (state.RaceStarted(Context.ConnectionId, raceId, tcpPort, httpPort, password))
        {
            await broadcaster.PublishAsync();
        }
    }

    /// <summary>Host only: the race is over, or could not start (<paramref name="problem"/> says why).</summary>
    public async Task EndRace(string? problem)
    {
        if (state.EndRace(Context.ConnectionId, problem))
        {
            await broadcaster.PublishAsync();
        }
    }

    /// <summary>Host only: the race's result, for everyone's history.</summary>
    public async Task ShareResult(LobbyRaceResult result)
    {
        if (state.ShareResult(Context.ConnectionId, result))
        {
            await broadcaster.PublishAsync();
        }
    }

    public async Task ReportContent(LobbyContentReport report)
    {
        if (state.ReportContent(Context.ConnectionId, report))
        {
            await broadcaster.PublishAsync();
        }
    }

    /// <summary>The cars the host has, for the car picker. Only drivers in the lobby get the list.</summary>
    public async Task<IReadOnlyList<LobbyCarOption>> GetCars() =>
        state.IsJoined(Context.ConnectionId) ? await cars.GetCarsAsync() : Array.Empty<LobbyCarOption>();

    public async Task<IReadOnlyList<string>> GetSkins(string car) =>
        state.IsJoined(Context.ConnectionId) ? await cars.GetSkinsAsync(car) : Array.Empty<string>();

    /// <summary>
    /// The caller picks the car they race. It must be one the host has, with one of its skins: the host is where every
    /// other driver downloads it from. Null when it was taken, otherwise why not.
    /// </summary>
    public async Task<string?> ChooseCar(string car, string? skin)
    {
        if (!state.IsJoined(Context.ConnectionId))
        {
            return "Join the lobby to pick a car.";
        }

        var option = (await cars.GetCarsAsync()).FirstOrDefault(c => string.Equals(c.Car, car, StringComparison.OrdinalIgnoreCase));

        if (option is null)
        {
            return "The host does not have that car.";
        }

        if (!string.IsNullOrWhiteSpace(skin)
            && !(await cars.GetSkinsAsync(option.Car)).Contains(skin, StringComparer.OrdinalIgnoreCase))
        {
            return "The host does not have that skin.";
        }

        var error = state.ChooseCar(Context.ConnectionId, new LobbyCarChoice(option.Car, skin, option.Name));

        if (error is null)
        {
            await broadcaster.PublishAsync();
        }

        return error;
    }

    public async Task MoveToClass(string slotId, string classId)
    {
        if (state.MoveToClass(Context.ConnectionId, slotId, classId))
        {
            await broadcaster.PublishAsync();
        }
    }

    private IPAddress? RemoteAddress()
    {
        var address = Context.GetHttpContext()?.Connection.RemoteIpAddress;
        return address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
    }

    private static string FormatAddress(IPAddress? address) => address?.ToString() ?? "unknown";
}

/// <summary>The live connections, so a kicked driver's connection can be closed from the host's side.</summary>
public sealed class LobbyConnections
{
    private readonly ConcurrentDictionary<string, HubCallerContext> _contexts = new();

    public void Add(HubCallerContext context) => _contexts[context.ConnectionId] = context;

    public void Remove(string connectionId) => _contexts.TryRemove(connectionId, out _);

    public void Abort(string connectionId)
    {
        if (_contexts.TryRemove(connectionId, out var context))
        {
            context.Abort();
        }
    }
}

/// <summary>Sends what changed in the lobby to every joined driver; also used outside a hub call (expiry sweep, closing).</summary>
public sealed class LobbyBroadcaster(LobbyState state, IHubContext<LobbyHub> hub)
{
    public async Task PublishAsync(bool includeSnapshot = true, string? exceptConnectionId = null)
    {
        var group = exceptConnectionId is null
            ? hub.Clients.Group(LobbyProtocol.JoinedGroup)
            : hub.Clients.GroupExcept(LobbyProtocol.JoinedGroup, exceptConnectionId);

        foreach (var message in state.DrainMessages())
        {
            // The newcomer already has these in the history that came with their join result.
            await group.SendAsync(LobbyProtocol.ChatReceived, message);
        }

        if (includeSnapshot)
        {
            await group.SendAsync(LobbyProtocol.LobbyUpdated, state.Snapshot());
        }
    }

    public Task CloseAsync(string reason) => hub.Clients.Group(LobbyProtocol.JoinedGroup).SendAsync(LobbyProtocol.LobbyClosed, reason);
}
