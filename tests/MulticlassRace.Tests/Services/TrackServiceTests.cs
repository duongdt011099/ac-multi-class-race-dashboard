using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MulticlassRace.Models;
using MulticlassRace.Repositories;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Tests.Support;

namespace MulticlassRace.Tests.Services;

public sealed class TrackServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcr-tests", Guid.NewGuid().ToString("N"));
    private readonly TestDb _db = new();
    private readonly TrackService _service;

    public TrackServiceTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "content", "tracks"));
        File.WriteAllText(Path.Combine(_root, "acs.exe"), "");

        using (var context = _db.CreateContext())
        {
            context.AssettoCorsaGameConfigs.Add(new AssettoCorsaGameConfig
            {
                AssettoCorsaGameConfigId = Guid.NewGuid(),
                GamePath = _root
            });
            context.SaveChanges();
        }

        var services = new ServiceCollection();
        services.AddScoped(_ => _db.CreateContext());
        services.AddScoped<IAssettoCorsaGameConfigRepository, AssettoCorsaGameConfigRepository>();
        var provider = services.BuildServiceProvider();

        var resolver = new AssettoCorsaPathResolver(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AssettoCorsaPathResolver>.Instance);

        _service = new TrackService(
            new AssettoCorsaGameConfigRepository(_db.CreateContext()),
            resolver);
    }

    private void AddTrack(string folder, string uiTrackJson)
    {
        var ui = Path.Combine(_root, "content", "tracks", folder, "ui");
        Directory.CreateDirectory(ui);
        File.WriteAllText(Path.Combine(ui, "ui_track.json"), uiTrackJson);
    }

    [Fact]
    public async Task ResolveTrackName_ReadsNameFromUiTrackJsonThatStrictJsonRejects()
    {
        // Shape of the algarve_portimao_2023 mod: raw line breaks inside a string and a trailing comma.
        AddTrack("algarve_portimao_2023", "{\r\n  \"name\": \"Algarve Portimao 2023\",\r\n  \"description\": \"Autodromo do Algarve,\r\n  converted from rF2\"\r\n  ,\r\n  \"country\": \"Portugal\",\r\n}");

        var resolved = await _service.ResolveTrackNameAsync("Algarve Portimao 2023");

        Assert.Equal("algarve_portimao_2023", resolved);
    }

    [Fact]
    public async Task ResolveTrackName_ReadsNameFromValidUiTrackJson()
    {
        AddTrack("ks_monza", "{ \"description\": \"x\", \"name\": \"Monza \\\"GP\\\"\" }");

        Assert.Equal("ks_monza", await _service.ResolveTrackNameAsync("Monza \"GP\""));
    }

    [Fact]
    public async Task GetTrackOptions_ShowsDisplayNameForMalformedUiTrackJson()
    {
        AddTrack("algarve_portimao_2023", "{\n \"name\": \"Algarve Portimao 2023\",\n \"description\": \"a\nb\"\n}");

        var option = Assert.Single(await _service.GetTrackOptionsAsync());

        Assert.Equal("Algarve Portimao 2023", option.DisplayName);
    }

    public void Dispose()
    {
        _db.Dispose();

        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
