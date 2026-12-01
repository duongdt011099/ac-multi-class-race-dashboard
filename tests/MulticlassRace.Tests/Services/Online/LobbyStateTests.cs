using MulticlassRace.Services.Online;

namespace MulticlassRace.Tests.Services.Online;

public class LobbyStateTests
{
    private const string HostKey = "host-secret";

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly ManualTime time = new();

    private LobbyState NewLobby() => new(HostKey, "192.168.1.10", time);

    private static LobbyJoinRequest Guest(string name, string player) => new(name, player, LobbyProtocol.Version);

    /// <summary>A lobby with its host already in, as it is right after Create lobby.</summary>
    private LobbyState HostedLobby()
    {
        var lobby = NewLobby();
        Assert.True(lobby.Join(new LobbyJoinRequest("Hosty", "p-host", LobbyProtocol.Version, HostKey), "c-host", "127.0.0.1").Accepted);
        lobby.DrainMessages();
        return lobby;
    }

    [Fact]
    public void Host_IsListedFirst_WithTheLobbyAddressRatherThanLoopback()
    {
        var lobby = HostedLobby();
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "192.168.1.22");

        var drivers = lobby.Snapshot().Drivers;

        Assert.Equal(new[] { "Hosty", "Bob" }, drivers.Select(d => d.Name));
        Assert.True(drivers[0].IsHost);
        Assert.Equal("192.168.1.10", drivers[0].Address);
        Assert.Equal("192.168.1.22", drivers[1].Address);
    }

    [Fact]
    public void Join_WithWrongHostKey_IsRejected()
    {
        var result = NewLobby().Join(new LobbyJoinRequest("Mallory", "p-m", LobbyProtocol.Version, "guess"), "c", "10.0.0.5");

        Assert.False(result.Accepted);
    }

    [Fact]
    public void Join_WithOtherProtocolVersion_IsRejected()
    {
        var result = HostedLobby().Join(new LobbyJoinRequest("Bob", "p-bob", LobbyProtocol.Version + 1), "c-bob", "10.0.0.2");

        Assert.False(result.Accepted);
        Assert.Contains("version", result.Error);
    }

    [Theory]
    [InlineData("bob")]
    [InlineData("BOB")]
    [InlineData("  Bob  ")]
    public void Join_WithNameAlreadyTaken_IsRejected_IgnoringCaseAndSpaces(string name)
    {
        var lobby = HostedLobby();
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");

        var result = lobby.Join(Guest(name, "p-other"), "c-other", "10.0.0.3");

        Assert.False(result.Accepted);
        Assert.Contains("already taken", result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("<script>")]
    public void Join_WithInvalidName_IsRejected(string name)
    {
        Assert.False(HostedLobby().Join(Guest(name, "p-x"), "c-x", "10.0.0.2").Accepted);
    }

    [Fact]
    public void Join_WhenFull_IsRejected()
    {
        var lobby = HostedLobby();

        for (var i = 1; i < LobbyProtocol.MaxDrivers; i++)
        {
            Assert.True(lobby.Join(Guest($"Driver {i}", $"p{i}"), $"c{i}", "10.0.0.2").Accepted);
        }

        var result = lobby.Join(Guest("One Too Many", "p-late"), "c-late", "10.0.0.3");

        Assert.False(result.Accepted);
        Assert.Contains("full", result.Error);
    }

    [Fact]
    public void SetReady_MarksTheDriver_AndSaysSoInChat()
    {
        var lobby = HostedLobby();
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        Assert.Null(lobby.ChooseCar("c-bob", new LobbyCarChoice("ks_mx5")));
        lobby.DrainMessages();
        lobby.ReportContent("c-bob", new LobbyContentReport(lobby.Snapshot().ContentKey, ContentSyncState.Ready, 0, 0, null));
        lobby.DrainMessages();

        Assert.True(lobby.SetReady("c-bob", true));

        Assert.True(lobby.Snapshot().Drivers.Single(d => d.Name == "Bob").IsReady);
        Assert.Equal("Bob is ready.", Assert.Single(lobby.DrainMessages()).Text);
    }

    [Fact]
    public void SetReady_TheHostHasNoReadyState()
    {
        Assert.False(HostedLobby().SetReady("c-host", true));
    }

    [Fact]
    public void Chat_UsesTheNameTheLobbyKnows_NotOneTheSenderSupplies()
    {
        var lobby = HostedLobby();
        var bob = lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        lobby.DrainMessages();

        Assert.Null(lobby.Chat("c-bob", "  hello all  "));

        var message = Assert.Single(lobby.DrainMessages());
        Assert.Equal(LobbyChatKind.Player, message.Kind);
        Assert.Equal("Bob", message.SenderName);
        Assert.Equal(bob.SlotId, message.SenderSlotId);
        Assert.Equal("hello all", message.Text);
    }

    [Fact]
    public void Chat_RejectsEmptyTooLongAndUnjoined()
    {
        var lobby = HostedLobby();

        Assert.NotNull(lobby.Chat("c-host", "   "));
        Assert.NotNull(lobby.Chat("c-host", new string('x', LobbyProtocol.ChatMaxLength + 1)));
        Assert.NotNull(lobby.Chat("c-stranger", "hi"));
        Assert.Empty(lobby.DrainMessages());
    }

    [Fact]
    public void Chat_IsRateLimitedPerDriver()
    {
        var lobby = HostedLobby();

        Assert.Null(lobby.Chat("c-host", "one"));
        Assert.NotNull(lobby.Chat("c-host", "two"));

        time.Now += LobbyProtocol.ChatInterval;

        Assert.Null(lobby.Chat("c-host", "three"));
    }

    [Fact]
    public void ChatHistory_KeepsOnlyTheNewestMessages()
    {
        var lobby = HostedLobby();

        for (var i = 0; i < LobbyProtocol.ChatHistoryLimit + 10; i++)
        {
            time.Now += LobbyProtocol.ChatInterval;
            lobby.Chat("c-host", $"message {i}");
        }

        var history = lobby.ChatHistory();
        Assert.Equal(LobbyProtocol.ChatHistoryLimit, history.Count);
        Assert.Equal($"message {LobbyProtocol.ChatHistoryLimit + 9}", history[^1].Text);
    }

    [Fact]
    public void Kick_OnlyByTheHost_AndTheDriverCannotComeBack()
    {
        var lobby = HostedLobby();
        var bob = lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        lobby.Join(Guest("Eve", "p-eve"), "c-eve", "10.0.0.3");

        Assert.Null(lobby.Kick("c-eve", bob.SlotId!));

        var outcome = lobby.Kick("c-host", bob.SlotId!);

        Assert.Equal("c-bob", outcome?.ConnectionId);
        Assert.DoesNotContain(lobby.Snapshot().Drivers, d => d.Name == "Bob");
        Assert.Contains("kicked", lobby.Join(Guest("Bob", "p-bob"), "c-bob2", "10.0.0.2").Error);
    }

    [Fact]
    public void Kick_CannotRemoveTheHost()
    {
        var lobby = HostedLobby();
        var host = lobby.Snapshot().Drivers.Single(d => d.IsHost);

        Assert.Null(lobby.Kick("c-host", host.SlotId));
    }

    [Fact]
    public void Reconnect_WithinGrace_KeepsThePlaceAndReadyState()
    {
        var lobby = HostedLobby();
        var first = lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        lobby.ChooseCar("c-bob", new LobbyCarChoice("ks_mx5"));
        lobby.ReportContent("c-bob", new LobbyContentReport(lobby.Snapshot().ContentKey, ContentSyncState.Ready, 0, 0, null));
        Assert.True(lobby.SetReady("c-bob", true));

        lobby.Disconnected("c-bob");
        Assert.False(lobby.Snapshot().Drivers.Single(d => d.Name == "Bob").IsConnected);

        time.Now += LobbyProtocol.ReconnectGrace - TimeSpan.FromSeconds(1);
        Assert.False(lobby.RemoveExpired());

        var again = lobby.Join(Guest("Bob", "p-bob"), "c-bob-new", "10.0.0.2");

        Assert.True(again.Accepted);
        Assert.Equal(first.SlotId, again.SlotId);
        var bob = lobby.Snapshot().Drivers.Single(d => d.Name == "Bob");
        Assert.True(bob.IsConnected);
        Assert.True(bob.IsReady);
    }

    [Fact]
    public void Disconnected_PastGrace_FreesThePlace()
    {
        var lobby = HostedLobby();
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        lobby.Disconnected("c-bob");

        time.Now += LobbyProtocol.ReconnectGrace;

        Assert.True(lobby.RemoveExpired());
        Assert.DoesNotContain(lobby.Snapshot().Drivers, d => d.Name == "Bob");
    }

    [Fact]
    public void Leave_FreesThePlaceAtOnce()
    {
        var lobby = HostedLobby();
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");

        Assert.True(lobby.Leave("c-bob"));
        Assert.DoesNotContain(lobby.Snapshot().Drivers, d => d.Name == "Bob");
    }

    [Fact]
    public void UpdateSettings_OnlyTheHost_AndSaysNothingInChat()
    {
        var lobby = HostedLobby();
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        lobby.DrainMessages();

        Assert.False(lobby.UpdateSettings("c-bob", new LobbyRaceSettings { TrackId = "monza" }));
        Assert.True(lobby.UpdateSettings("c-host", new LobbyRaceSettings { TrackId = "spa", NumberOfLaps = 5000 }));

        var settings = lobby.Snapshot().Settings;
        Assert.Equal("spa", settings.TrackId);
        Assert.Equal(999, settings.NumberOfLaps);
        Assert.Empty(lobby.DrainMessages());
    }

    private static readonly LobbyClass Gt3 = new("gt3", "GT3", "#2563eb");
    private static readonly LobbyClass Lmp2 = new("lmp2", "LMP2", "#16a34a");

    [Fact]
    public void Classes_OnlyTheHostSetsThemUp()
    {
        var lobby = HostedLobby();
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");

        Assert.False(lobby.UpdateClasses("c-bob", new[] { Gt3 }));
        Assert.True(lobby.UpdateClasses("c-host", new[] { Gt3, Lmp2 }));

        Assert.Equal(new[] { "GT3", "LMP2" }, lobby.Snapshot().ClassList.Select(c => c.Name));
    }

    [Fact]
    public void Classes_EveryoneIsPlaced_AndNewcomersGoToTheEmptiestClass()
    {
        var lobby = HostedLobby();
        lobby.UpdateClasses("c-host", new[] { Gt3, Lmp2 });

        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        lobby.Join(Guest("Eve", "p-eve"), "c-eve", "10.0.0.3");

        var drivers = lobby.Snapshot().Drivers;
        Assert.All(drivers, d => Assert.NotNull(d.ClassId));
        Assert.Equal(2, drivers.Count(d => d.ClassId == "gt3"));
        Assert.Equal(1, drivers.Count(d => d.ClassId == "lmp2"));
    }

    [Fact]
    public void MoveToClass_DriversMoveThemselves_TheHostMovesAnyone()
    {
        var lobby = HostedLobby();
        lobby.UpdateClasses("c-host", new[] { Gt3, Lmp2 });
        var bob = lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2").SlotId!;
        var eve = lobby.Join(Guest("Eve", "p-eve"), "c-eve", "10.0.0.3").SlotId!;
        string ClassOf(string slot) => lobby.Snapshot().Drivers.Single(d => d.SlotId == slot).ClassId!;

        var target = ClassOf(bob) == "gt3" ? "lmp2" : "gt3";
        Assert.True(lobby.MoveToClass("c-bob", bob, target));
        Assert.Equal(target, ClassOf(bob));

        Assert.False(lobby.MoveToClass("c-eve", bob, ClassOf(eve)));

        var other = target == "gt3" ? "lmp2" : "gt3";
        Assert.True(lobby.MoveToClass("c-host", bob, other));
        Assert.Equal(other, ClassOf(bob));

        Assert.False(lobby.MoveToClass("c-bob", bob, "no-such-class"));
    }

    [Fact]
    public void RemovingAClass_MovesItsDriversToAClassThatIsLeft()
    {
        var lobby = HostedLobby();
        lobby.UpdateClasses("c-host", new[] { Gt3, Lmp2 });
        var bob = lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2").SlotId!;
        lobby.MoveToClass("c-bob", bob, "lmp2");

        lobby.UpdateClasses("c-host", new[] { Gt3 });

        Assert.All(lobby.Snapshot().Drivers, d => Assert.Equal("gt3", d.ClassId));
    }

    [Fact]
    public void Classes_AreCleanedUp()
    {
        var classes = LobbyState.SanitizeClasses(new[]
        {
            new LobbyClass("a", "  GT3  ", "#2563eb"),
            new LobbyClass("b", "gt3", "#000000"),
            new LobbyClass("c", "   ", "#000000"),
            new LobbyClass("a", "LMP2", "red; background: url(x)"),
            new LobbyClass("", new string('x', 40), "#ABCDEF")
        });

        Assert.Equal(3, classes.Count);
        Assert.Equal("GT3", classes[0].Name);
        Assert.Equal("LMP2", classes[1].Name);
        Assert.NotEqual("a", classes[1].ClassId);
        Assert.Equal(LobbyState.DefaultClassColor, classes[1].Color);
        Assert.Equal(LobbyProtocol.ClassNameMaxLength, classes[2].Name.Length);
        Assert.Equal("#ABCDEF", classes[2].Color);
    }

    [Fact]
    public void Classes_AreCappedAtTheMaximum()
    {
        var many = Enumerable.Range(1, LobbyProtocol.MaxClasses + 3).Select(i => new LobbyClass($"c{i}", $"Class {i}", "#111111"));

        Assert.Equal(LobbyProtocol.MaxClasses, LobbyState.SanitizeClasses(many).Count);
    }

    [Fact]
    public void AiDrivers_OnlyTheHostAddsThem_AndTheyNeedNoFilesOrReady()
    {
        var lobby = HostedLobby();
        lobby.UpdateClasses("c-host", new[] { Gt3, Lmp2 });
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");

        Assert.NotNull(AddAi(lobby, "c-bob", "Robo", null));
        Assert.Null(AddAi(lobby, "c-host", "Robo", "lmp2"));

        var ai = lobby.Snapshot().Drivers.Single(d => d.Name == "Robo");
        Assert.True(ai.IsAi);
        Assert.True(ai.IsConnected);
        Assert.Null(ai.Content);
        Assert.Equal("lmp2", ai.ClassId);
        Assert.False(lobby.RemoveExpired());
        Assert.Contains(lobby.Snapshot().Drivers, d => d.Name == "Robo");
    }

    [Fact]
    public void AiDrivers_NamesAreUnique_AndCountTowardsTheLimit()
    {
        var lobby = HostedLobby();

        Assert.Null(AddAi(lobby, "c-host", "Robo", null));
        Assert.Contains("already", AddAi(lobby, "c-host", "robo", null));
        Assert.Contains("already taken", lobby.Join(Guest("ROBO", "p-x"), "c-x", "10.0.0.9").Error);

        for (var i = lobby.Snapshot().Drivers.Count; i < LobbyProtocol.MaxDrivers; i++)
        {
            Assert.Null(AddAi(lobby, "c-host", $"Bot {i}", null));
        }

        Assert.Contains("full", AddAi(lobby, "c-host", "One More", null));
    }

    [Fact]
    public void AiDrivers_HostRemovesAndMovesThem_TheyCannotBeKicked()
    {
        var lobby = HostedLobby();
        lobby.UpdateClasses("c-host", new[] { Gt3, Lmp2 });
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        AddAi(lobby, "c-host", "Robo", "gt3");
        var robo = lobby.Snapshot().Drivers.Single(d => d.IsAi).SlotId;

        Assert.False(lobby.MoveToClass("c-bob", robo, "lmp2"));
        Assert.True(lobby.MoveToClass("c-host", robo, "lmp2"));
        Assert.Null(lobby.Kick("c-host", robo));
        Assert.False(lobby.RemoveAiDriver("c-bob", robo));
        Assert.True(lobby.RemoveAiDriver("c-host", robo));
        Assert.DoesNotContain(lobby.Snapshot().Drivers, d => d.IsAi);
    }

    [Fact]
    public void TrackChange_DoesNotTouchAiDrivers()
    {
        var lobby = HostedLobby();
        AddAi(lobby, "c-host", "Robo", null);

        lobby.UpdateSettings("c-host", new LobbyRaceSettings { TrackId = "spa" });

        Assert.Null(lobby.Snapshot().Drivers.Single(d => d.IsAi).Content);
    }

    private static string? AddAi(LobbyState lobby, string caller, string name, string? classId, string car = "ks_car") =>
        lobby.AddAiDrivers(caller, classId, new[] { new LobbyAiDriver(name, new LobbyAiDetails(car, CarName: car.ToUpperInvariant())) });

    [Fact]
    public void AiDrivers_NeedASafeCar()
    {
        var lobby = HostedLobby();

        Assert.NotNull(AddAi(lobby, "c-host", "Robo", null, car: "../evil"));
        Assert.NotNull(lobby.AddAiDrivers("c-host", null, new[] { new LobbyAiDriver("Robo", null!) }));
        Assert.Empty(lobby.Snapshot().Drivers.Where(d => d.IsAi));
    }

    [Fact]
    public void Content_IsTheTrackAndEveryAiCar_AndChangingItUnreadiesDrivers()
    {
        var lobby = HostedLobby();
        lobby.UpdateSettings("c-host", new LobbyRaceSettings { TrackId = "spa", TrackName = "Spa" });
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        lobby.ChooseCar("c-bob", new LobbyCarChoice("ks_mx5"));
        Assert.True(lobby.ReportContent("c-bob", new LobbyContentReport(lobby.Snapshot().ContentKey, ContentSyncState.Ready, 0, 0, null)));
        Assert.True(lobby.SetReady("c-bob", true));

        AddAi(lobby, "c-host", "Robo", null, car: "ks_porsche");
        AddAi(lobby, "c-host", "Robo Two", null, car: "KS_PORSCHE");

        var snapshot = lobby.Snapshot();
        Assert.Equal(new[] { "tracks/spa", "cars/ks_mx5", "cars/ks_porsche" }, snapshot.ContentList.Select(i => $"{i.Kind}/{i.Id.ToLowerInvariant()}"));
        Assert.True(lobby.IsContentNeeded("cars", "ks_porsche"));
        Assert.False(lobby.IsContentNeeded("cars", "ks_ferrari"));

        var bob = snapshot.Drivers.Single(d => d.Name == "Bob");
        Assert.False(bob.IsReady);
        Assert.Equal(ContentSyncState.Pending, bob.Content!.State);

        // A report about the old content is stale.
        Assert.False(lobby.ReportContent("c-bob", new LobbyContentReport("cars/ks_mx5|tracks/spa", ContentSyncState.Ready, 0, 0, null)));
    }

    [Fact]
    public void UpdateAiDriver_ChangesNameCarAndSkill_OnlyForTheHost()
    {
        var lobby = HostedLobby();
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        AddAi(lobby, "c-host", "Robo", null);
        var robo = lobby.Snapshot().Drivers.Single(d => d.IsAi).SlotId;
        var change = new LobbyAiDriver("Robo Prime", new LobbyAiDetails("ks_ferrari", "red", "Ferrari", Strength: 150, Aggression: 40));

        Assert.NotNull(lobby.UpdateAiDriver("c-bob", robo, change));
        Assert.Contains("already", lobby.UpdateAiDriver("c-host", robo, change with { Name = "Bob" }));
        Assert.Null(lobby.UpdateAiDriver("c-host", robo, change));

        var ai = lobby.Snapshot().Drivers.Single(d => d.IsAi);
        Assert.Equal("Robo Prime", ai.Name);
        Assert.Equal("ks_ferrari", ai.Ai!.Car);
        Assert.Equal(100, ai.Ai.Strength);
    }

    [Fact]
    public void MoveDriver_PlacesDriversLikeDraggingInQuickRace()
    {
        var lobby = HostedLobby();
        lobby.UpdateClasses("c-host", new[] { Gt3 });
        foreach (var name in new[] { "A1", "A2", "A3" })
        {
            AddAi(lobby, "c-host", name, "gt3");
        }

        string[] Order() => lobby.Snapshot().Drivers.Where(d => d.ClassId == "gt3").Select(d => d.Name).ToArray();
        string Slot(string name) => lobby.Snapshot().Drivers.Single(d => d.Name == name).SlotId;

        Assert.Equal(new[] { "Hosty", "A1", "A2", "A3" }, Order());

        // Up: in front of the row it was dropped on. Down: behind it.
        Assert.True(lobby.MoveDriver("c-host", Slot("A3"), "gt3", Slot("A1")));
        Assert.Equal(new[] { "Hosty", "A3", "A1", "A2" }, Order());
        Assert.True(lobby.MoveDriver("c-host", Slot("Hosty"), "gt3", Slot("A1")));
        Assert.Equal(new[] { "A3", "A1", "Hosty", "A2" }, Order());
    }

    [Fact]
    public void MoveDriver_DriversOnlyChangeTheirOwnClass()
    {
        var lobby = HostedLobby();
        lobby.UpdateClasses("c-host", new[] { Gt3, Lmp2 });
        var bob = lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2").SlotId!;
        var eve = lobby.Join(Guest("Eve", "p-eve"), "c-eve", "10.0.0.3").SlotId!;
        var bobClass = lobby.Snapshot().Drivers.Single(d => d.SlotId == bob).ClassId!;
        var other = bobClass == "gt3" ? "lmp2" : "gt3";

        Assert.False(lobby.MoveDriver("c-bob", eve, other, null));
        Assert.True(lobby.MoveDriver("c-bob", bob, other, beforeSlotId: eve));
        Assert.Equal(other, lobby.Snapshot().Drivers.Single(d => d.SlotId == bob).ClassId);
    }

    private LobbyState LobbyWithReadyBob()
    {
        var lobby = HostedLobby();
        lobby.UpdateSettings("c-host", new LobbyRaceSettings { TrackId = "spa", TrackName = "Spa" });
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        Assert.Null(lobby.ChooseCar("c-bob", new LobbyCarChoice("ks_mx5", "red", "Mazda MX-5")));
        Assert.True(lobby.ReportContent("c-bob", new LobbyContentReport(lobby.Snapshot().ContentKey, ContentSyncState.Ready, 0, 0, null)));
        Assert.True(lobby.SetReady("c-bob", true));
        lobby.DrainMessages();
        return lobby;
    }

    [Fact]
    public void ChooseCar_IsNeededToGetReady()
    {
        var lobby = HostedLobby();
        lobby.Join(Guest("Bob", "p-bob"), "c-bob", "10.0.0.2");
        lobby.ReportContent("c-bob", new LobbyContentReport(lobby.Snapshot().ContentKey, ContentSyncState.Ready, 0, 0, null));

        Assert.False(lobby.SetReady("c-bob", true));
        Assert.Null(lobby.Snapshot().Drivers.Single(d => d.Name == "Bob").Car);
    }

    [Fact]
    public void ChooseCar_ShowsOnTheDriver_AndIsAnnounced()
    {
        var lobby = LobbyWithReadyBob();
        Assert.Null(lobby.ChooseCar("c-host", new LobbyCarChoice("ks_ferrari", null, "Ferrari")));

        var host = lobby.Snapshot().Drivers.Single(d => d.IsHost);
        Assert.Equal("ks_ferrari", host.CarId);
        Assert.Equal("Ferrari", host.CarName);
        Assert.Equal("Hosty picked the Ferrari.", Assert.Single(lobby.DrainMessages()).Text);

        var bob = lobby.Snapshot().Drivers.Single(d => d.Name == "Bob");
        Assert.Equal(("ks_mx5", "red"), (bob.CarId, bob.SkinId));
    }

    [Fact]
    public void ChooseCar_RejectsUnsafeNames_AndStrangers()
    {
        var lobby = HostedLobby();

        Assert.NotNull(lobby.ChooseCar("c-host", new LobbyCarChoice(@"..\windows")));
        Assert.NotNull(lobby.ChooseCar("c-host", new LobbyCarChoice("ks_mx5", "../x")));
        Assert.NotNull(lobby.ChooseCar("c-host", null));
        Assert.NotNull(lobby.ChooseCar("c-nobody", new LobbyCarChoice("ks_mx5")));
        Assert.Null(lobby.Snapshot().Drivers.Single().Car);
    }

    [Fact]
    public void ChooseCar_ANewCarOnTheGrid_SendsEveryoneToCheckTheirFiles()
    {
        var lobby = LobbyWithReadyBob();

        lobby.ChooseCar("c-host", new LobbyCarChoice("ks_ferrari"));

        var bob = lobby.Snapshot().Drivers.Single(d => d.Name == "Bob");
        Assert.False(bob.IsReady);
        Assert.Equal(ContentSyncState.Pending, bob.Content!.State);
        Assert.Contains(lobby.Snapshot().ContentList, i => i.Id == "ks_ferrari");
    }

    [Fact]
    public void ChooseCar_ACarAlreadyOnTheGrid_OrASkinChange_KeepsEveryoneReady()
    {
        var lobby = LobbyWithReadyBob();

        lobby.ChooseCar("c-host", new LobbyCarChoice("KS_MX5"));
        lobby.ChooseCar("c-bob", new LobbyCarChoice("ks_mx5", "blue", "Mazda MX-5"));

        var bob = lobby.Snapshot().Drivers.Single(d => d.Name == "Bob");
        Assert.True(bob.IsReady);
        Assert.Equal("blue", bob.SkinId);
    }

    [Fact]
    public void ADriverLeavingWithTheirCar_DoesNotUnreadyAnyone()
    {
        var lobby = LobbyWithReadyBob();
        lobby.Join(Guest("Eve", "p-eve"), "c-eve", "10.0.0.3");
        lobby.ChooseCar("c-eve", new LobbyCarChoice("ks_ferrari"));
        Assert.True(lobby.ReportContent("c-bob", new LobbyContentReport(lobby.Snapshot().ContentKey, ContentSyncState.Ready, 0, 0, null)));
        Assert.True(lobby.SetReady("c-bob", true));

        lobby.Leave("c-eve");

        Assert.DoesNotContain(lobby.Snapshot().ContentList, i => i.Id == "ks_ferrari");
        Assert.True(lobby.Snapshot().Drivers.Single(d => d.Name == "Bob").IsReady);
    }

    [Fact]
    public void LobbyMessages_CarryATone_ForReadyNotReadyAndLeaving()
    {
        var lobby = LobbyWithReadyBob();
        Assert.True(lobby.SetReady("c-bob", false));
        lobby.Join(Guest("Eve", "p-eve"), "c-eve", "10.0.0.3");
        lobby.Leave("c-eve");
        Assert.True(lobby.SetReady("c-bob", true));

        Assert.Equal(
            new[] { LobbyChatTone.NotReady, LobbyChatTone.Info, LobbyChatTone.Left, LobbyChatTone.Ready },
            lobby.DrainMessages().Select(m => m.Tone));
    }
}
