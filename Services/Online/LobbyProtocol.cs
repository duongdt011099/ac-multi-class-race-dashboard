namespace MulticlassRace.Services.Online;

/// <summary>
/// The wire contract of an online lobby. The host's dashboard runs the lobby (a SignalR hub on its own
/// small server) and every driver, the host included, talks to it with the same client. Both ends must
/// agree on <see cref="Version"/>: a dashboard of another version is turned away at the door, because a
/// lobby that half understands its drivers is worse than one that says so.
/// </summary>
public static class LobbyProtocol
{
    /// <summary>Raise when any message or record below changes shape.</summary>
    public const int Version = 10;

    /// <summary>TCP port the lobby listens on. The host network check opens exactly this port.</summary>
    public const int DefaultPort = 9650;

    public const string HubPath = "/lobby";

    /// <summary>The group every accepted driver is in; only they hear what the lobby says.</summary>
    public const string JoinedGroup = "joined";

    public const int MaxDrivers = 24;

    public const int MaxClasses = 8;

    public const int ClassNameMaxLength = 32;

    public const int ChatMaxLength = 200;

    /// <summary>How much chat the host keeps, so a driver who joins late still sees the conversation.</summary>
    public const int ChatHistoryLimit = 100;

    /// <summary>A driver may send at most one chat message in this window.</summary>
    public static readonly TimeSpan ChatInterval = TimeSpan.FromSeconds(1);

    /// <summary>How long a dropped driver keeps their place (and ready state) while they reconnect.</summary>
    public static readonly TimeSpan ReconnectGrace = TimeSpan.FromSeconds(30);

    // Messages the lobby sends to the drivers.
    public const string LobbyUpdated = nameof(LobbyUpdated);
    public const string ChatReceived = nameof(ChatReceived);
    public const string Kicked = nameof(Kicked);
    public const string LobbyClosed = nameof(LobbyClosed);
}

/// <summary>
/// A place in the lobby. <see cref="SlotId"/> is public and is what the host kicks by; the player id a
/// driver joined with stays on the host, so nobody can take over someone else's place by copying it.
/// </summary>
public sealed record LobbyDriver(
    string SlotId,
    string Name,
    string Address,
    bool IsHost,
    bool IsReady,
    bool IsConnected,
    string? ClassId = null,
    LobbyContentStatus? Content = null,
    LobbyCarChoice? Car = null)
{
    /// <summary>The car the driver picked; null until they pick one.</summary>
    public string? CarId => Car?.Car;

    public string? SkinId => Car?.Skin;

    public string? CarName => Car is null ? null : Car.CarName ?? Car.Car;
}

/// <summary>
/// The car a person races, picked from the host's cars (a folder name under content\cars) with one of the skins the
/// host has for it. Every other driver downloads it from the host if they do not have it.
/// </summary>
public sealed record LobbyCarChoice(string Car, string? Skin = null, string? CarName = null);

/// <summary>A car the host has and drivers can pick, for the car picker.</summary>
public sealed record LobbyCarOption(string Car, string Name);

/// <summary>
/// A class of the race. Only the host sets the classes up; every driver picks which one they race in
/// (and the host can move anyone). <see cref="Color"/> is always #rrggbb: the lobby checks it, because it
/// ends up in every driver's page as a style.
/// </summary>
public sealed record LobbyClass(string ClassId, string Name, string Color);

/// <summary>
/// The race the host has set up. Track and layout travel with their display names, because a driver may
/// not have the track installed and still needs to read what it is.
/// </summary>
public sealed class LobbyRaceSettings
{
    public string? TrackId { get; set; }

    public string? TrackName { get; set; }

    public string? LayoutId { get; set; }

    public string? LayoutName { get; set; }

    public int? NumberOfLaps { get; set; } = 10;

    /// <summary>Race length in minutes for a timed race; null for a lap-limited race.</summary>
    public int? TimedRaceMinutes { get; set; }

    public bool QualifyingEnabled { get; set; }

    public int QualifyingMinutes { get; set; } = 20;

    public string Weather { get; set; } = MulticlassRace.ViewModels.SessionConditionOptions.DefaultWeather;

    public double SunAngle { get; set; } = MulticlassRace.ViewModels.SessionConditionOptions.DefaultSunAngle;

    public bool Penalties { get; set; } = true;
}

/// <param name="Content">Everything the race needs on each PC: the track and the cars the drivers picked.</param>
public sealed record LobbySnapshot(
    IReadOnlyList<LobbyDriver> Drivers,
    LobbyRaceSettings Settings,
    IReadOnlyList<LobbyClass>? Classes = null,
    IReadOnlyList<LobbyContentItem>? Content = null,
    LobbyRace? Race = null,
    LobbyRaceResult? LastResult = null)
{
    public IReadOnlyList<LobbyClass> ClassList => Classes ?? Array.Empty<LobbyClass>();

    public IReadOnlyList<LobbyContentItem> ContentList => Content ?? Array.Empty<LobbyContentItem>();

    public string ContentKey => LobbyContentItem.KeyOf(ContentList);
}

public enum LobbyChatKind
{
    Player,

    /// <summary>Written by the lobby itself: joins, leaves, kicks, ready changes, settings changes.</summary>
    System
}

/// <summary>A chat line. The sender's name is filled in by the lobby, never taken from the sender.</summary>
public sealed record LobbyChatMessage(
    Guid Id,
    LobbyChatKind Kind,
    string? SenderSlotId,
    string? SenderName,
    string Text,
    DateTime SentUtc,
    LobbyChatTone Tone = LobbyChatTone.Info);

/// <summary>How a lobby message (<see cref="LobbyChatKind.System"/>) is shown: ready in green, not ready in grey, leaving in italics.</summary>
public enum LobbyChatTone
{
    Info,
    Ready,
    NotReady,

    /// <summary>A driver left, lost connection or was kicked.</summary>
    Left
}

/// <param name="PlayerId">A secret the driver's dashboard keeps; joining again with it reclaims the same place.</param>
/// <param name="HostKey">Only the host's own dashboard knows it; it makes that driver the host.</param>
/// <param name="SteamId">The driver's Steam ID (SteamID64), when Steam is signed in: the race server puts them in their own car by it.</param>
public sealed record LobbyJoinRequest(string Name, string PlayerId, int ProtocolVersion, string? HostKey = null, string? SteamId = null);

/// <param name="DownloadToken">Lets this driver (and only drivers in the lobby) fetch the race's files from the host.</param>
public sealed record LobbyJoinResult(
    bool Accepted,
    string? Error,
    string? SlotId,
    LobbySnapshot? Snapshot,
    IReadOnlyList<LobbyChatMessage>? ChatHistory,
    string? DownloadToken = null)
{
    public static LobbyJoinResult Rejected(string error) => new(false, error, null, null, null);
}

public enum LobbyRacePhase
{
    /// <summary>The host is starting the race server.</summary>
    Starting,

    /// <summary>The race server is up; every driver on <see cref="LobbyRace.SlotIds"/> joins it.</summary>
    Running
}

/// <summary>
/// The race the host started from the lobby, on Assetto Corsa's own server (acServer) on the host's PC. Drivers reach
/// it at the host's address; <see cref="Password"/> keeps it to the people in the lobby.
/// </summary>
/// <param name="SlotIds">The drivers on the grid: everyone in the lobby when the host pressed Start.</param>
public sealed record LobbyRace(
    string RaceId,
    LobbyRacePhase Phase,
    IReadOnlyList<string> SlotIds,
    int TcpPort = 0,
    int HttpPort = 0,
    string? Password = null);

/// <summary>The answer to the host's Start: the race's id, or why it cannot start.</summary>
public sealed record LobbyRaceBegin(string? RaceId, string? Error);

/// <summary>A car on the race server's entry list, in grid order. Only the host builds these.</summary>
public sealed record LobbyRaceEntry(string SlotId, string Name, string Car, string? Skin, string? ClassName, string? SteamId);

/// <summary>
/// The result of the lobby's last race, read by the host from the race server's result files and shared with
/// everyone, so each driver's dashboard keeps it in its own history.
/// </summary>
public sealed record LobbyRaceResult(
    string ResultId,
    DateTime FinishedUtc,
    string? TrackName,
    string? LayoutName,
    IReadOnlyList<LobbyResultRow> Rows);

/// <summary>One car of a race result, in finishing order.</summary>
/// <param name="TotalTimeMs">Race time to the flag; 0 when the car did not finish.</param>
/// <param name="QualifyingPosition">Overall qualifying position when the race had qualifying and the car set a time.</param>
public sealed record LobbyResultRow(
    int Position,
    int ClassPosition,
    string Name,
    string? SteamId,
    string Car,
    string? Skin,
    string ClassName,
    string ClassColor,
    int Laps,
    int BestLapMs,
    long TotalTimeMs,
    int? QualifyingPosition = null,
    int? QualifyingTimeMs = null,
    string? CarName = null);

public static class LobbyRaceRules
{
    /// <summary>
    /// Why the host cannot start the race yet, or null when they can: a track, a car and a class for everyone, and
    /// every other driver connected, with the race's files and ready. The lobby decides by this; the page shows it.
    /// </summary>
    public static string? WhyNotStart(LobbySnapshot snapshot)
    {
        if (snapshot.Race is not null)
        {
            return "The race is already on.";
        }

        if (string.IsNullOrWhiteSpace(snapshot.Settings.TrackId))
        {
            return "Pick a track first.";
        }

        if (snapshot.Drivers.FirstOrDefault(d => d.Car is null) is { } carless)
        {
            return carless.IsHost ? "Choose your car first." : $"{carless.Name} has not chosen a car yet.";
        }

        if (snapshot.Drivers.FirstOrDefault(d => d.ClassId is null || snapshot.ClassList.All(c => c.ClassId != d.ClassId)) is { } classless)
        {
            return $"{classless.Name} is not in a class.";
        }

        foreach (var driver in snapshot.Drivers.Where(d => !d.IsHost))
        {
            if (!driver.IsConnected)
            {
                return $"{driver.Name} is reconnecting.";
            }

            if (driver.Content is not { State: ContentSyncState.Ready })
            {
                return $"{driver.Name} is still getting the race's files.";
            }

            if (!driver.IsReady)
            {
                return $"{driver.Name} is not ready.";
            }
        }

        return null;
    }
}
