using MulticlassRace.Services.Online;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services.Online;

public class OnlineHelpersTests
{
    [Theory]
    [InlineData("Max", null)]
    [InlineData("  Lewis   Ham ", null)]
    [InlineData("a_b-c.d 9", null)]
    [InlineData("", "Type a nickname.")]
    [InlineData("A", "A nickname is 2 to 24 characters long.")]
    [InlineData("ThisNicknameIsWayTooLongToFit", "A nickname is 2 to 24 characters long.")]
    [InlineData("Ünïcode", "Use letters, digits, spaces and _ - . only.")]
    [InlineData("Bob=1", "Use letters, digits, spaces and _ - . only.")]
    public void Nickname_Validate(string name, string? expected)
    {
        Assert.Equal(expected, OnlineNickname.Validate(name));
    }

    [Fact]
    public void Nickname_Normalize_TrimsAndFoldsSpaces()
    {
        Assert.Equal("Lewis Ham", OnlineNickname.Normalize("  Lewis   Ham "));
    }

    [Theory]
    [InlineData("192.168.1.20", "192.168.1.20", LobbyProtocol.DefaultPort)]
    [InlineData(" 192.168.1.20:9700 ", "192.168.1.20", 9700)]
    [InlineData("my-pc", "my-pc", LobbyProtocol.DefaultPort)]
    [InlineData("10.0.0.5:80", "10.0.0.5", 80)]
    public void Address_Parses(string input, string host, int port)
    {
        Assert.True(LobbyAddress.TryParse(input, out var parsedHost, out var parsedPort, out _));
        Assert.Equal(host, parsedHost);
        Assert.Equal(port, parsedPort);
    }

    [Theory]
    [InlineData("")]
    [InlineData("192.168.1.20/lobby")]
    [InlineData("user@192.168.1.20")]
    [InlineData("192.168.1.20:notaport")]
    public void Address_RejectsNonsense(string input)
    {
        Assert.False(LobbyAddress.TryParse(input, out _, out _, out var error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.3.4", false)]
    public void LanAddress_SkipsLoopbackAndSelfAssigned(string address, bool usable)
    {
        Assert.Equal(usable, LanAddressProvider.IsUsable(System.Net.IPAddress.Parse(address)));
    }

    [Fact]
    public void SettingsMapping_CarriesDisplayNames()
    {
        var settings = new QuickRaceSettingsModel { TrackName = "ks_spa", TrackLayout = "gp", TimedRaceMinutes = 90 };

        var lobby = settings.ToLobbySettings(
            new[] { new TrackOptionModel("ks_spa", "Spa-Francorchamps") },
            new[] { new TrackLayoutOptionModel("gp", "Grand Prix") });

        Assert.Equal("ks_spa", lobby.TrackId);
        Assert.Equal("Spa-Francorchamps", lobby.TrackName);
        Assert.Equal("Grand Prix", lobby.LayoutName);
        Assert.Equal(90, lobby.TimedRaceMinutes);
        Assert.Equal("1h 30m", lobby.RaceLengthLabel());
    }

    private static FirewallProbe Probe(string category, bool firewallOn, params string[] rules) => new()
    {
        Profiles = { new FirewallProbe.ConnectionProfile { Name = "Home", Alias = "Wi-Fi", Category = category } },
        Firewall =
        {
            new FirewallProbe.FirewallProfile { Name = "Domain", Enabled = firewallOn ? "True" : "False" },
            new FirewallProbe.FirewallProfile { Name = "Private", Enabled = firewallOn ? "True" : "False" },
            new FirewallProbe.FirewallProfile { Name = "Public", Enabled = firewallOn ? "True" : "False" }
        },
        Rules = rules.ToList()
    };

    private static NetworkCheckItem Item(IEnumerable<NetworkCheckItem> items, string titleStart) =>
        items.Single(i => i.Title.StartsWith(titleStart, StringComparison.Ordinal));

    [Fact]
    public void NetworkCheck_PrivateNetworkWithoutRule_FailsTheLobbyPort()
    {
        var items = HostNetworkCheck.Evaluate(Probe("Private", firewallOn: true)).ToList();

        Assert.Equal(NetworkCheckStatus.Fail, Item(items, "Lobby port").Status);
        Assert.Equal(NetworkCheckStatus.Warning, Item(items, "Race server").Status);
        Assert.Equal(NetworkCheckStatus.Pass, Item(items, "Network type").Status);
    }

    [Fact]
    public void NetworkCheck_WithAllRules_Passes()
    {
        var items = HostNetworkCheck.Evaluate(Probe("Private", true, HostNetworkCheck.Rules.Select(r => r.Name).ToArray())).ToList();

        Assert.All(items, i => Assert.Equal(NetworkCheckStatus.Pass, i.Status));
    }

    [Fact]
    public void NetworkCheck_PublicNetwork_Fails()
    {
        var items = HostNetworkCheck.Evaluate(Probe("Public", true, HostNetworkCheck.Rules.Select(r => r.Name).ToArray())).ToList();

        Assert.Equal(NetworkCheckStatus.Fail, Item(items, "Network type").Status);
        Assert.Contains("Home", Item(items, "Network type").Detail);
    }

    [Fact]
    public void NetworkCheck_FirewallOff_NeedsNoRules()
    {
        var items = HostNetworkCheck.Evaluate(Probe("Public", firewallOn: false)).ToList();

        Assert.All(items, i => Assert.Equal(NetworkCheckStatus.Pass, i.Status));
    }

    [Fact]
    public void NetworkCheck_DomainNetwork_UsesTheDomainFirewallProfile()
    {
        var probe = Probe("DomainAuthenticated", firewallOn: true);
        probe.Firewall.Single(f => f.Name == "Domain").Enabled = "False";

        Assert.Equal(NetworkCheckStatus.Pass, Item(HostNetworkCheck.Evaluate(probe), "Lobby port").Status);
    }

    [Theory]
    [InlineData("ui/ui_track.json", true)]
    [InlineData("data\\surfaces.ini", true)]
    [InlineData("../outside.ini", false)]
    [InlineData("ui/../../outside.ini", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("C:/Windows/win.ini", false)]
    [InlineData("ui//double.ini", false)]
    [InlineData("", false)]
    public void ContentPaths_StayInsideTheTrackFolder(string path, bool allowed)
    {
        var folder = Path.Combine(Path.GetTempPath(), "mcr-track");

        Assert.Equal(allowed, LobbyContentRules.TryResolve(folder, path, out var full));

        if (allowed)
        {
            Assert.StartsWith(folder, full);
        }
    }

    [Theory]
    [InlineData("track.kn5", true)]
    [InlineData("extension/ext_config.ini", true)]
    [InlineData("tools/setup.exe", false)]
    [InlineData("x.DLL", false)]
    [InlineData("run.bat", false)]
    [InlineData("script.ps1", false)]
    public void ContentFiles_ThatWindowsWouldRun_AreNeverShared(string path, bool allowed)
    {
        Assert.Equal(allowed, LobbyContentRules.IsAllowedFile(path));
    }

    [Theory]
    [InlineData("ks_spa", true)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData(" spa", false)]
    [InlineData("", false)]
    public void ContentIds_ArePlainFolderNames(string id, bool safe)
    {
        Assert.Equal(safe, LobbyContentRules.IsSafeId(id));
    }

    [Fact]
    public void Manifest_ListsTheTrackFiles_WithoutBlockedOnes()
    {
        using var content = new MulticlassRace.Tests.Support.TestGameContent();
        content.AddTrack("spa", ("ui/ui_track.json", 10), ("spa.kn5", 100), ("bin/tool.exe", 5));

        var manifest = LobbyContentRules.BuildManifest(content.TrackFolder("spa"), "spa")!;

        Assert.Equal(new[] { "spa.kn5", "ui/ui_track.json" }, manifest.Files.Select(f => f.Path));
        Assert.Equal(110, manifest.TotalBytes);
        Assert.Null(LobbyContentRules.BuildManifest(content.TrackFolder("nope"), "nope"));
    }

    /// <summary>Plays a host that offers files it should not: they are skipped, the rest is downloaded.</summary>
    private sealed class HostileHost : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();

            if (url.Contains("/manifest"))
            {
                var manifest = new LobbyContentManifest("spa", new[]
                {
                    new LobbyContentFile("../../evil.ini", 3),
                    new LobbyContentFile("payload.exe", 3),
                    new LobbyContentFile("ok.ini", 3)
                });
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = System.Net.Http.Json.JsonContent.Create(manifest)
                });
            }

            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1, 2, 3 }) });
        }
    }

    [Fact]
    public async Task Downloader_SkipsFilesAHostShouldNotSend()
    {
        using var content = new MulticlassRace.Tests.Support.TestGameContent();
        using var downloader = new LobbyContentDownloader(content,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<LobbyContentDownloader>.Instance, new HostileHost());
        var reports = new List<LobbyContentReport>();

        await downloader.SyncAsync(new Uri("http://host/"), "token", new[] { new LobbyContentItem("tracks", "spa") }, r => { reports.Add(r); return Task.CompletedTask; }, CancellationToken.None);

        Assert.Equal(ContentSyncState.Ready, reports[^1].State);
        Assert.True(File.Exists(Path.Combine(content.TrackFolder("spa"), "ok.ini")));
        Assert.False(File.Exists(Path.Combine(content.TrackFolder("spa"), "payload.exe")));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(content.Root)!, "evil.ini", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Downloader_RejectsAFileLongerThanAnnounced()
    {
        using var content = new MulticlassRace.Tests.Support.TestGameContent();
        using var downloader = new LobbyContentDownloader(content,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<LobbyContentDownloader>.Instance, new LyingHost());
        var reports = new List<LobbyContentReport>();

        await downloader.SyncAsync(new Uri("http://host/"), "token", new[] { new LobbyContentItem("tracks", "spa") }, r => { reports.Add(r); return Task.CompletedTask; }, CancellationToken.None);

        Assert.Equal(ContentSyncState.Failed, reports[^1].State);
        Assert.False(File.Exists(Path.Combine(content.TrackFolder("spa"), "a.ini")));
        Assert.Empty(Directory.GetFiles(content.Root, "*" + LobbyContentDownloader.PartialSuffix, SearchOption.AllDirectories));
    }

    private sealed class LyingHost : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri!.ToString().Contains("/manifest")
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = System.Net.Http.Json.JsonContent.Create(new LobbyContentManifest("spa", new[] { new LobbyContentFile("a.ini", 2) }))
                }
                : new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[100]) });
    }

    [Theory]
    [InlineData("Seán O'Brien", new string[0], "Sen OBrien")]
    [InlineData("Max Power", new[] { "max power" }, "Max Power 2")]
    [InlineData("Max Power", new[] { "Max Power", "Max Power 2" }, "Max Power 3")]
    [InlineData("!!", new string[0], "AI Driver")]
    [InlineData("Bartholomew Montgomery-Smithson", new string[0], "Bartholomew Montgomery-S")]
    public void Nickname_MakeUnique(string name, string[] taken, string expected)
    {
        var result = OnlineNickname.MakeUnique(name, taken);

        Assert.Equal(expected, result);
        Assert.Null(OnlineNickname.Validate(result));
    }
}
