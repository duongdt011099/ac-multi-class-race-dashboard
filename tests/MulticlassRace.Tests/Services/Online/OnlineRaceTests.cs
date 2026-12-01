using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MulticlassRace.Builders;
using MulticlassRace.Models;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Online;
using MulticlassRace.Tests.Support;

namespace MulticlassRace.Tests.Services.Online;

public sealed class OnlineRaceConfigTests
{
    private static AcServerRace Race(LobbyRaceSettings settings, params AcServerEntry[] entries) =>
        new("Hosty's race", settings, entries, "secret", "admin");

    [Fact]
    public void ServerConfig_IsLanOnly_WithTheRacesTrackCarsAndPassword()
    {
        var config = AcServerConfigBuilder.BuildServerConfig(Race(
            new LobbyRaceSettings { TrackId = "ks_monza", LayoutId = "full", NumberOfLaps = 12, Weather = "7_heavy_clouds" },
            new AcServerEntry("Hosty", "ks_mx5", "red", "GT3", null),
            new AcServerEntry("Bob", "KS_MX5", "blue", "GT3", null),
            new AcServerEntry("Eve", "ks_porsche", "white", "GTE", null)));

        Assert.Contains("REGISTER_TO_LOBBY=0\r\n", config);
        Assert.Contains("TRACK=ks_monza\r\n", config);
        Assert.Contains("CONFIG_TRACK=full\r\n", config);
        Assert.Contains("CARS=ks_mx5;ks_porsche\r\n", config);
        Assert.Contains("PASSWORD=secret\r\n", config);
        Assert.Contains("MAX_CLIENTS=3\r\n", config);
        Assert.Contains("TCP_PORT=9600\r\n", config);
        Assert.Contains("HTTP_PORT=8081\r\n", config);
        Assert.Contains("[RACE]\r\nNAME=Race\r\nLAPS=12\r\n", config);
        Assert.Contains("GRAPHICS=7_heavy_clouds\r\n", config);
        Assert.DoesNotContain("[QUALIFY]", config);
        Assert.DoesNotContain("[PRACTICE]", config);
    }

    [Fact]
    public void ServerConfig_TimedRaceAndQualifying_AreTheServersOwn()
    {
        var config = AcServerConfigBuilder.BuildServerConfig(Race(
            new LobbyRaceSettings { TrackId = "spa", TimedRaceMinutes = 45, QualifyingEnabled = true, QualifyingMinutes = 15, Penalties = false },
            new AcServerEntry("Hosty", "ks_mx5", "red", null, null)));

        Assert.Contains("[QUALIFY]\r\nNAME=Qualify\r\nTIME=15\r\n", config);
        Assert.Contains("LAPS=0\r\nTIME=45\r\n", config);
        Assert.Contains("ALLOWED_TYRES_OUT=-1\r\n", config);
    }

    [Fact]
    public void EntryList_IsTheGridInOrder_WithSteamIds()
    {
        var list = AcServerConfigBuilder.BuildEntryList(new[]
        {
            new AcServerEntry("Hosty", "ks_mx5", "red", "GT3", "76561197960265729"),
            new AcServerEntry("Bob [x]\r\nGUID=1", "ks_mx5", "blue", "GT3", null)
        });

        Assert.StartsWith("[CAR_0]\r\nMODEL=ks_mx5\r\nSKIN=red\r\nSPECTATOR_MODE=0\r\nDRIVERNAME=Hosty\r\nTEAM=GT3\r\nGUID=76561197960265729\r\n", list);
        Assert.Contains("[CAR_1]\r\nMODEL=ks_mx5\r\nSKIN=blue\r\n", list);

        // A name cannot add lines or sections of its own.
        Assert.Contains("DRIVERNAME=Bob xGUID=1\r\n", list);
        Assert.Equal(2, list.Split("\r\nGUID=").Length - 1);
        Assert.Contains("TEAM=GT3\r\nGUID=\r\nBALLAST=0", list);
    }

    [Fact]
    public void RaceIni_JoinsTheHostsServer()
    {
        var ini = OnlineRaceIniBuilder.Build(new OnlineRaceJoin("192.168.1.10", 9600, 8081, "secret", "Bob", "ks_mx5", "blue", "ks_monza", "full", "76561197960265729"));

        Assert.Contains("[REMOTE]\r\nACTIVE=1\r\nSERVER_IP=192.168.1.10\r\nSERVER_PORT=9600\r\nSERVER_HTTP_PORT=8081\r\nNAME=Bob\r\n", ini);
        Assert.Contains("GUID=76561197960265729\r\nREQUESTED_CAR=ks_mx5\r\nPASSWORD=secret\r\n", ini);
        Assert.Contains("[RACE]\r\nMODEL=ks_mx5\r\nMODEL_CONFIG=\r\nSKIN=blue\r\nTRACK=ks_monza\r\nCONFIG_TRACK=full\r\n", ini);
        Assert.Contains("__MCR_ONLINE=1\r\n", ini);
    }

    [Theory]
    [InlineData(1UL, "76561197960265729")]
    [InlineData(0UL, null)]
    [InlineData(5_000_000_000UL, null)]
    public void SteamId_IsTheAccountOnTopOfTheIndividualBase(ulong account, string? expected) =>
        Assert.Equal(expected, SteamIdentity.FromAccountId(account));

    [Fact]
    public async Task CarCatalog_LeavesOutCarsWithoutPhysics()
    {
        using var game = new TestGameContent();
        game.AddCar("ks_mx5", ("data.acd", 400), ("ui/ui_car.json", 10));
        game.AddCar("mod_car", ("data/car.ini", 50));
        game.AddCar("unowned_dlc", ("ui/ui_car.json", 10));

        var cars = await new GameCarCatalog(game).GetCarsAsync();

        Assert.Equal(new[] { "ks_mx5", "mod_car" }, cars.Select(c => c.Car).Order());
    }

    [Fact]
    public void ServerContent_GetsTheCarsPhysicsAndTheLayoutsData_Only()
    {
        using var game = new TestGameContent();
        game.AddCar("ks_mx5", ("data.acd", 400), ("mx5.kn5", 5_000), ("skins/red/preview.jpg", 100));
        game.AddCar("mod_car", ("data/car.ini", 50), ("data/engine.ini", 60), ("mod.kn5", 5_000));
        game.AddTrack("ks_monza", ("full/data/surfaces.ini", 300), ("full/data/drs_zones.ini", 40), ("models_full.ini", 30), ("monza.kn5", 9_000), ("data/surfaces.ini", 10));
        var server = Path.Combine(Path.GetDirectoryName(game.Root)!, "server-content");

        OnlineRaceServer.CopyServerContent(game.Root, server, new AcServerRace("x",
            new LobbyRaceSettings { TrackId = "ks_monza", LayoutId = "full" },
            new[] { new AcServerEntry("A", "ks_mx5", "red", null, null), new AcServerEntry("B", "mod_car", "", null, null), new AcServerEntry("C", "../evil", "", null, null) },
            "p", "a"));

        var copied = Directory.EnumerateFiles(server, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(server, f).Replace('\\', '/'))
            .Order()
            .ToArray();

        Assert.Equal(new[]
        {
            "cars/ks_mx5/data.acd",
            "cars/mod_car/data/car.ini",
            "cars/mod_car/data/engine.ini",
            "tracks/ks_monza/full/data/drs_zones.ini",
            "tracks/ks_monza/full/data/surfaces.ini",
            "tracks/ks_monza/models_full.ini"
        }, copied);
    }
}

/// <summary>
/// The host's Start over a real (loopback) lobby: the grid goes to the race server, then every driver's dashboard
/// opens the game into it. The race server and the game are fakes.
/// </summary>
public sealed class OnlineRaceNetworkTests : IAsyncLifetime
{
    private sealed class FixedAddresses : ILanAddressProvider
    {
        public IReadOnlyList<LanAddress> GetAddresses() => new[] { new LanAddress("192.168.1.10", "Ethernet", true) };
    }

    private readonly TestGameContent hostContent = new();
    private readonly TestGameContent bobContent = new();
    private readonly TestDb db = new();
    private readonly TestDb bobDb = new();
    private readonly LobbyHostServer server;
    private readonly FakeOnlineRaceServer raceServer = new();
    private readonly FakeGameSessionLauncher hostGame = new();
    private readonly FakeGameSessionLauncher bobGame = new();
    private readonly FakeTrackService tracks = new();
    private readonly FakeSteamStatusService steam = new();
    private LobbyClient host = default!;
    private LobbyClient bob = default!;
    private OnlineRace hostRace = default!;
    private OnlineRace bobRace = default!;

    public OnlineRaceNetworkTests()
    {
        hostContent.AddTrack("ks_monza", TestGameContent.SmallTrack);
        hostContent.AddCar("ks_mx5", ("data.acd", 300), ("skins/red/preview.jpg", 100), ("skins/blue/preview.jpg", 100), ("mx5.kn5", 5_000));
        server = new LobbyHostServer(NullLoggerFactory.Instance, new FixedAddresses(), hostContent);
    }

    private OnlineRace NewRace(LobbyClient lobby, IOnlineRaceServer raceServer, FakeGameSessionLauncher game, string gameFolder, string steamId, TestDb db)
    {
        File.WriteAllText(Path.Combine(gameFolder, "acs.exe"), string.Empty);

        var services = new ServiceCollection();
        services.AddScoped(_ => db.CreateContext());
        services.AddScoped<MulticlassRace.Repositories.Abstractions.IAssettoCorsaGameConfigRepository, MulticlassRace.Repositories.AssettoCorsaGameConfigRepository>();
        services.AddScoped<MulticlassRace.Repositories.Abstractions.IQuickRaceRepository, MulticlassRace.Repositories.QuickRaceRepository>();
        services.AddScoped<MulticlassRace.Repositories.Abstractions.IImportedLuaResultRepository, MulticlassRace.Repositories.ImportedLuaResultRepository>();
        services.AddSingleton<MulticlassRace.Services.Races.RaceSessionChangeNotifier>();
        services.AddScoped<MulticlassRace.Services.QuickRace.IQuickRaceService, MulticlassRace.Services.QuickRace.QuickRaceService>();
        services.AddSingleton<ITrackService>(tracks);
        var provider = services.BuildServiceProvider();

        using (var context = db.CreateContext())
        {
            if (!context.AssettoCorsaGameConfigs.Any())
            {
                context.AssettoCorsaGameConfigs.Add(new AssettoCorsaGameConfig { AssettoCorsaGameConfigId = Guid.NewGuid(), GamePath = gameFolder });
                context.SaveChanges();
            }
        }

        var paths = new AssettoCorsaPathResolver(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<AssettoCorsaPathResolver>.Instance);
        return new OnlineRace(lobby, raceServer, paths, provider.GetRequiredService<IServiceScopeFactory>(), game, steam,
            new FakeSteamIdentity(steamId), NullLogger<OnlineRace>.Instance);
    }

    public async Task InitializeAsync()
    {
        host = new LobbyClient(server, NullLogger<LobbyClient>.Instance, steam: new FakeSteamIdentity("76561197960265729"));
        await host.HostAsync("Hosty", "p-host", new LobbyRaceSettings { TrackId = "ks_monza", TrackName = "Monza" }, port: 0,
            classes: new[] { new LobbyClass("gt3", "GT3", "#2563eb") });
        bob = new LobbyClient(new LobbyHostServer(NullLoggerFactory.Instance, new FixedAddresses()), NullLogger<LobbyClient>.Instance,
            bobContent.Downloader(), new FakeSteamIdentity("76561197960265730"));
        await bob.JoinAsync($"127.0.0.1:{server.Port}", "Bob", "p-bob");

        // Both dashboards use the host's game folder here: only the host's skins matter, and the game is a fake.
        hostRace = NewRace(host, raceServer, hostGame, Path.GetDirectoryName(hostContent.Root)!, "76561197960265729", db);
        bobRace = NewRace(bob, new FakeOnlineRaceServer(), bobGame, Path.GetDirectoryName(hostContent.Root)!, "76561197960265730", bobDb);
    }

    public async Task DisposeAsync()
    {
        hostRace.Dispose();
        bobRace.Dispose();
        await bob.DisposeAsync();
        await host.DisposeAsync();
        await server.DisposeAsync();
        hostContent.Dispose();
        bobContent.Dispose();
        db.Dispose();
        bobDb.Dispose();
    }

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

    private async Task EveryoneReadyAsync()
    {
        await Eventually(() => bob.Me?.Content?.State == ContentSyncState.Ready, "Bob has the track");
        Assert.Null(await host.ChooseCarAsync("ks_mx5", "red"));
        Assert.Null(await bob.ChooseCarAsync("ks_mx5", "blue"));
        await Eventually(() => bob.Me?.Content?.State == ContentSyncState.Ready && bob.Me.Car is not null, "Bob has the MX-5");
        await bob.SetReadyAsync(true);
        await Eventually(() => host.Snapshot!.Drivers.All(d => d.IsHost || d.IsReady), "Bob is ready");
    }

    [Fact]
    public async Task Start_RunsTheServerWithTheGrid_AndOpensTheGameOnEveryPc()
    {
        Assert.Equal("Choose your car first.", await hostRace.StartAsync());
        Assert.Empty(raceServer.Started);

        await EveryoneReadyAsync();
        Assert.Null(await hostRace.StartAsync());

        var race = Assert.Single(raceServer.Started);
        Assert.Equal(new[] { "Hosty", "Bob" }, race.Entries.Select(e => e.Name));
        Assert.Equal(new[] { "red", "blue" }, race.Entries.Select(e => e.Skin));
        Assert.Equal("76561197960265730", race.Entries[1].SteamId);
        Assert.Equal("GT3", race.Entries[1].Team);
        Assert.Equal("ks_monza", race.Settings.TrackId);

        await Eventually(() => hostGame.Launches.Count == 1 && bobGame.Launches.Count == 1, "both dashboards open the game");
        Assert.Contains("SERVER_IP=127.0.0.1\r\n", bobGame.Launches[0].RaceIni);
        Assert.Contains($"PASSWORD={race.Password}\r\n", bobGame.Launches[0].RaceIni);
        Assert.Contains("REQUESTED_CAR=ks_mx5\r\n", bobGame.Launches[0].RaceIni);
        Assert.Contains("NAME=Bob\r\n", bobGame.Launches[0].RaceIni);
        Assert.Contains("NAME=Hosty\r\n", hostGame.Launches[0].RaceIni);

        // While the race is on, the grid stays as it is.
        Assert.Equal(LobbyRacePhase.Running, bob.Snapshot!.Race!.Phase);
        Assert.NotNull(await bob.ChooseCarAsync("ks_mx5", "red"));

        // Back to the lobby: the server stops and everyone gets ready again for the next race.
        await hostRace.EndAsync();
        Assert.Equal(1, raceServer.Stops);
        await Eventually(() => bob.Snapshot!.Race is null && bob.Me?.IsReady == false, "Bob is back in the lobby");
        Assert.Contains(bob.Chat, m => m.Text == "The race is over. Back to the lobby.");
    }

    [Fact]
    public async Task TheServersResults_AreSharedWithTheLobby_AndKeptInEveryonesHistory()
    {
        await EveryoneReadyAsync();
        Assert.Null(await hostRace.StartAsync());

        var folder = Path.Combine(Path.GetTempPath(), $"mcr-results-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);

        try
        {
            // The file is seen while the server is still writing it; it is read once whole.
            var qualifying = Path.Combine(folder, "2026_12_1_20_0_QUALIFY.json");
            await File.WriteAllTextAsync(qualifying, "{ \"Type\": \"QUA");
            raceServer.WriteResult(qualifying);
            await Task.Delay(100);
            await File.WriteAllTextAsync(qualifying, AcServerResultSamples.Qualifying);

            var race = Path.Combine(folder, "2026_12_1_20_30_RACE.json");
            await File.WriteAllTextAsync(race, AcServerResultSamples.Race);
            raceServer.WriteResult(race);

            await Eventually(() => bob.Snapshot?.LastResult is not null, "the result reaches Bob");
            var shared = bob.Snapshot!.LastResult!;
            Assert.Equal(new[] { "Eve", "Hosty", "Bob" }, shared.Rows.Select(r => r.Name));
            Assert.Equal(1, shared.Rows.Single(r => r.Name == "Bob").QualifyingPosition);
            Assert.Equal("Monza", shared.TrackName);

            await Eventually(() => hostRace.SavedResultId == shared.ResultId && bobRace.SavedResultId == shared.ResultId, "both dashboards keep it");
            Assert.Contains(bob.Chat, m => m.Text == "The results are in: Eve won.");

            var hosts = await new MulticlassRace.Services.QuickRace.QuickRaceService(
                new MulticlassRace.Repositories.QuickRaceRepository(db.CreateContext()),
                new MulticlassRace.Repositories.ImportedLuaResultRepository(db.CreateContext()),
                new MulticlassRace.Services.Races.RaceSessionChangeNotifier()).GetHistoryAsync();
            var bobs = await new MulticlassRace.Services.QuickRace.QuickRaceService(
                new MulticlassRace.Repositories.QuickRaceRepository(bobDb.CreateContext()),
                new MulticlassRace.Repositories.ImportedLuaResultRepository(bobDb.CreateContext()),
                new MulticlassRace.Services.Races.RaceSessionChangeNotifier()).GetHistoryAsync();

            Assert.Equal(2, Assert.Single(hosts).HumanPosition);
            Assert.Equal(3, Assert.Single(bobs).HumanPosition);
            Assert.Equal("GT3", bobs[0].HumanClassName);
            Assert.Equal(2, bobs[0].HumanClassPosition);
            Assert.True(hostRace.IsMine(shared.Rows[1]));
            Assert.False(hostRace.IsMine(shared.Rows[2]));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task AServerThatDoesNotStart_PutsTheLobbyBack_AndSaysWhy()
    {
        await EveryoneReadyAsync();
        raceServer.FailWith = "Port 9600 is in use.";

        Assert.Equal("Port 9600 is in use.", await hostRace.StartAsync());

        await Eventually(() => bob.Snapshot!.Race is null, "the race is called off");
        Assert.Empty(bobGame.Launches);
        Assert.Contains(bob.Chat, m => m.Text == "The race could not go on: Port 9600 is in use.");
    }

    [Fact]
    public async Task TheServerStoppingByItself_EndsTheRace()
    {
        await EveryoneReadyAsync();
        Assert.Null(await hostRace.StartAsync());
        await Eventually(() => bob.Snapshot!.Race?.Phase == LobbyRacePhase.Running, "the race is on");

        raceServer.Exit(null);

        await Eventually(() => bob.Snapshot!.Race is null, "back to the lobby");
    }

    [Fact]
    public async Task Start_NeedsSteam_AndEnoughPits()
    {
        await EveryoneReadyAsync();

        steam.Running = false;
        Assert.Contains("Steam is not running", await hostRace.StartAsync());

        steam.Running = true;
        tracks.PitCount = 1;
        Assert.Contains("1 pits", await hostRace.StartAsync());
        Assert.Empty(raceServer.Started);
        Assert.Null(host.Snapshot!.Race);
    }
}
