using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MulticlassRace.Data;
using MulticlassRace.Repositories;
using MulticlassRace.Services.Browser;
using MulticlassRace.Services.Teams;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Championships;
using MulticlassRace.Services.Drivers;
using MulticlassRace.Services.Notifications;
using MulticlassRace.Services.Races;
using MulticlassRace.Services.Results;
using MulticlassRace.Services.Settings;

namespace MulticlassRace.Tests.Support;

/// <summary>bUnit context wired to real repositories and services on an in-memory SQLite database.</summary>
public class PageTestContext : LocalizedTestContext
{
    protected PageTestContext()
    {
        Db = new TestDb();
        UploadsRoot = Path.Combine(Path.GetTempPath(), "mcr-tests", Guid.NewGuid().ToString("N"));
        DriverService = new FakeDriverService();

        JSInterop.Mode = JSRuntimeMode.Loose;

        Services.AddScoped(_ => Db.CreateContext());
        Services.RegisterRepositories();
        Services.AddScoped<IChampionshipService, ChampionshipService>();
        Services.AddScoped<ISeasonService, SeasonService>();
        Services.AddScoped<IChampionshipTeamService, ChampionshipTeamService>();
        Services.AddScoped<ISeasonPlayerService, SeasonPlayerService>();
        Services.AddScoped<MulticlassRace.Services.Tour.GuidedTourRequest>();
        Services.AddScoped<ISeasonCompletionService, SeasonCompletionService>();
        Services.AddScoped<IAchievementService, AchievementService>();
        Services.AddSingleton<SeasonCompletionNotifier>();
        Services.AddSingleton<MulticlassRace.Services.QuickRace.IRandomNameService>(
            new MulticlassRace.Services.QuickRace.RandomNameService(new[] { "Ann" }, new[] { "Lee" }));
        Services.AddScoped<IClassSettingService, ClassSettingService>();
        Services.AddScoped<IPointSettingService, PointSettingService>();
        Services.AddSingleton<AssettoCorsaPathResolver>();
        Services.AddScoped<ITeamService, TeamService>();
        Services.AddSingleton<IDriverService>(DriverService);
        Services.AddScoped<ITeamLogoStorage>(_ => new TeamLogoStorage(UploadsRoot));
        Services.AddScoped<DriverDataChangeNotifier>();
        Services.AddScoped<GameConfigChangeNotifier>();
        Services.AddSingleton<IAssettoCorsaContentService>(new FakeContentService());
        Services.AddSingleton<IAssettoCorsaGameConfigService>(new FakeGameConfigService());

        RaceService = new FakeRaceService();
        TrackService = new FakeTrackService();
        Services.AddSingleton<IRaceService>(RaceService);
        Services.AddSingleton<IRaceSessionLauncher>(RaceService);
        Services.AddSingleton<IRaceResultService>(RaceService);
        Services.AddSingleton<ITrackService>(TrackService);
        Services.AddSingleton<ISteamStatusService>(new FakeSteamStatusService());
        Services.AddSingleton<ILuaResultImportService>(new FakeLuaResultImportService());
        Services.AddSingleton<RaceSessionChangeNotifier>();
        Services.AddSingleton<LuaResultImportState>();
        Storage = new BrowserStorage(Path.Combine(UploadsRoot, "preferences.json"));
        Services.AddSingleton(Storage);
        Services.AddScoped<ToastService>();
        Services.AddScoped<MulticlassRace.Services.Starter.IStarterPresetService, MulticlassRace.Services.Starter.StarterPresetService>();
    }

    protected TestDb Db { get; }

    protected string UploadsRoot { get; }

    protected BrowserStorage Storage { get; }

    protected FakeDriverService DriverService { get; }

    protected FakeRaceService RaceService { get; }

    protected FakeTrackService TrackService { get; }

    protected ToastService Toast => Services.GetRequiredService<ToastService>();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Db.Dispose();

            if (Directory.Exists(UploadsRoot))
            {
                Directory.Delete(UploadsRoot, recursive: true);
            }
        }

        base.Dispose(disposing);
    }
}
