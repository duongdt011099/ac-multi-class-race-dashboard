using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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

    public OnlinePageTests()
    {
        hostContent.AddTrack("nordschleife", TestGameContent.SmallTrack);
        hostContent.AddTrack("spa", TestGameContent.SmallTrack);
        hostContent.AddCar("ks_mx5", ("skins/red/preview.jpg", 100), ("mx5.kn5", 5_000));
        server = new LobbyHostServer(NullLoggerFactory.Instance, new FixedAddresses(), myContent) { ListenPort = 0 };
        lobby = new LobbyClient(server, NullLogger<LobbyClient>.Instance, myContent.Downloader());
        Services.AddSingleton(lobby);
        Services.AddSingleton<IHostNetworkCheck>(networkCheck);
        Services.AddSingleton<ILanAddressProvider>(new FixedAddresses());
        Services.AddSingleton<OnlineProfileStore>();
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
        myContent.AddCar("ks_mx5", ("skins/red/preview.jpg", 100), ("mx5.kn5", 5_000));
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
    public async Task Host_AddsAiDriversWithTheQuickRacePicker_EditsAndRemovesThem()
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

        // "Add driver" opens the Quick Race picker; pick the team driver.
        await cut.InvokeAsync(() => cut.Find(".wec-qr-col[data-class='lmp2'] .wec-lobby-class__add-ai").Click());
        cut.WaitForAssertion(() => Assert.Contains("Add drivers to LMP2", cut.Markup), TimeSpan.FromSeconds(5));
        await cut.InvokeAsync(() => cut.FindAll(".wec-qr-picker__row input[type=checkbox]")[0].Change(true));
        await cut.InvokeAsync(() => cut.FindAll(".wec-modal__btn--primary").Single(b => b.TextContent.Contains("Add 1 driver")).Click());

        cut.WaitForAssertion(() => Assert.Contains(lobby.Snapshot!.Drivers, d => d.IsAi && d.ClassId == "lmp2"), TimeSpan.FromSeconds(10));
        var ai = lobby.Snapshot!.Drivers.Single(d => d.IsAi);
        Assert.Equal("Max Verstappen", ai.Name);
        Assert.Equal("car", ai.Ai!.Car);
        Assert.Contains(lobby.Snapshot.ContentList, i => i.Kind == "cars" && i.Id == "car");

        cut.WaitForAssertion(() => Assert.Contains("Max Verstappen",
            cut.Find(".wec-qr-col[data-class='lmp2'] .wec-qr-col__list").TextContent), TimeSpan.FromSeconds(10));
        Assert.Contains("0 of 0 ready", cut.Find(".wec-lobby-drivers__head").TextContent);

        // The lobby lists only people; AI drivers are counted (in the total too), and Class Setup lists them.
        cut.WaitForAssertion(() => Assert.Contains("1 AI", cut.Find(".wec-lobby-drivers__ai").TextContent), TimeSpan.FromSeconds(10));
        Assert.Contains($"(2/{LobbyProtocol.MaxDrivers})", cut.Find(".wec-lobby-drivers__head").TextContent);
        Assert.DoesNotContain("Max Verstappen", cut.Find(".wec-lobby-drivers__list").TextContent);
        Assert.Single(cut.FindAll(".wec-lobby-driver"));
        var hostRow = cut.FindAll(".wec-modal .wec-qr-row").Single(r => r.TextContent.Contains("Hosty"));
        Assert.Contains("wec-lobby-setup__person", hostRow.ClassName);
        Assert.DoesNotContain("wec-lobby-setup__person", cut.FindAll(".wec-modal .wec-qr-row").Single(r => r.TextContent.Contains("Max")).ClassName);

        // A click on the AI driver opens the Quick Race edit popup.
        await cut.InvokeAsync(() => cut.Find(".wec-qr-col[data-class='lmp2'] .wec-qr-row--clickable").Click());
        cut.WaitForAssertion(() => Assert.Contains("Edit Max Verstappen", cut.Markup), TimeSpan.FromSeconds(5));
        await cut.InvokeAsync(() => cut.Find("#qr-edit-name").Input("Max V"));
        await cut.InvokeAsync(() => cut.FindAll(".wec-modal__btn--primary").Single(b => b.TextContent.Trim() == "Save").Click());
        cut.WaitForAssertion(() => Assert.Contains(lobby.Snapshot!.Drivers, d => d.Name == "Max V"), TimeSpan.FromSeconds(10));

        await cut.InvokeAsync(() => cut.Find(".wec-modal button[aria-label='Remove Max V']").Click());
        cut.WaitForAssertion(() => Assert.DoesNotContain(lobby.Snapshot!.Drivers, d => d.IsAi), TimeSpan.FromSeconds(10));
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
        await lobby.AddAiDriversAsync("gt3", new[]
        {
            new LobbyAiDriver("Robo One", new LobbyAiDetails("car")),
            new LobbyAiDriver("Robo Two", new LobbyAiDetails("car"))
        });

        var cut = RenderComponent<OnlinePage>();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".wec-online-mine__row")), TimeSpan.FromSeconds(10));
        await cut.InvokeAsync(() => OpenClassPopup(cut, "Class Setup"));
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".wec-qr-col[data-class='gt3'] .wec-qr-row").Count), TimeSpan.FromSeconds(10));

        string Slot(string name) => lobby.Snapshot!.Drivers.Single(d => d.Name == name).SlotId;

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
}
