using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Online;
using MulticlassRace.Tests.Support;
using OnlinePage = multi_class_race_dashboard.Components.Pages.Online;

namespace MulticlassRace.Tests.Pages;

/// <summary>The Online tab against a real lobby on a free loopback port.</summary>
public class OnlinePageTests : PageTestContext
{
    private sealed class FixedAddresses : ILanAddressProvider
    {
        public IReadOnlyList<LanAddress> GetAddresses() => new[] { new LanAddress("192.168.1.10", "Ethernet", true) };
    }

    private sealed class FakeNetworkCheck : IHostNetworkCheck
    {
        public NetworkCheckReport Report { get; set; } = new(new[]
        {
            new NetworkCheckItem("Lobby port (TCP 9650)", NetworkCheckStatus.Fail, "Windows Firewall will block drivers.")
        });

        public int FixRequests { get; private set; }

        public Task<NetworkCheckReport> RunAsync() => Task.FromResult(Report);

        public Task<FirewallFixOutcome> AddFirewallRulesAsync()
        {
            FixRequests++;
            Report = new NetworkCheckReport(new[] { new NetworkCheckItem("Lobby port (TCP 9650)", NetworkCheckStatus.Pass, "Windows Firewall lets drivers in.") });
            return Task.FromResult(FirewallFixOutcome.Added);
        }
    }

    private readonly FakeNetworkCheck networkCheck = new();
    private readonly TestGameContent myContent = new();
    private readonly TestGameContent hostContent = new();
    private readonly LobbyHostServer server;
    private readonly LobbyClient lobby;
    private readonly List<LobbyClient> others = new();
    private readonly FakeOnlineRaceServer raceServer = new();
    private readonly FakeGameSessionLauncher game = new();

    public OnlinePageTests()
    {
        hostContent.AddTrack("nordschleife", TestGameContent.SmallTrack);
        hostContent.AddTrack("spa", TestGameContent.SmallTrack);
        hostContent.AddCar("ks_mx5", ("data.acd", 300), ("skins/red/preview.jpg", 100), ("mx5.kn5", 5_000));
        server = new LobbyHostServer(NullLoggerFactory.Instance, new FixedAddresses(), myContent) { ListenPort = 0 };
        lobby = new LobbyClient(server, NullLogger<LobbyClient>.Instance, myContent.Downloader());
        Services.AddSingleton(lobby);
        Services.AddSingleton<IHostNetworkCheck>(networkCheck);
        Services.AddSingleton<ILanAddressProvider>(new FixedAddresses());
        Services.AddSingleton<OnlineProfileStore>();
        Services.AddSingleton(raceServer);
        Services.AddSingleton<IOnlineRaceServer>(raceServer);
        Services.AddSingleton<ISteamIdentity>(new FakeSteamIdentity());
        Services.AddSingleton(game);
        Services.AddSingleton<IGameSessionLauncher>(game);
        Services.AddSingleton<OnlineRace>();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var other in others)
            {
                other.Dispose();
            }

            lobby.Dispose();
            server.Dispose();
            myContent.Dispose();
            hostContent.Dispose();
        }

        base.Dispose(disposing);
    }

    private OnlineProfileStore Profile => Services.GetRequiredService<OnlineProfileStore>();

    /// <summary>Another driver's dashboard; its game folder already has the tracks the tests use.</summary>
    private LobbyClient OtherDriver()
    {
        var client = new LobbyClient(new LobbyHostServer(NullLoggerFactory.Instance, new FixedAddresses()),
            NullLogger<LobbyClient>.Instance, hostContent.Downloader());
        others.Add(client);
        return client;
    }

    /// <summary>Another dashboard hosting a lobby, with the tracks the tests use in its game folder.</summary>
    private (LobbyHostServer Server, LobbyClient Client) OtherHost()
    {
        var hostServer = new LobbyHostServer(NullLoggerFactory.Instance, new FixedAddresses(), hostContent) { ListenPort = 0 };
        var hostClient = new LobbyClient(hostServer, NullLogger<LobbyClient>.Instance);
        others.Add(hostClient);
        return (hostServer, hostClient);
    }

    [Fact]
    public void FirstVisit_AsksForANickname_AndSavesIt()
    {
        var cut = RenderComponent<OnlinePage>();

        cut.Find("#online-nickname").Input("  Speedy   Gonzales ");
        cut.FindAll(".wec-modal__btn--primary").Single(b => b.TextContent.Trim() == "Save").Click();

        cut.WaitForAssertion(() => Assert.Equal("Speedy Gonzales", cut.Find(".wec-online-identity__name").TextContent));
        Assert.Empty(cut.FindAll("#online-nickname"));
        Assert.Equal("Speedy Gonzales", Profile.GetNicknameAsync().Result);
    }

    [Fact]
    public void InvalidNickname_IsExplained_AndNotSaved()
    {
        var cut = RenderComponent<OnlinePage>();

        cut.Find("#online-nickname").Input("X");
        cut.FindAll(".wec-modal__btn--primary").Single(b => b.TextContent.Trim() == "Save").Click();

        Assert.Contains("2 to 24", cut.Find(".wec-online-error").TextContent);
        Assert.Null(Profile.GetNicknameAsync().Result);
    }

    [Fact]
    public async Task CreateLobby_ShowsTheNetworkCheck_ThenTheLobbyWithItsAddress()
    {
        await Profile.SetNicknameAsync("Hosty");
        var cut = RenderComponent<OnlinePage>();

        cut.FindAll(".wec-toolbar__btn").Single(b => b.TextContent.Contains("Create lobby")).Click();

        cut.WaitForAssertion(() => Assert.Contains("Windows Firewall will block drivers.", cut.Markup));
        Assert.Contains("Create anyway", cut.Markup);

        cut.FindAll("button").Single(b => b.TextContent.Contains("Add firewall rules")).Click();
        cut.WaitForAssertion(() => Assert.Contains("Firewall rules added.", cut.Markup));
        Assert.Equal(1, networkCheck.FixRequests);

        cut.FindAll(".wec-modal__btn--primary").Single(b => b.TextContent.Trim() == "Create lobby").Click();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".wec-lobby-driver")), TimeSpan.FromSeconds(10));
        Assert.Contains("192.168.1.10", cut.Find(".wec-online-address").TextContent);
        var row = cut.Find(".wec-lobby-driver");
        Assert.Contains("Hosty", row.TextContent);
        Assert.Contains("Host", row.TextContent);
        Assert.NotEmpty(cut.FindAll(".wec-online-lobby__settings .wec-qr-settings"));
    }

    [Fact]
    public async Task Host_SeesJoinedDrivers_WithKickButtons()
    {
        await Profile.SetNicknameAsync("Hosty");
        myContent.AddCar("ks_mx5", ("data.acd", 300), ("skins/red/preview.jpg", 100), ("mx5.kn5", 5_000));
        await lobby.HostAsync("Hosty", "p-host", new LobbyRaceSettings());
        var cut = RenderComponent<OnlinePage>();

        var bob = OtherDriver();
        await bob.JoinAsync($"127.0.0.1:{server.Port}", "Bob", "p-bob");

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".wec-lobby-driver").Count), TimeSpan.FromSeconds(10));
        var bobRow = cut.FindAll(".wec-lobby-driver").Single(r => r.TextContent.Contains("Bob"));
        Assert.Contains("127.0.0.1", bobRow.TextContent);
        Assert.NotNull(bobRow.QuerySelector("button[aria-label='Kick Bob']"));
        cut.WaitForAssertion(() => Assert.Contains("Bob joined the lobby.", cut.Find(".wec-lobby-chat").TextContent));

        Assert.Null(await bob.ChooseCarAsync("ks_mx5", "red"));
        // The car shows as a picture in its skin; its name only on hover.
        cut.WaitForAssertion(() => Assert.Equal("ks_mx5 (red)",
            cut.FindAll(".wec-lobby-driver").Single(r => r.TextContent.Contains("Bob")).QuerySelector(".wec-lobby-driver__car [title]")!.GetAttribute("title")), TimeSpan.FromSeconds(10));
        Assert.DoesNotContain("ks_mx5", cut.FindAll(".wec-lobby-driver").Single(r => r.TextContent.Contains("Bob")).QuerySelector(".wec-lobby-driver__car")!.TextContent);
        await Task.Run(async () =>
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (bob.Me?.Content?.State != ContentSyncState.Ready && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }
        });

        await bob.SetReadyAsync(true);
        cut.WaitForAssertion(() => Assert.Contains("wec-lobby-driver--ready",
            cut.FindAll(".wec-lobby-driver").Single(r => r.TextContent.Contains("Bob")).ClassName), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task JoinedDriver_SeesReadOnlySettings_AndCanGetReadyAndChat()
    {
        var (hostServer, hostClient) = OtherHost();
        await hostClient.HostAsync("Hosty", "p-host",
            new LobbyRaceSettings { TrackId = "nordschleife", TrackName = "Nordschleife", NumberOfLaps = 3 });

        await Profile.SetNicknameAsync("Bob");
        await Profile.SetLastAddressAsync($"127.0.0.1:{hostServer.Port}");
        var cut = RenderComponent<OnlinePage>();

        cut.FindAll("button[type=submit]").Single(b => b.TextContent.Contains("Join")).Click();

        cut.WaitForAssertion(() => Assert.Contains("Nordschleife", cut.Find(".wec-lobby-summary").TextContent), TimeSpan.FromSeconds(10));
        Assert.Contains("3 laps", cut.Find(".wec-lobby-summary").TextContent);
        Assert.Contains("not installed", cut.Find(".wec-lobby-summary").TextContent);
        Assert.Empty(cut.FindAll(".wec-qr-settings"));
        Assert.Empty(cut.FindAll("button[aria-label^='Kick']"));

        // The track comes from the host first, behind the download popup; the lobby opens once it is done.
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")), TimeSpan.FromSeconds(10));
        Assert.True(File.Exists(Path.Combine(myContent.TrackFolder("nordschleife"), "track.kn5")));
        Assert.DoesNotContain("wec-lobby-driver--syncing", cut.FindAll(".wec-lobby-driver").Single(r => r.TextContent.Contains("Bob")).ClassName);

        // No car yet, so no ready: the car picker lists the host's cars, with a hint for the ones this PC lacks.
        Assert.True(cut.Find(".wec-online-ready button").HasAttribute("disabled"));
        cut.FindAll(".wec-online-car button").Single(b => b.TextContent.Contains("Choose car")).Click();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#lobby-car option[value='ks_mx5']")), TimeSpan.FromSeconds(10));
        cut.Find("#lobby-car").Change("ks_mx5");
        cut.WaitForAssertion(() => Assert.Contains("not on your PC", cut.Find(".wec-lobby-carpick__note").TextContent));
        cut.WaitForAssertion(() => Assert.Equal("red", cut.Find("#lobby-skin").GetAttribute("value")));
        cut.FindAll(".wec-modal__btn--primary").Single(b => b.TextContent.Contains("Download and race")).Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#lobby-car")), TimeSpan.FromSeconds(10));
        cut.WaitForAssertion(() => Assert.True(File.Exists(Path.Combine(myContent.Root, "cars", "ks_mx5", "mx5.kn5"))), TimeSpan.FromSeconds(10));
        cut.WaitForAssertion(() => Assert.False(cut.Find(".wec-online-ready button").HasAttribute("disabled")), TimeSpan.FromSeconds(10));
        Assert.Empty(cut.FindAll(".wec-update-progress"));
        Assert.Contains("ks_mx5", cut.Find(".wec-online-car").TextContent);

        cut.FindAll(".wec-online-ready button").Single().Click();
        cut.WaitForAssertion(() => Assert.Contains("wec-lobby-driver--ready",
            cut.FindAll(".wec-lobby-driver").Single(r => r.TextContent.Contains("Bob")).ClassName), TimeSpan.FromSeconds(10));

        cut.Find(".wec-lobby-chat__form input").Input("gl hf");
        cut.Find(".wec-lobby-chat__form").Submit();
        await Task.Run(async () =>
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!hostClient.Chat.Any(m => m.Text == "gl hf") && DateTime.UtcNow < deadline)
            {
                await Task.Delay(25);
            }
        });
        Assert.Contains(hostClient.Chat, m => m.Text == "gl hf" && m.SenderName == "Bob");

        await hostClient.LeaveAsync();
        cut.WaitForAssertion(() => Assert.Contains("The host closed the lobby.", cut.Markup), TimeSpan.FromSeconds(10));
        hostServer.Dispose();
    }

    [Theory]
    [InlineData(null, "Not picked yet", false)]
    [InlineData("gp", "Grand Prix", true)]
    public async Task JoinedDriver_OnATrackMadeOfLayouts_SeesPicturesOnlyOnceTheHostPicksOne(string? layout, string label, bool preview)
    {
        var (hostServer, hostClient) = OtherHost();
        await hostClient.HostAsync("Hosty", "p-host", new LobbyRaceSettings
        {
            TrackId = "spa", TrackName = "Spa-Francorchamps", LayoutId = layout, LayoutName = layout is null ? null : "Grand Prix"
        });

        await Profile.SetNicknameAsync("Bob");
        await Profile.SetLastAddressAsync($"127.0.0.1:{hostServer.Port}");
        var cut = RenderComponent<OnlinePage>();
        cut.FindAll("button[type=submit]").Single(b => b.TextContent.Contains("Join")).Click();

        cut.WaitForAssertion(() => Assert.Contains(label, cut.Find(".wec-lobby-summary").TextContent), TimeSpan.FromSeconds(10));
        Assert.Equal(preview, cut.FindAll(".wec-lobby-summary .wec-track-preview").Count == 1);

        await hostClient.LeaveAsync();
        hostServer.Dispose();
    }

    private static void OpenClassPopup(IRenderedComponent<OnlinePage> cut, string label) =>
        cut.FindAll(".wec-online-mine__row .wec-toolbar__btn").Single(b => b.TextContent.Contains(label)).Click();

    [Fact]
    public async Task Host_SetsUpClasses_InThePopup_AndTheyAreRemembered()
    {
        await Profile.SetNicknameAsync("Hosty");
        await lobby.HostAsync("Hosty", "p-host", new LobbyRaceSettings());
        var cut = RenderComponent<OnlinePage>();
        await cut.InvokeAsync(() => OpenClassPopup(cut, "Class Setup"));
        await cut.InvokeAsync(() => cut.FindAll(".wec-qr-mode__btn").Single(b => b.TextContent.Contains("Custom classes")).Click());
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".wec-modal .wec-qr-col")), TimeSpan.FromSeconds(10));

        await cut.InvokeAsync(() => cut.FindAll(".wec-modal .wec-toolbar__btn").Single(b => b.TextContent.Contains("Add Class")).Click());
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".wec-modal .wec-qr-col").Count), TimeSpan.FromSeconds(10));

        await cut.InvokeAsync(() => cut.FindAll(".wec-modal button[aria-label='Rename class']")[0].Click());
        await cut.InvokeAsync(() => cut.Find(".wec-modal .wec-qr-col__rename").Change("Hypercar"));

        await cut.InvokeAsync(() => cut.FindAll(".wec-modal__btn--primary").Single(b => b.TextContent.Trim() == "Done").Click());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")), TimeSpan.FromSeconds(5));

        cut.WaitForAssertion(() => Assert.Contains("Hypercar", cut.Find(".wec-online-mine__row").TextContent), TimeSpan.FromSeconds(10));
        Assert.Contains("Hypercar", cut.Find(".wec-lobby-driver").TextContent);
        Assert.Empty(cut.FindAll(".wec-online-lobby__settings .wec-tab"));

        var saved = await Profile.GetHostClassSetupAsync();
        Assert.Equal(LobbyClassMode.Custom, saved!.Mode);
        Assert.Equal(new[] { "Hypercar", "Class 2" }, saved.CustomClasses.Select(c => c.Name));
    }

    [Fact]
    public async Task JoinedDriver_CannotEditClasses_ButMovesThemselves()
    {
        var (hostServer, hostClient) = OtherHost();
        await hostClient.HostAsync("Hosty", "p-host", new LobbyRaceSettings(),
            classes: new[] { new LobbyClass("gt3", "GT3", "#2563eb"), new LobbyClass("lmp2", "LMP2", "#16a34a") });

        await Profile.SetNicknameAsync("Bob");
        await Profile.SetLastAddressAsync($"127.0.0.1:{hostServer.Port}");
        var cut = RenderComponent<OnlinePage>();
        cut.FindAll("button[type=submit]").Single(b => b.TextContent.Contains("Join")).Click();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".wec-online-mine__row")), TimeSpan.FromSeconds(10));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")), TimeSpan.FromSeconds(10));
        Assert.DoesNotContain(cut.FindAll(".wec-toolbar__btn"), b => b.TextContent.Contains("Class Setup"));
        await cut.InvokeAsync(() => OpenClassPopup(cut, "Choose class"));

        Assert.Contains("Choose Class", cut.Find(".wec-modal__header").TextContent);
        Assert.Empty(cut.FindAll(".wec-modal .wec-qr-mode"));
        Assert.Empty(cut.FindAll(".wec-modal .wec-qr-col__color"));
        Assert.Empty(cut.FindAll(".wec-lobby-class__move"));

        // Bob was placed in LMP2 (the emptier class, the host is in GT3); he moves to GT3.
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".wec-lobby-class__join")), TimeSpan.FromSeconds(10));
        var join = cut.Find(".wec-lobby-class__join");
        Assert.Contains("GT3", join.TextContent);
        await cut.InvokeAsync(() => cut.Find(".wec-lobby-class__join").Click());

        cut.WaitForAssertion(() => Assert.Equal("gt3", hostClient.Snapshot!.Drivers.Single(d => d.Name == "Bob").ClassId), TimeSpan.FromSeconds(10));
        cut.WaitForAssertion(() => Assert.Contains("LMP2", cut.Find(".wec-lobby-class__join").TextContent), TimeSpan.FromSeconds(10));

        await hostClient.LeaveAsync();
        hostServer.Dispose();
    }

    [Fact]
    public async Task JoinedDriver_WhoseHostLacksTheTrack_IsHeldInTheDownloadPopup_AndCanLeave()
    {
        var (hostServer, hostClient) = OtherHost();
        await hostClient.HostAsync("Hosty", "p-host", new LobbyRaceSettings { TrackId = "not_on_host", TrackName = "Missing Ring" });

        await Profile.SetNicknameAsync("Bob");
        await Profile.SetLastAddressAsync($"127.0.0.1:{hostServer.Port}");
        var cut = RenderComponent<OnlinePage>();
        cut.FindAll("button[type=submit]").Single(b => b.TextContent.Contains("Join")).Click();

        cut.WaitForAssertion(() => Assert.Contains("Download failed", cut.Find(".wec-modal").TextContent), TimeSpan.FromSeconds(10));
        Assert.Contains("Missing Ring", cut.Find(".wec-modal").TextContent);
        Assert.Contains("does not have", cut.Find(".wec-modal").TextContent);
        Assert.NotNull(cut.FindAll(".wec-modal__btn").SingleOrDefault(b => b.TextContent.Trim() == "Try again"));

        // Everyone sees Bob greyed out with what is holding him up.
        await Task.Run(async () =>
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (hostClient.Snapshot!.Drivers.All(d => d.Content?.State != ContentSyncState.Failed) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(25);
            }
        });
        Assert.Equal(ContentSyncState.Failed, hostClient.Snapshot!.Drivers.Single(d => d.Name == "Bob").Content!.State);
        Assert.Contains("wec-lobby-driver--syncing", cut.FindAll(".wec-lobby-driver").Single(r => r.TextContent.Contains("Bob")).ClassName);

        await cut.InvokeAsync(() => cut.FindAll(".wec-modal__btn").Single(b => b.TextContent.Trim() == "Leave lobby").Click());
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".wec-online-start")), TimeSpan.FromSeconds(10));

        await hostClient.LeaveAsync();
        hostServer.Dispose();
    }

    [Fact]
    public async Task DriverStillDownloading_ShowsGreyedOutWithPercentage()
    {
        var driver = new LobbyDriver("s1", "Bob", "10.0.0.2", false, false, true, null,
            new LobbyContentStatus(ContentSyncState.Downloading, 450, 1000));
        var done = driver with { SlotId = "s2", Name = "Eve", Content = LobbyContentStatus.Ready };

        var cut = RenderComponent<multi_class_race_dashboard.Components.Features.Online.LobbyDriverList>(p => p
            .Add(x => x.Drivers, new[] { driver, done }));

        var bob = cut.FindAll(".wec-lobby-driver").Single(r => r.TextContent.Contains("Bob"));
        Assert.Contains("wec-lobby-driver--syncing", bob.ClassName);
        Assert.Contains("Downloading 45%", bob.TextContent);

        var eve = cut.FindAll(".wec-lobby-driver").Single(r => r.TextContent.Contains("Eve"));
        Assert.DoesNotContain("wec-lobby-driver--syncing", eve.ClassName);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ClassSetup_HasNoAiDrivers_OnlyThePeopleInTheLobby()
    {
        DriverService.Drivers.Add(FakeDriverService.Driver("Max Verstappen", teamName: "Red Bull"));

        // Hosting started before the page opened (the host left the tab and came back): the page still knows the setup.
        var setup = new LobbyClassSetup
        {
            Mode = LobbyClassMode.Custom,
            CustomClasses = { new LobbyClass("gt3", "GT3", "#2563eb"), new LobbyClass("lmp2", "LMP2", "#16a34a") }
        };
        await Profile.SetHostClassSetupAsync(setup);
        await Profile.SetNicknameAsync("Hosty");
        await lobby.HostAsync("Hosty", "p-host", new LobbyRaceSettings(), classes: setup.CustomClasses);
        var cut = RenderComponent<OnlinePage>();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".wec-online-mine__row")), TimeSpan.FromSeconds(10));

        await cut.InvokeAsync(() => OpenClassPopup(cut, "Class Setup"));
        Assert.Equal(2, cut.FindAll(".wec-modal .wec-qr-col").Count);

        // Online races have no AI: nothing adds, edits or counts them, and the team drivers are not offered.
        Assert.Empty(cut.FindAll(".wec-modal .wec-lobby-class__add-ai"));
        Assert.Empty(cut.FindAll(".wec-modal .wec-qr-row--clickable"));
        Assert.Empty(cut.FindAll(".bi-robot"));
        Assert.DoesNotContain("AI", cut.Find(".wec-qr-mode__summary").TextContent);
        Assert.DoesNotContain("Max Verstappen", cut.Markup);
        Assert.Contains($"(1/{LobbyProtocol.MaxDrivers})", cut.Find(".wec-lobby-drivers__head").TextContent);
    }

    [Fact]
    public async Task DownloadPopup_ShowsFilesReady_ThenClosesWithItsAnimation()
    {
        var status = LobbyContentStatus.Pending;
        var finished = 0;

        var cut = RenderComponent<multi_class_race_dashboard.Components.Features.Online.LobbyDownloadModal>(p => p
            .Add(x => x.Status, status)
            .Add(x => x.TrackName, "Spa")
            .Add(x => x.OnFinished, () => finished++));

        Assert.Contains("Verifying files", cut.Markup);

        cut.SetParametersAndRender(p => p.Add(x => x.Status, LobbyContentStatus.Ready));
        Assert.Contains("Files ready", cut.Markup);
        Assert.Equal(0, finished);

        cut.WaitForAssertion(() => Assert.Contains("wec-modal-overlay--closing", cut.Markup), TimeSpan.FromSeconds(5));

        // Nothing renders after the closing callback, so this is polled rather than waited for on a render.
        for (var waited = 0; finished == 0 && waited < 5000; waited += 25)
        {
            await Task.Delay(25);
        }

        Assert.Equal(1, finished);
    }

    [Fact]
    public async Task Host_DragsDriversAndClassesInClassSetup()
    {
        var setup = new LobbyClassSetup
        {
            Mode = LobbyClassMode.Custom,
            CustomClasses = { new LobbyClass("gt3", "GT3", "#2563eb"), new LobbyClass("lmp2", "LMP2", "#16a34a") }
        };
        await Profile.SetHostClassSetupAsync(setup);
        await Profile.SetNicknameAsync("Hosty");
        await lobby.HostAsync("Hosty", "p-host", new LobbyRaceSettings(), classes: setup.CustomClasses);
        await OtherDriver().JoinAsync($"127.0.0.1:{server.Port}", "Robo One", "p-one");
        await OtherDriver().JoinAsync($"127.0.0.1:{server.Port}", "Robo Two", "p-two");
        for (var waited = 0; lobby.Snapshot!.Drivers.Count < 3 && waited < 10_000; waited += 25)
        {
            await Task.Delay(25);
        }

        // Joining drivers go to the emptiest class; put both at the back of GT3, Robo One first.
        var one = lobby.Snapshot!.Drivers.Single(d => d.Name == "Robo One").SlotId;
        var two = lobby.Snapshot!.Drivers.Single(d => d.Name == "Robo Two").SlotId;
        await lobby.MoveDriverAsync(one, "lmp2", null);
        await lobby.MoveDriverAsync(two, "lmp2", null);
        await lobby.MoveDriverAsync(one, "gt3", null);
        await lobby.MoveDriverAsync(two, "gt3", null);

        var cut = RenderComponent<OnlinePage>();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".wec-online-mine__row")), TimeSpan.FromSeconds(10));
        await cut.InvokeAsync(() => OpenClassPopup(cut, "Class Setup"));
        string Slot(string name) => lobby.Snapshot!.Drivers.Single(d => d.Name == name).SlotId;

        // The drivers joined and were moved over the network: wait until the page shows where they ended up.
        cut.WaitForAssertion(() => Assert.Equal(new[] { Slot("Hosty"), Slot("Robo One"), Slot("Robo Two") },
            cut.FindAll(".wec-qr-col[data-class='gt3'] .wec-qr-row").Select(r => r.GetAttribute("data-slot"))), TimeSpan.FromSeconds(10));

        // Drag Robo Two onto Robo One: it takes Robo One's place.
        await cut.InvokeAsync(() => cut.Find($".wec-qr-row[data-slot='{Slot("Robo Two")}']").DragStart());
        await cut.InvokeAsync(() => cut.Find($".wec-qr-row[data-slot='{Slot("Robo One")}']").Drop());
        cut.WaitForAssertion(() => Assert.Equal(new[] { "Hosty", "Robo Two", "Robo One" },
            lobby.Snapshot!.Drivers.Select(d => d.Name)), TimeSpan.FromSeconds(10));

        // Drag Robo One into the empty LMP2 column.
        await cut.InvokeAsync(() => cut.Find($".wec-qr-row[data-slot='{Slot("Robo One")}']").DragStart());
        await cut.InvokeAsync(() => cut.Find(".wec-qr-col[data-class='lmp2']").Drop());
        cut.WaitForAssertion(() => Assert.Equal("lmp2", lobby.Snapshot!.Drivers.Single(d => d.Name == "Robo One").ClassId), TimeSpan.FromSeconds(10));

        // Drag the LMP2 header onto GT3: the classes swap, for everyone.
        await cut.InvokeAsync(() => cut.Find(".wec-qr-col[data-class='lmp2'] .wec-qr-col__head").DragStart());
        await cut.InvokeAsync(() => cut.Find(".wec-qr-col[data-class='gt3']").Drop());
        cut.WaitForAssertion(() => Assert.Equal(new[] { "lmp2", "gt3" }, lobby.Snapshot!.ClassList.Select(c => c.ClassId)), TimeSpan.FromSeconds(10));
        Assert.Equal(new[] { "lmp2", "gt3" }, (await Profile.GetHostClassSetupAsync())!.ClassOrder);
    }

    [Fact]
    public async Task Host_StartsTheRace_WhenEveryoneIsReady_AndCanEndIt()
    {
        var gameFolder = Path.GetDirectoryName(myContent.Root)!;
        File.WriteAllText(Path.Combine(gameFolder, "acs.exe"), string.Empty);
        using (var context = Db.CreateContext())
        {
            context.AssettoCorsaGameConfigs.Add(new MulticlassRace.Models.AssettoCorsaGameConfig { AssettoCorsaGameConfigId = Guid.NewGuid(), GamePath = gameFolder });
            context.SaveChanges();
        }

        myContent.AddTrack("spa", TestGameContent.SmallTrack);
        myContent.AddCar("ks_mx5", ("data.acd", 300), ("skins/red/preview.jpg", 100), ("mx5.kn5", 5_000));
        await Profile.SetNicknameAsync("Hosty");
        await lobby.HostAsync("Hosty", "p-host", new LobbyRaceSettings { TrackId = "spa", TrackName = "Spa" }, classes: new[] { new LobbyClass("gt3", "GT3", "#2563eb") });
        var cut = RenderComponent<OnlinePage>();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".wec-online-start__btn")), TimeSpan.FromSeconds(10));

        // Not before the host has a car: the page says what is missing.
        Assert.True(cut.Find(".wec-online-start__btn").HasAttribute("disabled"));
        Assert.Contains("Choose your car first.", cut.Find(".wec-online-ready").TextContent);

        Assert.Null(await lobby.ChooseCarAsync("ks_mx5", "red"));
        cut.WaitForAssertion(() => Assert.False(cut.Find(".wec-online-start__btn").HasAttribute("disabled")), TimeSpan.FromSeconds(10));

        await cut.InvokeAsync(() => cut.Find(".wec-online-start__btn").Click());

        cut.WaitForAssertion(() => Assert.Contains("The race is on", cut.Find(".wec-online-race").TextContent), TimeSpan.FromSeconds(10));
        var race = Assert.Single(raceServer.Started);
        Assert.Equal("Hosty", Assert.Single(race.Entries).Name);
        cut.WaitForAssertion(() => Assert.Single(game.Launches), TimeSpan.FromSeconds(10));
        Assert.Contains("SERVER_IP=127.0.0.1", game.Launches[0].RaceIni);
        Assert.Empty(cut.FindAll(".wec-online-start__btn"));

        // End race, confirmed: back to the lobby.
        await cut.InvokeAsync(() => cut.FindAll(".wec-online-race button").Single(b => b.TextContent.Contains("End race")).Click());
        await cut.InvokeAsync(() => cut.FindAll(".wec-modal__btn--danger").Single(b => b.TextContent.Contains("End race")).Click());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-online-race")), TimeSpan.FromSeconds(10));
        Assert.Equal(1, raceServer.Stops);
        Assert.NotEmpty(cut.FindAll(".wec-online-start__btn"));
    }
}
