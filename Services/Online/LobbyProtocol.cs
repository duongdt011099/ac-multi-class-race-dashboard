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
    public const int Version = 7;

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
    LobbyAiDetails? Ai = null,
    LobbyCarChoice? Car = null)
{
    /// <summary>An AI driver the host added; not a person, never connects.</summary>
    public bool IsAi => Ai is not null;

    /// <summary>The car on the grid: the AI's, or the one a person picked (null until they pick one).</summary>
    public string? CarId => Ai?.Car ?? Car?.Car;

    public string? SkinId => Ai is not null ? Ai.Skin : Car?.Skin;

    public string? CarName => Ai is not null ? Ai.CarName ?? Ai.Car : Car is null ? null : Car.CarName ?? Car.Car;
}

/// <summary>
/// The car a person races, picked from the host's cars (a folder name under content\cars) with one of the skins the
/// host has for it. Every driver downloads it from the host, like the AI cars.
/// </summary>
public sealed record LobbyCarChoice(string Car, string? Skin = null, string? CarName = null);

/// <summary>A car the host has and drivers can pick, for the car picker.</summary>
public sealed record LobbyCarOption(string Car, string Name);

/// <summary>
/// The car and skill of an AI driver, as the host picked them with the Quick Race driver picker. The car is a folder
/// name under content\cars; every driver downloads it from the host before they can get ready.
/// </summary>
public sealed record LobbyAiDetails(
    string Car,
    string? Skin = null,
    string? CarName = null,
    string? TeamName = null,
    string? Nationality = null,
    int? Strength = null,
    int? StrengthMax = null,
    int? Aggression = null,
    int? AggressionMax = null,
    Guid? SourceDriverId = null);

/// <summary>An AI driver to add or change: the name it races under and its details.</summary>
public sealed record LobbyAiDriver(string Name, LobbyAiDetails Details);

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

/// <param name="Content">Everything the race needs on each PC: the track and the cars of the AI drivers.</param>
public sealed record LobbySnapshot(
    IReadOnlyList<LobbyDriver> Drivers,
    LobbyRaceSettings Settings,
    IReadOnlyList<LobbyClass>? Classes = null,
    IReadOnlyList<LobbyContentItem>? Content = null)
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
public sealed record LobbyJoinRequest(string Name, string PlayerId, int ProtocolVersion, string? HostKey = null);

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
