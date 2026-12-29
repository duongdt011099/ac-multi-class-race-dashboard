using Microsoft.AspNetCore.Components;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Career;
using MulticlassRace.Services.Drivers;
using MulticlassRace.Services.Notifications;
using MulticlassRace.Services.Starter;
using MulticlassRace.Services.Tour;
using MulticlassRace.Services.Updates;
using MulticlassRace.ViewModels;

namespace multi_class_race_dashboard.Components.Pages;

/// <summary>The start screen: every part of the app as a tile. Pages lead back here through the top bar.</summary>
public partial class MainMenu
{
    private sealed record Tile(string Key, string Href, string Text, string Icon = "");

    [Inject] private AssettoCorsaPathResolver PathResolver { get; set; } = default!;

    [Inject] private IAssettoCorsaContentService ContentService { get; set; } = default!;

    [Inject] private IAssettoCorsaGameConfigService GameConfigService { get; set; } = default!;

    [Inject] private IDriverService DriverService { get; set; } = default!;

    [Inject] private ICareerService CareerService { get; set; } = default!;

    [Inject] private SafetyCarPanelRequest PanelRequest { get; set; } = default!;

    [Inject] private GameConfigChangeNotifier ConfigNotifier { get; set; } = default!;

    [Inject] private AppVersionProvider VersionProvider { get; set; } = default!;

    [Inject] private UpdateStateService UpdateState { get; set; } = default!;

    [Inject] private UpdateNotificationRequest UpdateRequest { get; set; } = default!;

    [Inject] private UserGuideRequest GuideRequest { get; set; } = default!;

    [Inject] private GuidedTourRequest TourRequest { get; set; } = default!;

    [Inject] private IStarterPresetService Starter { get; set; } = default!;

    [Inject] private NavigationManager Nav { get; set; } = default!;

    // First start: no teams or drivers yet, so ask how to begin.
    private bool askStarter;

    private bool loaded;
    private bool hasUpdate;

    // Unknown until the drivers are read; the tile cannot be opened before that.
    private bool? careerLocked;
    private IReadOnlyList<CarOptionModel> carOptions = Array.Empty<CarOptionModel>();
    private string? safetyCar;

    // The key also names the picture, the style and the guided tour's target.
    private Tile[] Pictures =>
    [
        new("championship", "championship", L["nav.championship"]),
        new("career", "career", L["career.title"]),
        new("quick-race", "quick-race", L["nav.quickRace"]),
        new("teams", "teams", L["nav.teams"]),
        new("drivers", "drivers", L["nav.drivers"])
    ];

    private Tile[] Links =>
    [
        new("achievements", "achievements", L["nav.achievements"], "bi-trophy"),
        new("class-settings", "class-settings", L["nav.classSettingsMenu"], "bi-diagram-3"),
        new("pointsettings", "pointsettings", L["nav.pointSettingsMenu"], "bi-list-ol"),
        new("database", "database", L["nav.database"], "bi-database")
    ];

    private string SafetyCarName => FindCar(safetyCar)?.DisplayName ?? safetyCar ?? string.Empty;

    private string VersionTitle => hasUpdate ? L["nav.updateAvailableClick"] : L["nav.versionStatusClick"];

    protected override async Task OnInitializedAsync()
    {
        ConfigNotifier.Changed += OnStateChanged;
        UpdateState.AvailabilityChanged += OnUpdateStateChanged;
        hasUpdate = UpdateState.Current is { IsUpdateAvailable: true };
        askStarter = (await PathResolver.GetAsync()).IsConfigured && await Starter.ShouldAskAsync();
        await LoadStateAsync();
    }

    private async Task StarterCreatedAsync()
    {
        askStarter = false;
        await LoadStateAsync();
    }

    private async void OnStateChanged()
    {
        try
        {
            await InvokeAsync(async () =>
            {
                await LoadStateAsync();
                StateHasChanged();
            });
        }
        catch
        {
            // The menu keeps showing the last known state when a refresh fails or the circuit is gone.
        }
    }

    private async Task<List<DriverModel>> AllDriversAsync()
    {
        var drivers = (await DriverService.GetActiveDriversAsync()).ToList();

        return await DriverService.GetPlayerAsync() is { } player ? [.. drivers, player] : drivers;
    }

    private async Task LoadStateAsync()
    {
        careerLocked = CareerRules.IsLocked(await AllDriversAsync(), (await CareerService.GetAllAsync()).Count);
        StateHasChanged();

        if ((await PathResolver.GetAsync()).IsConfigured)
        {
            carOptions = (await ContentService.GetCarOptionsAsync()).OrderBy(c => c.CarId, StringComparer.OrdinalIgnoreCase).ToList();

            // Nothing configured (or the car was removed): the first car found in the game folder.
            safetyCar = (FindCar((await GameConfigService.GetAsync())?.SafetyCar) ?? carOptions.FirstOrDefault())?.CarId;
        }

        loaded = true;
    }

    private CarOptionModel? FindCar(string? id)
        => carOptions.FirstOrDefault(c => string.Equals(c.CarId, id, StringComparison.OrdinalIgnoreCase));

    private void OnUpdateStateChanged() => InvokeAsync(() =>
    {
        hasUpdate = UpdateState.Current is { IsUpdateAvailable: true };
        StateHasChanged();
    });

    public void Dispose()
    {
        ConfigNotifier.Changed -= OnStateChanged;
        UpdateState.AvailabilityChanged -= OnUpdateStateChanged;
    }
}
