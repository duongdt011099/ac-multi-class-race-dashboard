using Microsoft.Extensions.Logging.Abstractions;
using MulticlassRace.Services.Online;
using MulticlassRace.Tests.Support;

namespace MulticlassRace.Tests.Services.Online;

/// <summary>
/// A real lobby on a real (loopback) socket: the host's server, the host's own client and drivers that join,
/// as two dashboards on a LAN would use them. Port 0 lets Windows pick a free port so tests never collide.
/// </summary>
public sealed class LobbyNetworkTests : IAsyncLifetime
{
    private sealed class FixedAddresses : ILanAddressProvider
    {
        public IReadOnlyList<LanAddress> GetAddresses() => new[] { new LanAddress("192.168.1.10", "Ethernet", true) };
    }

    private readonly TestGameContent hostContent = new();
    private readonly List<TestGameContent> driverContents = new();
    private readonly LobbyHostServer server;
    private readonly List<LobbyClient> clients = new();
    private LobbyClient host = default!;

    public LobbyNetworkTests()
    {
        hostContent.AddTrack("ks_monza", TestGameContent.SmallTrack);
        hostContent.AddCar("ks_mx5", ("ui/ui_car.json", 0), ("skins/red/preview.jpg", 100), ("skins/blue/preview.jpg", 100), ("mx5.kn5", 20_000));
        File.WriteAllText(Path.Combine(hostContent.Root, "cars", "ks_mx5", "ui", "ui_car.json"), "{ \"name\": \"Mazda MX-5\" }");
        server = new LobbyHostServer(NullLoggerFactory.Instance, new FixedAddresses(), hostContent);
    }

    /// <summary>A driver on "another PC": its own game folder (empty unless given) and a server that never starts.</summary>
    private LobbyClient NewClient(TestGameContent? content = null)
    {
        content ??= new TestGameContent();
        driverContents.Add(content);
        var client = new LobbyClient(new LobbyHostServer(NullLoggerFactory.Instance, new FixedAddresses()),
            NullLogger<LobbyClient>.Instance, content.Downloader());
        clients.Add(client);
        return client;
    }

    public async Task InitializeAsync()
    {
        host = new LobbyClient(server, NullLogger<LobbyClient>.Instance);
        clients.Add(host);
        await host.HostAsync("Hosty", "p-host", new LobbyRaceSettings { TrackId = "ks_monza", TrackName = "Monza" }, port: 0);
    }

    public async Task DisposeAsync()
    {
        foreach (var client in clients)
        {
            await client.DisposeAsync();
        }

        await server.DisposeAsync();
        hostContent.Dispose();

        foreach (var content in driverContents)
        {
            content.Dispose();
        }
    }

    private string Address => $"127.0.0.1:{server.Port}";

    private static async Task Eventually(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting for: {what}");
            }

            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task Host_SeesItselfAsHost_WithTheLobbyAddress()
    {
        Assert.True(server.IsRunning);
        Assert.NotEqual(0, server.Port);
        Assert.True(host.IsHost);

        var me = Assert.Single(host.Snapshot!.Drivers);
        Assert.True(me.IsHost);
        Assert.Equal("192.168.1.10", me.Address);
        await Eventually(() => host.Snapshot!.Settings.TrackId == "ks_monza", "settings reach the lobby");
    }

    [Fact]
    public async Task Driver_Joins_AndBothSeeTheSameListAndSettings()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");

        Assert.Equal(LobbyConnectionStatus.Connected, bob.Status);
        Assert.False(bob.IsHost);
        Assert.Equal("Monza", bob.Snapshot!.Settings.TrackName);
        Assert.Equal("127.0.0.1", bob.Me!.Address);

        await Eventually(() => host.Snapshot!.Drivers.Count == 2, "host sees Bob");
        Assert.Contains(host.Chat, m => m.Text == "Bob joined the lobby.");
    }

    [Fact]
    public async Task Ready_TurnsTheRowReadyForEveryone()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");
        Assert.Null(await bob.ChooseCarAsync("ks_mx5", null));
        await Eventually(() => bob.Me?.Content?.State == ContentSyncState.Ready, "Bob has the files");

        await bob.SetReadyAsync(true);

        await Eventually(() => host.Snapshot!.Drivers.Any(d => d.Name == "Bob" && d.IsReady), "host sees Bob ready");
        await Eventually(() => bob.Me!.IsReady, "Bob sees himself ready");
    }

    [Fact]
    public async Task Chat_ReachesEveryone_UnderTheSendersLobbyName()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");

        Assert.Null(await bob.SendChatAsync("hello"));

        await Eventually(() => host.Chat.Any(m => m.Kind == LobbyChatKind.Player && m.Text == "hello"), "host gets the message");
        var message = host.Chat.Single(m => m.Text == "hello");
        Assert.Equal("Bob", message.SenderName);
        Assert.Equal(bob.MySlotId, message.SenderSlotId);
    }

    [Fact]
    public async Task LateJoiner_GetsTheChatHistory()
    {
        Assert.Null(await host.SendChatAsync("welcome"));

        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");

        Assert.Contains(bob.Chat, m => m.Text == "welcome");
    }

    [Fact]
    public async Task SettingsChange_ReachesDrivers()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");

        await host.UpdateRaceSettingsAsync(new LobbyRaceSettings { TrackId = "spa", TrackName = "Spa", TimedRaceMinutes = 60 });

        await Eventually(() => bob.Snapshot!.Settings.TrackId == "spa", "Bob sees the new track");
        Assert.Equal(60, bob.Snapshot!.Settings.TimedRaceMinutes);
    }

    [Fact]
    public async Task OnlyTheHostChangesSettings()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");

        await bob.UpdateRaceSettingsAsync(new LobbyRaceSettings { TrackId = "hijacked" });
        await bob.SendChatAsync("sync");
        await Eventually(() => host.Chat.Any(m => m.Text == "sync"), "messages after the attempt arrive");

        Assert.Equal("ks_monza", host.Snapshot!.Settings.TrackId);
    }

    [Fact]
    public async Task DuplicateNickname_IsTurnedAway()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");

        var other = NewClient();
        var error = await Assert.ThrowsAsync<LobbyJoinException>(() => other.JoinAsync(Address, "bob", "p-other"));

        Assert.Contains("already taken", error.Message);
        Assert.Equal(LobbyConnectionStatus.Idle, other.Status);
    }

    [Fact]
    public async Task Kick_SendsTheDriverHome_AndTheyCannotRejoin()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");
        await Eventually(() => host.Snapshot!.Drivers.Count == 2, "host sees Bob");

        await host.KickAsync(bob.MySlotId!);

        await Eventually(() => bob.Status == LobbyConnectionStatus.Idle, "Bob is out");
        Assert.Contains("removed you", bob.EndedReason);
        await Eventually(() => host.Snapshot!.Drivers.Count == 1, "host list drops Bob");

        var error = await Assert.ThrowsAsync<LobbyJoinException>(() => bob.JoinAsync(Address, "Bob", "p-bob"));
        Assert.Contains("kicked", error.Message);
    }

    [Fact]
    public async Task DriverLeaving_DropsThemFromTheList()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");
        await Eventually(() => host.Snapshot!.Drivers.Count == 2, "host sees Bob");

        await bob.LeaveAsync();

        Assert.Equal(LobbyConnectionStatus.Idle, bob.Status);
        Assert.Null(bob.EndedReason);
        await Eventually(() => host.Snapshot!.Drivers.Count == 1, "host list drops Bob");
    }

    [Fact]
    public async Task HostClosing_SendsEveryoneHome()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");

        await host.LeaveAsync();

        Assert.False(server.IsRunning);
        await Eventually(() => bob.Status == LobbyConnectionStatus.Idle, "Bob is sent home");
        Assert.Equal("The host closed the lobby.", bob.EndedReason);
    }

    [Fact]
    public async Task NothingListening_GivesAReadableError()
    {
        var port = server.Port;
        await host.LeaveAsync();

        var bob = NewClient();
        var error = await Assert.ThrowsAsync<LobbyJoinException>(() => bob.JoinAsync($"127.0.0.1:{port}", "Bob", "p-bob"));

        Assert.Contains("Could not reach a lobby", error.Message);
    }

    [Fact]
    public async Task SecondLobbyOnTheSamePort_ExplainsThePortIsTaken()
    {
        var other = new LobbyClient(new LobbyHostServer(NullLoggerFactory.Instance, new FixedAddresses()), NullLogger<LobbyClient>.Instance);
        clients.Add(other);

        var error = await Assert.ThrowsAsync<LobbyJoinException>(() => other.HostAsync("Other", "p-o", new LobbyRaceSettings(), server.Port));

        Assert.Contains("already in use", error.Message);
    }

    [Fact]
    public async Task Classes_SetByTheHost_DriversMoveThemselves()
    {
        await host.UpdateClassesAsync(new[] { new LobbyClass("gt3", "GT3", "#2563eb"), new LobbyClass("lmp2", "LMP2", "#16a34a") });

        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");
        Assert.Equal(2, bob.Snapshot!.ClassList.Count);
        Assert.NotNull(bob.Me!.ClassId);

        var target = bob.Me.ClassId == "gt3" ? "lmp2" : "gt3";
        await bob.MoveToClassAsync(bob.MySlotId!, target);

        await Eventually(() => host.Snapshot!.Drivers.Single(d => d.Name == "Bob").ClassId == target, "host sees Bob's new class");

        // A driver cannot set up the classes.
        await bob.UpdateClassesAsync(new[] { new LobbyClass("x", "Hijacked", "#000000") });
        await bob.SendChatAsync("sync");
        await Eventually(() => host.Chat.Any(m => m.Text == "sync"), "messages after the attempt arrive");
        Assert.Equal(new[] { "GT3", "LMP2" }, host.Snapshot!.ClassList.Select(c => c.Name));
    }

    [Fact]
    public async Task Driver_DownloadsTheHostsTrack_ThenCanGetReady()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");
        Assert.Null(await bob.ChooseCarAsync("ks_mx5", null));

        // Not ready while the files are not there.
        await bob.SetReadyAsync(true);

        await Eventually(() => host.Snapshot!.Drivers.Any(d => d.Name == "Bob" && d.Content?.State == ContentSyncState.Ready), "host sees Bob's files ready");
        Assert.False(host.Snapshot!.Drivers.Single(d => d.Name == "Bob").IsReady);

        var bobContent = driverContents.Last();

        foreach (var (path, _) in TestGameContent.SmallTrack)
        {
            Assert.Equal(
                File.ReadAllBytes(Path.Combine(hostContent.TrackFolder("ks_monza"), path)),
                File.ReadAllBytes(Path.Combine(bobContent.TrackFolder("ks_monza"), path)));
        }

        Assert.Empty(Directory.GetFiles(bobContent.Root, "*" + LobbyContentDownloader.PartialSuffix, SearchOption.AllDirectories));

        await bob.SetReadyAsync(true);
        await Eventually(() => host.Snapshot!.Drivers.Single(d => d.Name == "Bob").IsReady, "Bob is ready");
    }

    [Fact]
    public async Task Driver_WithTheTrackAlready_DownloadsOnlyWhatDiffers()
    {
        var content = new TestGameContent();
        content.AddTrack("ks_monza", TestGameContent.SmallTrack);
        var kn5 = Path.Combine(content.TrackFolder("ks_monza"), "track.kn5");
        File.WriteAllBytes(kn5, new byte[10]);
        var surfaces = Path.Combine(content.TrackFolder("ks_monza"), "data", "surfaces.ini");
        var untouched = File.GetLastWriteTimeUtc(surfaces);

        var bob = NewClient(content);
        await bob.JoinAsync(Address, "Bob", "p-bob");

        await Eventually(() => bob.Me?.Content?.State == ContentSyncState.Ready, "Bob has the files");
        Assert.Equal(300_000, new FileInfo(kn5).Length);
        Assert.Equal(untouched, File.GetLastWriteTimeUtc(surfaces));
    }

    [Fact]
    public async Task HostChangingTrack_SendsDriversBackToDownloading_AndUnreadies()
    {
        hostContent.AddTrack("spa", ("ui/ui_track.json", 100), ("spa.kn5", 50_000));
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");
        Assert.Null(await bob.ChooseCarAsync("ks_mx5", null));
        await Eventually(() => bob.Me?.Content?.State == ContentSyncState.Ready, "Bob has Monza");
        await bob.SetReadyAsync(true);
        await Eventually(() => bob.Me!.IsReady, "Bob is ready");

        await host.UpdateRaceSettingsAsync(new LobbyRaceSettings { TrackId = "spa", TrackName = "Spa" });

        await Eventually(() => !bob.Me!.IsReady, "Bob is no longer ready");
        await Eventually(() => bob.Me!.Content?.State == ContentSyncState.Ready && File.Exists(Path.Combine(driverContents.Last().TrackFolder("spa"), "spa.kn5")),
            "Bob has Spa");
    }

    [Fact]
    public async Task HostWithoutTheTrack_LeavesTheDriverWithAFailedDownload()
    {
        await host.UpdateRaceSettingsAsync(new LobbyRaceSettings { TrackId = "not_on_host", TrackName = "Missing" });

        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");

        await Eventually(() => bob.Me?.Content?.State == ContentSyncState.Failed, "the download fails");
        Assert.Contains("does not have", bob.Me!.Content!.Error);
    }

    [Fact]
    public async Task Files_AreOnlyServedToJoinedDrivers_AndOnlyFromTheTrackFolder()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");
        await Eventually(() => bob.Me?.Content?.State == ContentSyncState.Ready, "Bob has the files");

        using var http = new HttpClient { BaseAddress = new Uri($"http://{Address}/") };

        // No token.
        var anonymous = await http.GetAsync(LobbyContentDownloader.ManifestPath("tracks", "ks_monza").TrimStart('/'));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, anonymous.StatusCode);

        // A file outside the track, and a track that is not the lobby's, even with a made-up token.
        foreach (var path in new[] { LobbyContentDownloader.FilePath("tracks", "ks_monza", "../../secret.txt"), LobbyContentDownloader.ManifestPath("tracks", "spa") })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path.TrimStart('/'));
            request.Headers.Add(LobbyContentDownloader.TokenHeader, "0000");
            Assert.Equal(System.Net.HttpStatusCode.NotFound, (await http.SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task AiCars_AreDownloadedToo_AndTheHostPlacesDrivers()
    {
        hostContent.AddCar("ks_porsche_911", ("data.acd", 40_000), ("skins/red/preview.jpg", 500), ("ui/ui_car.json", 300));
        await host.UpdateClassesAsync(new[] { new LobbyClass("gt3", "GT3", "#2563eb") });

        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");
        await Eventually(() => bob.Me?.Content?.State == ContentSyncState.Ready, "Bob has the track");

        Assert.Null(await host.AddAiDriversAsync("gt3", new[] { new LobbyAiDriver("Robo", new LobbyAiDetails("ks_porsche_911", "red", "Porsche 911")) }));

        await Eventually(() => File.Exists(Path.Combine(driverContents.Last().Root, "cars", "ks_porsche_911", "data.acd"))
            && bob.Me!.Content?.State == ContentSyncState.Ready, "Bob has the AI car");
        Assert.Equal("Porsche 911", bob.Snapshot!.Drivers.Single(d => d.IsAi).Ai!.CarName);

        // The host drags Robo in front of Bob.
        var robo = host.Snapshot!.Drivers.Single(d => d.IsAi).SlotId;
        await host.MoveDriverAsync(robo, "gt3", bob.MySlotId);
        await Eventually(() => bob.Snapshot!.Drivers.Select(d => d.Name).SequenceEqual(new[] { "Hosty", "Robo", "Bob" }), "Bob sees the new order");
    }

    [Fact]
    public async Task Cars_AreTheHosts_AndOnlyThoseCanBePicked()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");

        var cars = await bob.GetCarsAsync();
        Assert.Equal(new LobbyCarOption("ks_mx5", "Mazda MX-5"), Assert.Single(cars));
        Assert.Equal(new[] { "blue", "red" }, await bob.GetSkinsAsync("ks_mx5"));
        Assert.Empty(await bob.GetSkinsAsync(@"..\..\Windows"));

        Assert.NotNull(await bob.ChooseCarAsync("ks_ferrari", null));
        Assert.NotNull(await bob.ChooseCarAsync("ks_mx5", "green"));
        Assert.Null(await bob.ChooseCarAsync("KS_MX5", "red"));

        await Eventually(() => host.Snapshot!.Drivers.Any(d => d.Name == "Bob" && d.Car == new LobbyCarChoice("ks_mx5", "red", "Mazda MX-5")),
            "host sees Bob's car");
    }

    [Fact]
    public async Task PickingACar_DownloadsItFromTheHost()
    {
        var bob = NewClient();
        await bob.JoinAsync(Address, "Bob", "p-bob");
        await Eventually(() => bob.Me?.Content?.State == ContentSyncState.Ready, "Bob has the track");

        Assert.Null(await bob.ChooseCarAsync("ks_mx5", "blue"));

        var kn5 = Path.Combine(driverContents.Last().Root, "cars", "ks_mx5", "mx5.kn5");
        await Eventually(() => bob.Me!.Content?.State == ContentSyncState.Ready && File.Exists(kn5), "Bob has the MX-5");
        Assert.Equal(20_000, new FileInfo(kn5).Length);

        await bob.SetReadyAsync(true);
        await Eventually(() => host.Snapshot!.Drivers.Single(d => d.Name == "Bob").IsReady, "Bob is ready");
    }
}
