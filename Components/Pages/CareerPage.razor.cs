using Microsoft.AspNetCore.Components;
using MulticlassRace.Models;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Career;
using MulticlassRace.Services.Drivers;
using MulticlassRace.Services.Results;
using MulticlassRace.Services.Tour;
using MulticlassRace.ViewModels;

namespace multi_class_race_dashboard.Components.Pages;

public partial class CareerPage
{
    public enum CareerTab
    {
        Calendar,
        Garage,
        Drivers,
        Sponsors,
        Standings,
        Finances,
        Setup
    }

    [Inject] private ICareerService CareerService { get; set; } = default!;

    [Inject] private ICareerLauncher Launcher { get; set; } = default!;

    [Inject] private IDriverService DriverService { get; set; } = default!;

    [Inject] private ISteamStatusService SteamStatus { get; set; } = default!;

    [Inject] private CareerChangeNotifier ChangeNotifier { get; set; } = default!;

    [Inject] private LuaResultImportState ImportState { get; set; } = default!;

    [Inject] private GuidedTourRequest TourRequest { get; set; } = default!;

    // The tour last offered; it belongs to the part of the page that was on screen then.
    private string? offeredTour;

    private bool isLoading = true;
    private bool isBusy;
    private CareerTab tab = CareerTab.Calendar;
    private IReadOnlyList<CareerState> careers = [];

    // The open career. Without one, the page shows the saved careers, or the start of a new one.
    private CareerState? state;
    private bool isCreating;
    private IReadOnlyList<DriverModel> drivers = [];

    // The career whose session is running in the game.
    private Guid? awaitingResultFor;
    private DriverModel? humanDriver;

    // Assetto Corsa needs Steam running in the background, like for a championship session.
    private bool steamRunning = true;
    private System.Threading.Timer? steamTimer;

    protected override async Task OnInitializedAsync()
    {
        ChangeNotifier.Imported += OnImported;
        ImportState.OutcomeReported += OnImportOutcome;
        TourRequest.CareerTabRequested += OnTourTab;
        steamRunning = SteamStatus.IsRunning();
        steamTimer = new System.Threading.Timer(_ => _ = PollSteamAsync(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));

        await TryAsync(async () =>
        {
            drivers = (await DriverService.GetActiveDriversAsync()).ToList();
            humanDriver = await DriverService.GetPlayerAsync();

            // A car of the player counts as a car set up in the app, too.
            drivers = humanDriver is null ? drivers : [.. drivers, humanDriver];
            await LoadListAsync();
        });

        isLoading = false;
    }

    private bool showStarter;

    private async Task StarterCreatedAsync()
    {
        drivers = (await DriverService.GetActiveDriversAsync()).ToList();
        showStarter = false;
    }

    private string? TourScript => isLoading || isLocked ? null
        : state is not null ? GuidedTourRequest.Career
        : isCreating && dataChosen ? GuidedTourRequest.CareerSetup : null;

    protected override void OnAfterRender(bool firstRender)
    {
        if (TourScript == offeredTour)
        {
            return;
        }

        TourRequest.LeaveCareer();
        offeredTour = TourScript;

        if (offeredTour is not null)
        {
            TourRequest.OfferCareer(offeredTour);
        }
    }

    private void OnTourTab(string name) => _ = InvokeAsync(() =>
    {
        if (Enum.TryParse<CareerTab>(name, true, out var wanted))
        {
            tab = wanted;
            StateHasChanged();
        }
    });

    private bool isLocked => state is null && CareerRules.IsLocked(drivers, careers.Count);

    private bool NeedsAttention(CareerTab item) => state is not null && item switch
    {
        CareerTab.Calendar => state.IsReviewingCalendar,
        CareerTab.Garage => !state.Garage[0].CanRace,
        CareerTab.Drivers => state.Teammates.Count == 0 || state.TransferOffers.Count > 0,
        CareerTab.Sponsors => CareerEngine.FreePlaces(state).Any(),
        CareerTab.Setup => !CareerEngine.IsReady(state),
        _ => false
    };

    // The tour waits for the question about the rivals.
    private bool dataChosen;

    private void StartNew() => (isCreating, dataChosen) = (true, false);

    /// <summary>Back to the saved careers, or to the main menu when there are none.</summary>
    private Task CancelCreateAsync()
    {
        if (careers.Count > 0)
        {
            return ShowListAsync();
        }

        Nav.NavigateTo("");

        return Task.CompletedTask;
    }

    private async Task LoadListAsync()
    {
        dataChosen = false;
        careers = await CareerService.GetAllAsync();

        // Nothing to choose from: straight to the first career.
        isCreating = careers.Count == 0;
    }

    private Task OpenAsync(Guid careerId) => RunAsync(async () =>
    {
        state = await CareerService.GetAsync(careerId);
        tab = CareerTab.Calendar;
    });

    private Task ShowListAsync() => RunAsync(async () =>
    {
        await LoadListAsync();
        state = null;
    });

    private Task CreateAsync(CareerFormModel form) => RunAsync(async () =>
    {
        state = await CareerService.CreateAsync(form);

        // First the rounds of the season; the calendar then asks for the cars and tracks that are missing.
        tab = CareerTab.Calendar;
    });

    private Task ChangeAsync(Action<CareerState> change) => RunAsync(async () => state = await CareerService.UpdateAsync(state!.Id, change));

    private Task MatchAsync() => RunAsync(async () => state = await CareerService.MatchContentAsync(state!.Id));

    private Task LaunchAsync(SessionType sessionType) => RunAsync(async () =>
    {
        var careerId = state!.Id;
        await Launcher.LaunchAsync(careerId, sessionType);
        awaitingResultFor = careerId;
        state = await CareerService.GetAsync(careerId);
    });

    private Task DeleteAsync(Guid careerId) => RunAsync(async () =>
    {
        await CareerService.DeleteAsync(careerId);
        await LoadListAsync();
        state = null;
    });

    private async Task RunAsync(Func<Task> action)
    {
        if (isBusy)
        {
            return;
        }

        // The tabs call this through a plain delegate, which redraws only the tab, not this page.
        isBusy = true;
        StateHasChanged();
        await TryAsync(action);
        isBusy = false;
        StateHasChanged();
    }

    private void OnImported(SessionType sessionType) => _ = InvokeAsync(async () =>
    {
        await TryAsync(async () =>
        {
            if (state is { } open)
            {
                state = await CareerService.GetAsync(open.Id);
            }
            else if (!isCreating)
            {
                await LoadListAsync();
            }
        });
        awaitingResultFor = null;
        StateHasChanged();
    });

    private void OnImportOutcome(LuaResultImportOutcome outcome) => _ = InvokeAsync(() =>
    {
        awaitingResultFor = null;
        StateHasChanged();
    });

    private async Task PollSteamAsync()
    {
        try
        {
            var running = SteamStatus.IsRunning();

            if (running != steamRunning)
            {
                await InvokeAsync(() =>
                {
                    steamRunning = running;
                    StateHasChanged();
                });
            }
        }
        catch (ObjectDisposedException)
        {
            // The page was closed between the tick and the update.
        }
    }

    public void Dispose()
    {
        steamTimer?.Dispose();
        ChangeNotifier.Imported -= OnImported;
        ImportState.OutcomeReported -= OnImportOutcome;
        TourRequest.CareerTabRequested -= OnTourTab;
        TourRequest.LeaveCareer();
    }
}
