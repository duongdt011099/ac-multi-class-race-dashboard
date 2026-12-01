using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MulticlassRace.Services.Online;

/// <summary>
/// Everything an open lobby knows, held by the host. It has no networking in it: the hub hands it who
/// called and what they asked for, and publishes the snapshot and the chat lines it collected. Every
/// rule of the lobby (who may join, who may kick, how fast one may chat) lives here so it can be tested
/// without a socket.
/// </summary>
public sealed class LobbyState
{
    private sealed class Slot
    {
        public required string SlotId { get; init; }

        public required string PlayerId { get; init; }

        public required string Name { get; set; }

        public required string Address { get; set; }

        public required bool IsHost { get; init; }

        public string? ConnectionId { get; set; }

        public bool IsReady { get; set; }

        public DateTime? DisconnectedUtc { get; set; }

        public DateTime LastChatUtc { get; set; } = DateTime.MinValue;

        public string? ClassId { get; set; }

        /// <summary>SteamID64 the driver's dashboard reported; the race server seats them in their own car by it.</summary>
        public string? SteamId { get; set; }

        /// <summary>The car a person picked from the host's cars; null until they pick one.</summary>
        public LobbyCarChoice? Car { get; set; }

        /// <summary>The host has every file already; a driver starts out needing to check.</summary>
        public LobbyContentStatus Content { get; set; } = LobbyContentStatus.Pending;

        public string DownloadToken { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

        public LobbyDriver ToDriver() => new(SlotId, Name, Address, IsHost, IsReady, ConnectionId is not null, ClassId,
            IsHost ? null : Content, Car);
    }

    private readonly object _gate = new();
    private readonly List<Slot> _slots = new();
    private readonly HashSet<string> _bannedPlayers = new(StringComparer.Ordinal);
    private readonly List<LobbyChatMessage> _history = new();
    private readonly List<LobbyChatMessage> _pending = new();
    private readonly byte[] _hostKey;
    private readonly string _hostAddress;
    private readonly TimeProvider _time;
    private LobbyRaceSettings _settings = new();
    private List<LobbyClass> _classes = new();
    private LobbyRace? _race;
    private LobbyRaceResult? _lastResult;

    public const string DefaultClassColor = "#e10600";

    /// <param name="hostKey">The secret that makes a driver the host.</param>
    /// <param name="hostAddress">What the driver list shows for the host: the lobby's LAN address.</param>
    public LobbyState(string hostKey, string hostAddress, TimeProvider? time = null)
    {
        _hostKey = Encoding.UTF8.GetBytes(hostKey);
        _hostAddress = hostAddress;
        _time = time ?? TimeProvider.System;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public LobbySnapshot Snapshot()
    {
        lock (_gate)
        {
            return BuildSnapshot();
        }
    }

    public IReadOnlyList<LobbyChatMessage> ChatHistory()
    {
        lock (_gate)
        {
            return _history.ToList();
        }
    }

    /// <summary>Chat lines (system ones included) written since the last call, for the hub to broadcast.</summary>
    public IReadOnlyList<LobbyChatMessage> DrainMessages()
    {
        lock (_gate)
        {
            var messages = _pending.ToList();
            _pending.Clear();
            return messages;
        }
    }

    public string? SlotIdOf(string connectionId)
    {
        lock (_gate)
        {
            return FindByConnection(connectionId)?.SlotId;
        }
    }

    public bool IsHostConnection(string connectionId)
    {
        lock (_gate)
        {
            return FindByConnection(connectionId)?.IsHost == true;
        }
    }

    public bool IsJoined(string connectionId)
    {
        lock (_gate)
        {
            return FindByConnection(connectionId) is not null;
        }
    }

    /// <summary>
    /// Lets a driver in, or back in: joining with the player id of a place that is still held reclaims it,
    /// ready state and all. Anything else gets a reason it can show the driver.
    /// </summary>
    public LobbyJoinResult Join(LobbyJoinRequest request, string connectionId, string address)
    {
        if (request.ProtocolVersion != LobbyProtocol.Version)
        {
            return LobbyJoinResult.Rejected("This lobby runs a different version of the dashboard. Everyone needs the same version to race together.");
        }

        if (string.IsNullOrWhiteSpace(request.PlayerId) || request.PlayerId.Length > 64)
        {
            return LobbyJoinResult.Rejected("The lobby could not identify this dashboard.");
        }

        var name = OnlineNickname.Normalize(request.Name);

        if (OnlineNickname.Validate(name) is { } nameError)
        {
            return LobbyJoinResult.Rejected(nameError);
        }

        var wantsHost = request.HostKey is not null;

        if (wantsHost && !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(request.HostKey!), _hostKey))
        {
            return LobbyJoinResult.Rejected("Only the dashboard that created this lobby can host it.");
        }

        lock (_gate)
        {
            if (_bannedPlayers.Contains(request.PlayerId))
            {
                return LobbyJoinResult.Rejected("You were kicked from this lobby.");
            }

            var existing = _slots.FirstOrDefault(s => s.PlayerId == request.PlayerId);

            if (existing is not null && existing.IsHost != wantsHost)
            {
                return LobbyJoinResult.Rejected("The lobby could not identify this dashboard.");
            }

            if (_slots.Any(s => s != existing && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return LobbyJoinResult.Rejected($"The nickname \"{name}\" is already taken in this lobby. Pick another one.");
            }

            if (existing is not null)
            {
                // A reconnect. The old connection may not have been noticed as gone yet; the new one wins.
                existing.ConnectionId = connectionId;
                existing.DisconnectedUtc = null;
                existing.SteamId = SafeSteamId(request.SteamId) ?? existing.SteamId;
                existing.Address = existing.IsHost ? _hostAddress : address;

                if (existing.Name != name)
                {
                    AddSystemMessage($"{existing.Name} is now {name}.");
                    existing.Name = name;
                }

                return Accepted(existing);
            }

            if (wantsHost && _slots.Any(s => s.IsHost))
            {
                return LobbyJoinResult.Rejected("This lobby already has a host.");
            }

            if (_slots.Count >= LobbyProtocol.MaxDrivers)
            {
                return LobbyJoinResult.Rejected($"The lobby is full ({LobbyProtocol.MaxDrivers} drivers).");
            }

            var slot = new Slot
            {
                SlotId = Guid.NewGuid().ToString("N"),
                PlayerId = request.PlayerId,
                Name = name,
                Address = wantsHost ? _hostAddress : address,
                IsHost = wantsHost,
                ConnectionId = connectionId,
                ClassId = LeastFullClass(),
                SteamId = SafeSteamId(request.SteamId)
            };

            // The host always heads the list.
            if (wantsHost)
            {
                _slots.Insert(0, slot);
                AddSystemMessage($"{name} opened the lobby.");
            }
            else
            {
                _slots.Add(slot);
                AddSystemMessage($"{name} joined the lobby.");
            }

            return Accepted(slot);
        }
    }

    /// <summary>The driver left on purpose: their place goes at once.</summary>
    public bool Leave(string connectionId)
    {
        lock (_gate)
        {
            var slot = FindByConnection(connectionId);

            if (slot is null)
            {
                return false;
            }

            _slots.Remove(slot);
            AddSystemMessage($"{slot.Name} left the lobby.", LobbyChatTone.Left);
            return true;
        }
    }

    /// <summary>The connection dropped: the place is held for <see cref="LobbyProtocol.ReconnectGrace"/>.</summary>
    public bool Disconnected(string connectionId)
    {
        lock (_gate)
        {
            var slot = FindByConnection(connectionId);

            if (slot is null)
            {
                return false;
            }

            slot.ConnectionId = null;
            slot.DisconnectedUtc = Now;
            return true;
        }
    }

    /// <summary>Frees the places of drivers who did not come back in time. True when anyone was removed.</summary>
    public bool RemoveExpired()
    {
        lock (_gate)
        {
            var cutoff = Now - LobbyProtocol.ReconnectGrace;
            var expired = _slots.Where(s => s.DisconnectedUtc is { } at && at <= cutoff).ToList();

            foreach (var slot in expired)
            {
                _slots.Remove(slot);
                AddSystemMessage($"{slot.Name} lost connection and left the lobby.", LobbyChatTone.Left);
            }

            return expired.Count > 0;
        }
    }

    /// <summary>The host has no ready state: they start the race. True when the state changed.</summary>
    public bool SetReady(string connectionId, bool ready)
    {
        lock (_gate)
        {
            var slot = FindByConnection(connectionId);

            if (slot is null || slot.IsHost || slot.IsReady == ready || _race is not null)
            {
                return false;
            }

            // A driver without a car, or without the race's files, cannot race; ready only once both are sorted.
            if (ready && (slot.Car is null || slot.Content.State != ContentSyncState.Ready))
            {
                return false;
            }

            slot.IsReady = ready;
            AddSystemMessage(ready ? $"{slot.Name} is ready." : $"{slot.Name} is not ready.", ready ? LobbyChatTone.Ready : LobbyChatTone.NotReady);
            return true;
        }
    }

    /// <summary>Null when the message was accepted, otherwise why it was not.</summary>
    public string? Chat(string connectionId, string? text)
    {
        var value = (text ?? string.Empty).Trim();

        if (value.Length == 0)
        {
            return "Type a message first.";
        }

        if (value.Length > LobbyProtocol.ChatMaxLength)
        {
            return $"A message is at most {LobbyProtocol.ChatMaxLength} characters long.";
        }

        lock (_gate)
        {
            var slot = FindByConnection(connectionId);

            if (slot is null)
            {
                return "Join the lobby to chat.";
            }

            var now = Now;

            if (now - slot.LastChatUtc < LobbyProtocol.ChatInterval)
            {
                return "Slow down a little.";
            }

            slot.LastChatUtc = now;
            Add(new LobbyChatMessage(Guid.NewGuid(), LobbyChatKind.Player, slot.SlotId, slot.Name, value, now));
            return null;
        }
    }

    /// <summary>
    /// Removes a driver and keeps them out for the rest of the lobby. Returns the connection to close, or
    /// null when the caller is not the host or the place does not exist.
    /// </summary>
    public KickOutcome? Kick(string callerConnectionId, string slotId)
    {
        lock (_gate)
        {
            var caller = FindByConnection(callerConnectionId);
            var target = _slots.FirstOrDefault(s => s.SlotId == slotId);

            if (caller is not { IsHost: true } || target is null || target.IsHost)
            {
                return null;
            }

            _slots.Remove(target);
            _bannedPlayers.Add(target.PlayerId);
            AddSystemMessage($"{target.Name} was kicked by the host.", LobbyChatTone.Left);
            return new KickOutcome(target.ConnectionId);
        }
    }

    /// <summary>Only the host sets up the race. True when the settings were taken.</summary>
    public bool UpdateSettings(string callerConnectionId, LobbyRaceSettings settings)
    {
        lock (_gate)
        {
            if (FindByConnection(callerConnectionId) is not { IsHost: true } || _race is not null)
            {
                return false;
            }

            // No chat line for this: the host tweaks settings often and everyone sees them change anyway.
            var before = ContentItemsLocked();
            _settings = Sanitize(settings);
            RecheckContentIfChanged(before);
            return true;
        }
    }

    /// <summary>
    /// A person picks the car they race, from the cars the host has (the hub checks that against the host's game folder
    /// before it gets here). Everyone else then needs that car too. Null when it was taken, otherwise why not.
    /// </summary>
    public string? ChooseCar(string connectionId, LobbyCarChoice? choice)
    {
        if (choice is null || !LobbyContentRules.IsSafeId(choice.Car))
        {
            return "Pick a car.";
        }

        if (choice.Skin is { Length: > 0 } skin && !LobbyContentRules.IsSafeId(skin))
        {
            return "That skin cannot be used.";
        }

        lock (_gate)
        {
            var slot = FindByConnection(connectionId);

            if (slot is null)
            {
                return "Join the lobby to pick a car.";
            }

            if (_race is not null)
            {
                return "The race is on. Pick another car once it is over.";
            }

            var picked = new LobbyCarChoice(choice.Car, string.IsNullOrWhiteSpace(choice.Skin) ? null : choice.Skin, Clip(choice.CarName, 128));

            if (picked == slot.Car)
            {
                return null;
            }

            var before = ContentItemsLocked();
            var changedCar = !string.Equals(slot.Car?.Car, picked.Car, StringComparison.OrdinalIgnoreCase);
            slot.Car = picked;
            RecheckContentIfChanged(before);

            if (changedCar)
            {
                AddSystemMessage($"{slot.Name} picked the {picked.CarName ?? picked.Car}.");
            }

            return null;
        }
    }

    /// <summary>Everything a driver needs on their PC to race: the track and every car on the grid.</summary>
    public IReadOnlyList<LobbyContentItem> ContentItems()
    {
        lock (_gate)
        {
            return ContentItemsLocked();
        }
    }

    /// <summary>Whether the host serves this folder: only what the current race needs.</summary>
    public bool IsContentNeeded(string? kind, string? id)
    {
        lock (_gate)
        {
            return ContentItemsLocked().Any(i => i.Kind == kind && string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    private IReadOnlyList<LobbyContentItem> ContentItemsLocked()
    {
        var items = new List<LobbyContentItem>();

        if (!string.IsNullOrWhiteSpace(_settings.TrackId))
        {
            items.Add(new LobbyContentItem(LobbyContentRules.TracksFolder, _settings.TrackId, _settings.TrackName));
        }

        items.AddRange(_slots
            .Select(s => s.Car)
            .OfType<LobbyCarChoice>()
            .GroupBy(c => c.Car, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LobbyContentItem(LobbyContentRules.CarsFolder, g.First().Car, g.First().CarName)));

        return items;
    }

    private string ContentKeyLocked() => LobbyContentItem.KeyOf(ContentItemsLocked());

    /// <summary>
    /// Files the race did not need before means every driver checks again, and nobody is ready until they have them.
    /// Something no longer needed (a driver left with their car) changes nothing for anyone.
    /// </summary>
    private void RecheckContentIfChanged(IReadOnlyList<LobbyContentItem> before)
    {
        var had = before.Select(i => LobbyContentItem.KeyOf(new[] { i })).ToHashSet(StringComparer.Ordinal);

        if (ContentItemsLocked().All(i => had.Contains(LobbyContentItem.KeyOf(new[] { i }))))
        {
            return;
        }

        foreach (var slot in _slots.Where(s => !s.IsHost))
        {
            slot.Content = LobbyContentStatus.Pending;
            slot.IsReady = false;
        }
    }

    /// <summary>Only drivers in the lobby may fetch files from the host.</summary>
    public bool IsDownloadAllowed(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var presented = Encoding.UTF8.GetBytes(token);

        lock (_gate)
        {
            return _slots.Any(s => !s.IsHost && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(s.DownloadToken), presented));
        }
    }

    /// <summary>
    /// A driver's download progress. Reports about another track than the current one are stale and ignored; a
    /// driver whose files are no longer complete stops being ready. True when anything changed.
    /// </summary>
    public bool ReportContent(string connectionId, LobbyContentReport? report)
    {
        if (report is null)
        {
            return false;
        }

        lock (_gate)
        {
            var slot = FindByConnection(connectionId);

            if (slot is null || slot.IsHost || report.ContentKey != ContentKeyLocked())
            {
                return false;
            }

            var total = Math.Max(0, report.TotalBytes);
            var status = new LobbyContentStatus(report.State, Math.Clamp(report.DoneBytes, 0, total), total,
                report.State == ContentSyncState.Failed ? Clip(report.Error, 200) ?? "The download failed." : null);

            if (status == slot.Content)
            {
                return false;
            }

            slot.Content = status;

            if (status.State != ContentSyncState.Ready)
            {
                slot.IsReady = false;
            }

            return true;
        }
    }

    /// <summary>
    /// Only the host sets up the classes. Drivers whose class is gone are moved to the emptiest class that
    /// is left, so nobody ends up in a class that no longer exists. True when the classes were taken.
    /// </summary>
    public bool UpdateClasses(string callerConnectionId, IEnumerable<LobbyClass>? classes)
    {
        lock (_gate)
        {
            if (FindByConnection(callerConnectionId) is not { IsHost: true } || _race is not null)
            {
                return false;
            }

            _classes = SanitizeClasses(classes);

            foreach (var slot in _slots.Where(s => s.ClassId is null || _classes.All(c => c.ClassId != s.ClassId)))
            {
                slot.ClassId = LeastFullClass();
            }

            return true;
        }
    }

    /// <summary>A driver moves themselves to another class; the host can move anyone. True when the driver changed class.</summary>
    public bool MoveToClass(string callerConnectionId, string slotId, string classId) =>
        MoveDriver(callerConnectionId, slotId, classId, beforeSlotId: null);

    /// <summary>
    /// Puts a driver in a class, at a place on its grid: in front of <paramref name="beforeSlotId"/> when moving up,
    /// behind it when moving down (as dragging in Quick Race does), or at the end of the class when null. Only the
    /// host places anyone; a driver may only change their own class. True when anything moved.
    /// </summary>
    public bool MoveDriver(string callerConnectionId, string slotId, string classId, string? beforeSlotId)
    {
        lock (_gate)
        {
            var caller = FindByConnection(callerConnectionId);
            var target = _slots.FirstOrDefault(s => s.SlotId == slotId);

            if (caller is null || target is null || _race is not null || _classes.All(c => c.ClassId != classId) || beforeSlotId == slotId)
            {
                return false;
            }

            if (caller != target && !caller.IsHost)
            {
                return false;
            }

            var before = caller.IsHost && beforeSlotId is not null ? _slots.FirstOrDefault(s => s.SlotId == beforeSlotId) : null;

            if (before is not null && before.ClassId != classId)
            {
                return false;
            }

            if (before is null && target.ClassId == classId)
            {
                return false;
            }

            // The original index of the row it was dropped on: moving up lands in front of it, moving down
            // (the list is one shorter by then) right behind it.
            var index = before is null ? -1 : _slots.IndexOf(before);
            _slots.Remove(target);
            target.ClassId = classId;

            if (index < 0)
            {
                _slots.Add(target);
            }
            else
            {
                _slots.Insert(Math.Min(index, _slots.Count), target);
            }

            return true;
        }
    }

    /// <summary>
    /// Why the host cannot start the race yet, or null when they can: a track, a car and a class for everyone, and
    /// every other driver connected, with the race's files and ready.
    /// </summary>
    public string? WhyNotStart()
    {
        lock (_gate)
        {
            return WhyNotStartLocked();
        }
    }

    private string? WhyNotStartLocked() => LobbyRaceRules.WhyNotStart(BuildSnapshot());

    /// <summary>
    /// The host presses Start: the grid is fixed (everyone in the lobby now) and nothing about it can change until the
    /// race is over. The race's id when it is starting, otherwise why not.
    /// </summary>
    public LobbyRaceBegin BeginRace(string callerConnectionId)
    {
        lock (_gate)
        {
            if (FindByConnection(callerConnectionId) is not { IsHost: true })
            {
                return new LobbyRaceBegin(null, "Only the host starts the race.");
            }

            if (WhyNotStartLocked() is { } reason)
            {
                return new LobbyRaceBegin(null, reason);
            }

            _race = new LobbyRace(Guid.NewGuid().ToString("N"), LobbyRacePhase.Starting, _slots.Select(s => s.SlotId).ToList());
            AddSystemMessage("The host is starting the race...");
            return new LobbyRaceBegin(_race.RaceId, null);
        }
    }

    /// <summary>The race server is up: every driver on the grid now joins it. True when it was the race being started.</summary>
    public bool RaceStarted(string callerConnectionId, string raceId, int tcpPort, int httpPort, string password)
    {
        lock (_gate)
        {
            if (FindByConnection(callerConnectionId) is not { IsHost: true } || _race is not { Phase: LobbyRacePhase.Starting } race
                || race.RaceId != raceId || tcpPort is <= 0 or > 65535 || httpPort is <= 0 or > 65535)
            {
                return false;
            }

            _race = race with { Phase = LobbyRacePhase.Running, TcpPort = tcpPort, HttpPort = httpPort, Password = Clip(password, 64) };
            AddSystemMessage("The race is on. Assetto Corsa is starting...", LobbyChatTone.Ready);
            return true;
        }
    }

    /// <summary>
    /// The race is over (or never got going): back to the lobby, where everyone gets ready again for the next one.
    /// <paramref name="problem"/> is why it stopped, when it did not end normally. True when a race was on.
    /// </summary>
    public bool EndRace(string callerConnectionId, string? problem)
    {
        lock (_gate)
        {
            if (FindByConnection(callerConnectionId) is not { IsHost: true } || _race is null)
            {
                return false;
            }

            _race = null;

            foreach (var slot in _slots.Where(s => !s.IsHost))
            {
                slot.IsReady = false;
            }

            AddSystemMessage(Clip(problem, 200) is { } why ? $"The race could not go on: {why}" : "The race is over. Back to the lobby.", LobbyChatTone.Left);
            return true;
        }
    }

    /// <summary>
    /// Host only: the result of the race, read from the race server's files. Everyone's dashboard keeps it in its
    /// history. True when it was taken.
    /// </summary>
    public bool ShareResult(string callerConnectionId, LobbyRaceResult? result)
    {
        lock (_gate)
        {
            if (FindByConnection(callerConnectionId) is not { IsHost: true } || result is null || result.Rows is not { Count: > 0 }
                || string.IsNullOrWhiteSpace(result.ResultId) || result.ResultId == _lastResult?.ResultId)
            {
                return false;
            }

            var rows = result.Rows
                .Take(LobbyProtocol.MaxDrivers)
                .Select(r => r with
                {
                    Name = Clip(r.Name, 40) ?? "Driver",
                    SteamId = SafeSteamId(r.SteamId),
                    Car = Clip(r.Car, 80) ?? string.Empty,
                    Skin = Clip(r.Skin, 80),
                    CarName = Clip(r.CarName, 80),
                    ClassName = Clip(r.ClassName, 40) ?? string.Empty,
                    ClassColor = SafeColor(r.ClassColor)
                })
                .ToList();

            _lastResult = result with
            {
                ResultId = Clip(result.ResultId, 64)!,
                TrackName = Clip(result.TrackName, 80),
                LayoutName = Clip(result.LayoutName, 80),
                Rows = rows
            };

            AddSystemMessage($"The results are in: {rows[0].Name} won.", LobbyChatTone.Ready);
            return true;
        }
    }

    /// <summary>The cars of the race in grid order: class by class, in the order each class lists its drivers.</summary>
    public IReadOnlyList<LobbyRaceEntry> RaceEntries()
    {
        lock (_gate)
        {
            var onGrid = _race?.SlotIds.ToHashSet() ?? _slots.Select(s => s.SlotId).ToHashSet();

            return _classes
                .SelectMany(c => _slots.Where(s => s.ClassId == c.ClassId).Select(s => (Slot: s, Class: c)))
                .Where(x => onGrid.Contains(x.Slot.SlotId) && x.Slot.Car is not null)
                .Select(x => new LobbyRaceEntry(x.Slot.SlotId, x.Slot.Name, x.Slot.Car!.Car, x.Slot.Car.Skin, x.Class.Name, x.Slot.SteamId))
                .ToList();
        }
    }

    /// <summary>A SteamID64 is 17 digits; anything else is dropped.</summary>
    private static string? SafeSteamId(string? value) =>
        value is { Length: 17 } id && id.All(char.IsAsciiDigit) ? id : null;

    private Slot? FindByConnection(string connectionId) => _slots.FirstOrDefault(s => s.ConnectionId == connectionId);

    /// <summary>Where a newcomer (or a driver whose class was removed) goes: the class with the fewest drivers.</summary>
    private string? LeastFullClass() => _classes
        .OrderBy(c => _slots.Count(s => s.ClassId == c.ClassId))
        .FirstOrDefault()?.ClassId;

    private LobbySnapshot BuildSnapshot() =>
        new(_slots.Select(s => s.ToDriver()).ToList(), Copy(_settings), _classes.ToList(), ContentItemsLocked().ToList(), _race, _lastResult);

    private LobbyJoinResult Accepted(Slot slot) =>
        new(true, null, slot.SlotId, BuildSnapshot(), _history.ToList(), slot.IsHost ? null : slot.DownloadToken);

    private static readonly Regex ColorPattern = new("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant);

    /// <summary>Valid colour for a page style, or the default red.</summary>
    public static string SafeColor(string? color) =>
        color is not null && ColorPattern.IsMatch(color) ? color : DefaultClassColor;

    /// <summary>Blank names dropped, names trimmed and kept unique, ids made unique, colours checked, at most <see cref="LobbyProtocol.MaxClasses"/>.</summary>
    internal static List<LobbyClass> SanitizeClasses(IEnumerable<LobbyClass>? classes)
    {
        var result = new List<LobbyClass>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in classes ?? Enumerable.Empty<LobbyClass>())
        {
            var name = (item?.Name ?? string.Empty).Trim();

            if (name.Length > LobbyProtocol.ClassNameMaxLength)
            {
                name = name[..LobbyProtocol.ClassNameMaxLength].TrimEnd();
            }

            if (name.Length == 0 || !names.Add(name))
            {
                continue;
            }

            var id = item!.ClassId;

            if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || !ids.Add(id))
            {
                id = Guid.NewGuid().ToString("N");
                ids.Add(id);
            }

            result.Add(new LobbyClass(id, name, SafeColor(item.Color)));

            if (result.Count == LobbyProtocol.MaxClasses)
            {
                break;
            }
        }

        return result;
    }

    private void AddSystemMessage(string text, LobbyChatTone tone = LobbyChatTone.Info) =>
        Add(new LobbyChatMessage(Guid.NewGuid(), LobbyChatKind.System, null, null, text, Now, tone));

    private void Add(LobbyChatMessage message)
    {
        _history.Add(message);

        if (_history.Count > LobbyProtocol.ChatHistoryLimit)
        {
            _history.RemoveRange(0, _history.Count - LobbyProtocol.ChatHistoryLimit);
        }

        _pending.Add(message);
    }

    private static string? Clip(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];

    /// <summary>The host is trusted, but what goes out to everyone is still kept to sane sizes and ranges.</summary>
    private static LobbyRaceSettings Sanitize(LobbyRaceSettings s) => new()
    {
        TrackId = Clip(s.TrackId, 128),
        TrackName = Clip(s.TrackName, 128),
        LayoutId = Clip(s.LayoutId, 128),
        LayoutName = Clip(s.LayoutName, 128),
        NumberOfLaps = s.NumberOfLaps is { } laps ? Math.Clamp(laps, 1, 999) : null,
        TimedRaceMinutes = s.TimedRaceMinutes is > 0 ? Math.Clamp(s.TimedRaceMinutes.Value, 1, 24 * 60) : null,
        QualifyingEnabled = s.QualifyingEnabled,
        QualifyingMinutes = Math.Clamp(s.QualifyingMinutes, 1, 240),
        Weather = Clip(s.Weather, 64) ?? MulticlassRace.ViewModels.SessionConditionOptions.DefaultWeather,
        SunAngle = double.IsFinite(s.SunAngle) ? Math.Clamp(s.SunAngle, -90, 90) : MulticlassRace.ViewModels.SessionConditionOptions.DefaultSunAngle,
        Penalties = s.Penalties
    };

    private static LobbyRaceSettings Copy(LobbyRaceSettings s) => Sanitize(s);

}

/// <param name="ConnectionId">The kicked driver's live connection; null when they were already disconnected.</param>
public sealed record KickOutcome(string? ConnectionId);
