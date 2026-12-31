using Microsoft.AspNetCore.Components;
using multi_class_race_dashboard.Components.Features.Career;
using Microsoft.JSInterop;
using MulticlassRace.Models;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Career;
using MulticlassRace.Services.Drivers;
using MulticlassRace.Services.Races;
using MulticlassRace.Services.Results;
using MulticlassRace.Services.Tour;
using MulticlassRace.ViewModels;
using multi_class_race_dashboard.Components.Shared;

namespace multi_class_race_dashboard.Components.Pages;

public partial class CareerPage
{
    public enum CareerTab
    {
        Calendar,
        Garage,
        Crew,
        Drivers,
        Sponsors,
        Standings,
        Finances,
        Setup
    }

    [Inject] private ICareerService CareerService { get; set; } = default!;

    [Inject] private ICareerLauncher Launcher { get; set; } = default!;

    [Inject] private ITrackService TrackService { get; set; } = default!;

    [Inject] private IDriverService DriverService { get; set; } = default!;

    [Inject] private ISteamStatusService SteamStatus { get; set; } = default!;

    [Inject] private CareerChangeNotifier ChangeNotifier { get; set; } = default!;

    [Inject] private LuaResultImportState ImportState { get; set; } = default!;

    [Inject] private GuidedTourRequest TourRequest { get; set; } = default!;

    [Inject] private IJSRuntime Js { get; set; } = default!;

    // The tour last offered; it belongs to the part of the page that was on screen then.
    private string? offeredTour;
    private bool garagePrepared;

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

    /// <summary>Starts up the 3D models of the garage while the calendar is still being read, so that its tab opens at once.</summary>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (state is not null && !garagePrepared)
        {
            garagePrepared = true;
            await Js.InvokeVoidAsync("wecGarage3d.prepare", new { state.Logo.Base, state.Logo.Accent, Team = state.TeamName });
        }
    }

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
        CareerTab.Garage => CareerEngine.WornParts(state).Count > 0,
        CareerTab.Crew => !state.SeasonOver && CareerEngine.MissingDrivers(state) > 0,
        CareerTab.Drivers => state.TransferOffers.Count > 0,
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

    private Task ChangeAsync(Action<CareerState> change) => RunAsync(async () => Show(await CareerService.UpdateAsync(state!.Id, change)));

    /// <summary>Takes over a change of the open career and tells what is new: worn parts, deliveries, finished facilities, better drivers.</summary>
    private void Show(CareerState updated)
    {
        var known = state?.Notices.Select(n => n.Id).ToHashSet() ?? [];
        state = updated;
        news?.Add(updated.Notices.Where(n => !known.Contains(n.Id)).ToList());
    }

    private CareerNews? news;

    // The career whose player has read that every car needs three drivers now.
    private Guid? crewsExplained;

    private bool ExplainsCrews => state is { FreeSignings: > 0 } && crewsExplained != state.Id && CareerEngine.FreeSeats(state) > 0;

    private void CloseCrews(bool open)
    {
        crewsExplained = state?.Id;
        tab = open ? CareerTab.Crew : tab;
    }

    // What the garage opens on when the player follows a message.
    private CareerNotice? focus;

    private void OpenNotice(CareerNotice notice) => (focus, tab) = (notice, CareerTab.Garage);

    private Task MatchAsync() => RunAsync(async () => state = await CareerService.MatchContentAsync(state!.Id));

    private PitWarning? pitWarning;

    // What "Yes" does: the session that was asked about, with a smaller grid.
    private Func<Task> startWithCutGrid = () => Task.CompletedTask;

    private async Task LaunchAsync(SessionType sessionType, bool cutGrid)
    {
        string? pitProblem = null;

        await RunAsync(async () =>
        {
            var careerId = state!.Id;

            try
            {
                await Launcher.LaunchAsync(careerId, sessionType, cutGrid);
            }
            catch (PitCapacityException ex)
            {
                pitProblem = ex.Message;
                return;
            }

            awaitingResultFor = careerId;
            state = await CareerService.GetAsync(careerId);
        });

        // Asked once the first attempt is over, so "Yes" can start the session again.
        if (pitProblem is not null)
        {
            await AskToCutGridAsync(pitProblem, () => LaunchAsync(sessionType, cutGrid: true));
        }
    }

    private Task AskToCutGridAsync(string problem, Func<Task> start)
    {
        startWithCutGrid = start;
        return pitWarning?.ShowAsync(problem) ?? Task.CompletedTask;
    }

    /// <summary>Runs a session in the dashboard, with the same cars as the game would load on that track.</summary>
    private async Task SimulateAsync(SessionType sessionType, bool cutGrid)
    {
        if (state?.NextEvent is not { } next)
        {
            return;
        }

        int? pitCount = null;

        if (!await TryAsync(async () => pitCount = state.Tracks.GetValueOrDefault(next.Circuit) is { } track
                ? await TrackService.GetPitCountAsync(track.TrackName, string.IsNullOrWhiteSpace(track.Layout) ? null : track.Layout)
                : null))
        {
            return;
        }

        var carCount = CareerEngine.BuildGrid(state, next, state.Settings.GridLimit).Count;
        int? capacity = pitCount is > 0 ? CareerLauncher.Capacity(state, pitCount.Value) : null;

        if (!cutGrid && carCount > capacity)
        {
            var problem = new PitCapacityException(carCount, pitCount!.Value, capacity.Value).Message;
            await AskToCutGridAsync(problem, () => SimulateAsync(sessionType, cutGrid: true));
            return;
        }

        await ChangeAsync(s =>
        {
            var ev = s.NextEvent!;

            if (sessionType == SessionType.Qualifying)
            {
                CareerEngine.RunQualifying(s, ev, Random.Shared, capacity);
                return;
            }

            var grid = CareerEngine.BuildGrid(s, ev, capacity ?? s.Settings.GridLimit);
            CareerEngine.FinishEvent(s, ev, CareerEngine.Simulate(s, ev, grid, Random.Shared), true, Random.Shared);
        });
    }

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
                if (await CareerService.GetAsync(open.Id) is { } updated)
                {
                    Show(updated);
                }
                else
                {
                    state = null;
                }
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
