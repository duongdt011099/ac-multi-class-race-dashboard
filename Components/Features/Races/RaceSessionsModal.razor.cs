using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using MulticlassRace.Models;
using MulticlassRace.ViewModels;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Championships;
using MulticlassRace.Services.Notifications;
using MulticlassRace.Services.Races;
using MulticlassRace.Services.Results;
using MulticlassRace.Services.Teams;
using multi_class_race_dashboard.Components.Shared;

namespace multi_class_race_dashboard.Components.Features.Races;

public partial class RaceSessionsModal : IDisposable
{
    private const long MaxResultFileBytes = 2 * 1024 * 1024;

    [Inject] private IRaceService RaceService { get; set; } = default!;

    [Inject] private IRaceSessionLauncher SessionLauncher { get; set; } = default!;

    [Inject] private IRaceResultService ResultService { get; set; } = default!;


    [Inject] private ITeamService TeamService { get; set; } = default!;

    [Inject] private ISeasonPlayerService PlayerService { get; set; } = default!;

    [Inject] private IChampionshipTeamService ChampionshipTeamService { get; set; } = default!;

    [Inject] private ITrackService TrackService { get; set; } = default!;

    [Inject] private ISteamStatusService SteamStatus { get; set; } = default!;

    [Inject] private ILuaResultImportService LuaResultImportService { get; set; } = default!;

    [Inject] private RaceSessionChangeNotifier RaceSessionChangeNotifier { get; set; } = default!;

    [Inject] private ToastService Toast { get; set; } = default!;

    [Inject] private IAssettoCorsaGameConfigService GameConfigService { get; set; } = default!;

    [Parameter, EditorRequired] public RaceModel Race { get; set; } = default!;

    [Parameter] public IReadOnlyList<ClassSettingModel> ClassSettings { get; set; } = Array.Empty<ClassSettingModel>();

    [Parameter] public ClassColorMap Colors { get; set; } = ClassColorMap.Empty;

    [Parameter] public string? ChampionshipName { get; set; }

    [Parameter] public string? SeasonName { get; set; }

    [Parameter] public Guid SeasonId { get; set; }

    /// <summary>Only this championship's own teams can enter.</summary>
    [Parameter] public Guid ChampionshipId { get; set; }

    /// <summary>The player needs another team or car; the page opens the driver setup in place of this dialog.</summary>
    [Parameter] public EventCallback OnChangePlayer { get; set; }

    /// <summary>The season is finished: results can be read but nothing can be imported, started or changed.</summary>
    [Parameter] public bool IsReadOnly { get; set; }

    [Parameter] public EventCallback OnClose { get; set; }

    /// <summary>Raised when the race could not be loaded at all and the dialog should go away.</summary>
    [Parameter] public EventCallback OnLoadFailed { get; set; }

    /// <summary>Raised when a race result lands from outside this dialog, so the race list can refresh its status.</summary>
    [Parameter] public EventCallback OnRaceResultChanged { get; set; }

    private readonly SessionConditionSet conditions = new();

    private bool isLoading = true;
    private RacePopupTab selectedTab = RacePopupTab.Race;
    private SessionType selectedSessionType = SessionType.Race;
    private List<SessionModel>? sessionsCache;
    private List<TeamModel> availableTeams = new();
    private RaceDriverSelection entrySelection = new();
    private bool isSavingTeams;
    private string teamClassFilter = "";
    private string standingClassFilter = "";
    private List<RaceResultFileModel>? raceResultFiles;
    private ResultImportAvailabilityModel availability = new();
    private string? selectedRaceResultFile;
    private bool isImportingRaceResult;
    private bool isImportingSessionResult;
    private bool isStarting;
    private bool steamRunning = true;
    private System.Threading.Timer? steamTimer;
    private int? trackPitCount;
    private int enteredCarCount;
    private DriverModel? humanDriver;
    private ResultCelebration? celebration;

    private void ShowCelebration(SessionType sessionType)
    {
        var session = sessionsCache?
            .Where(s => s.SessionType == sessionType)
            .OrderByDescending(s => s.SessionDate)
            .FirstOrDefault();

        celebration = ResultCelebration.Evaluate(session);
    }

    private void CloseCelebration() => celebration = null;

    private RaceSessionContext Context => new(
        entrySelection.HasTeams,
        sessionsCache,
        Race.PracticeSessionMinutes,
        Race.TrackName,
        trackPitCount,
        enteredCarCount,
        selectedSessionType,
        steamRunning,
        PlayerProblem,
        IsPlayerEntered ? null : humanDriver?.DriverName,
        EnteredWithoutCar.Count);

    private IReadOnlyList<(TeamModel Team, Guid DriverId)> EnteredWithoutCar => availableTeams
        .SelectMany(t => RaceDriverSelection.DriversOf(t)
            .Where(d => !d.HasCar && entrySelection.IsDriverSelected(t, d.DriverId))
            .Select(d => (t, d.DriverId)))
        .ToList();

    /// <summary>Unticks everyone who has no car; a team left without drivers is out of the race.</summary>
    private async Task LeaveOutWithoutCarAsync()
    {
        if (isSavingTeams)
        {
            return;
        }

        foreach (var (team, driverId) in EnteredWithoutCar)
        {
            entrySelection.ToggleDriver(team, driverId);
        }

        await SaveTeamsAsync();
    }

    /// <summary>Set when the player's own team cannot race here; no session can start until it is fixed.</summary>
    private PlayerClassProblem? PlayerProblem =>
        PlayerClassProblem.Find(humanDriver, RaceClassSetting?.ClassSettingId, RaceClassSetting?.ClassSettingName);

    private bool IsPlayerEntered =>
        humanDriver is not { TeamId: { } teamId } human || entrySelection.IsDriverSelected(teamId, human.DriverId);

    /// <summary>
    /// Enters the player from the warning itself, since the Teams tab is locked once a session has results.
    /// </summary>
    private async Task EnterPlayerAsync()
    {
        if (isSavingTeams || humanDriver is not { TeamId: { } teamId } human)
        {
            return;
        }

        if (FindTeam(teamId) is not { } team)
        {
            // The team was deactivated, so the driver needs another one.
            await OnChangePlayer.InvokeAsync();
            return;
        }

        entrySelection.EnterDriver(team, human.DriverId);
        await SaveTeamsAsync();
    }

    private async Task GetNewTeamsAsync()
    {
        if (isSavingTeams)
        {
            return;
        }

        isSavingTeams = true;

        try
        {
            var added = await ChampionshipTeamService.CopyMissingAsync(ChampionshipId);
            availableTeams = (await TeamService.GetActiveTeamsWithDriversAsync(ChampionshipId, humanDriver?.DriverId)).ToList();
            Toast.Show(added == 0 ? L["raceTeams.gotNone"] : L["raceTeams.gotNew", added]);
        }
        catch (Exception ex)
        {
            Toast.Show(ex.Message, isError: true);
        }
        finally
        {
            isSavingTeams = false;
        }
    }

    private ClassSettingModel? RaceClassSetting => ClassSettings.FirstOrDefault(s => s.ClassSettingId == Race.ClassSettingId);

    private RaceTeamFilter TeamFilter => new(RaceClassSetting?.ClassSettingId);

    private IReadOnlyList<SessionModel>? DisplaySessions =>
        sessionsCache?.Where(s => s.SessionType == selectedSessionType).ToList();

    private IReadOnlyList<string> StandingClassNames =>
        StandingsFilter.SessionClassNames(DisplaySessions ?? new List<SessionModel>());

    /// <summary>The class shown in the results; falls back to the first class like the Standings popup.</summary>
    private string StandingClassFilter
    {
        get
        {
            if (RaceClassSetting is null)
            {
                return "";
            }

            var names = StandingClassNames;

            return names.Contains(standingClassFilter) ? standingClassFilter : names.FirstOrDefault() ?? "";
        }
        set => standingClassFilter = value;
    }

    private bool CanImportRaceResult =>
        !isImportingRaceResult && !string.IsNullOrWhiteSpace(selectedRaceResultFile);

    protected override async Task OnInitializedAsync()
    {
        RaceSessionChangeNotifier.Imported += OnLuaResultImported;
        steamRunning = SteamStatus.IsRunning();
        steamTimer = new System.Threading.Timer(_ => _ = PollSteamAsync(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        isLoading = true;

        try
        {
            if (!IsReadOnly)
            {
                await ChampionshipTeamService.FillMissingCarsAsync(ChampionshipId);
            }

            entrySelection = await LoadEntrySelectionAsync();
            humanDriver = await PlayerService.GetAsync(SeasonId);
            availableTeams = (await TeamService.GetActiveTeamsWithDriversAsync(ChampionshipId, humanDriver?.DriverId)).ToList();
            sessionsCache = (await RaceService.GetRaceSessionsAsync(Race.RaceId)).ToList();

            await RefreshPitCapacityAsync();

            (selectedTab, selectedSessionType) = Context.InitialTab();

            // Which of these controls can do anything depends on whether Content Manager is installed,
            // so the availability is read once per dialog rather than guessed per click.
            availability = await ResultService.GetResultImportAvailabilityAsync();

            if (availability.CanImportResults)
            {
                await LoadResultFilesAsync();
            }
            else
            {
                raceResultFiles = new List<RaceResultFileModel>();
                selectedRaceResultFile = null;
            }
        }
        catch (Exception ex)
        {
            Toast.Show(L["sessions.loadFailed", ex.Message], isError: true);
            await OnLoadFailed.InvokeAsync();
        }
        finally
        {
            isLoading = false;
        }
    }

    private void OnLuaResultImported(Guid raceId, SessionType sessionType)
    {
        _ = InvokeAsync(async () =>
        {
            if (Race.RaceId != raceId)
            {
                return;
            }

            try
            {
                sessionsCache = (await RaceService.GetRaceSessionsAsync(raceId)).ToList();
                ShowCelebration(sessionType);

                if (sessionType == SessionType.Race)
                {
                    await OnRaceResultChanged.InvokeAsync();
                }

                StateHasChanged();
            }
            catch (Exception ex)
            {
                Toast.Show(L["sessions.refreshFailed", ex.Message], isError: true);
            }
        });
    }

    private async Task RefreshPitCapacityAsync()
    {
        var race = await RaceService.GetRaceByIdAsync(Race.RaceId);

        if (race is null)
        {
            return;
        }

        Race.RaceName = race.RaceName;
        Race.TrackName = race.TrackName;
        Race.TrackLayout = race.TrackLayout;

        trackPitCount = string.IsNullOrWhiteSpace(race.TrackName)
            ? null
            : await TrackService.GetPitCountAsync(
                race.TrackName,
                string.IsNullOrWhiteSpace(race.TrackLayout) ? null : race.TrackLayout);

        enteredCarCount = await RaceService.GetEnteredCarCountAsync(Race.RaceId);
    }

    private async Task LoadResultFilesAsync()
    {
        raceResultFiles = (await ResultService.GetRaceResultFilesAsync()).ToList();
        selectedRaceResultFile = raceResultFiles.FirstOrDefault()?.FullPath;
    }

    private void SetTeamsTab()
    {
        if (!Context.HasSessionData)
        {
            selectedTab = RacePopupTab.Teams;
        }
    }

    private void SetSessionTab(SessionType type)
    {
        var context = Context;

        if (type == SessionType.Practice && !context.CanOpenPractice
            || type == SessionType.Qualifying && !context.CanOpenQualifying
            || type == SessionType.Race && !context.CanOpenRace)
        {
            return;
        }

        selectedTab = type switch
        {
            SessionType.Practice => RacePopupTab.Practice,
            SessionType.Qualifying => RacePopupTab.Qualifying,
            _ => RacePopupTab.Race
        };
        selectedSessionType = type;
        standingClassFilter = "";
    }

    private async Task<RaceDriverSelection> LoadEntrySelectionAsync()
    {
        var teamIds = (await RaceService.GetRaceTeamsAsync(Race.RaceId)).Select(t => t.TeamId);
        var excludedDriverIds = await RaceService.GetExcludedDriverIdsAsync(Race.RaceId);

        return new RaceDriverSelection(teamIds, excludedDriverIds);
    }

    private TeamModel? FindTeam(Guid teamId) => availableTeams.FirstOrDefault(t => t.TeamId == teamId);

    private async Task ToggleTeamAsync(Guid teamId)
    {
        if (isSavingTeams || FindTeam(teamId) is not { } team)
        {
            return;
        }

        entrySelection.ToggleTeam(team);
        await SaveTeamsAsync();
    }

    private async Task ToggleDriverAsync((Guid TeamId, Guid DriverId) pick)
    {
        if (isSavingTeams || FindTeam(pick.TeamId) is not { } team)
        {
            return;
        }

        entrySelection.ToggleDriver(team, pick.DriverId);
        await SaveTeamsAsync();
    }

    private async Task ToggleAllVisibleAsync()
    {
        var visible = TeamFilter.Filter(TeamFilter.Eligible(availableTeams, entrySelection.SelectedTeamIds), teamClassFilter);

        if (isSavingTeams || visible.Count == 0)
        {
            return;
        }

        var checkAll = !visible.All(t => entrySelection.IsTeamSelected(t.TeamId));

        entrySelection.SetTeams(visible, checkAll);
        await SaveTeamsAsync();
    }

    private async Task SaveTeamsAsync()
    {
        isSavingTeams = true;

        try
        {
            await RaceService.SaveRaceEntryAsync(
                Race.RaceId,
                entrySelection.SelectedTeamIds.ToList(),
                entrySelection.ExcludedDriverIds(availableTeams));
            enteredCarCount = await RaceService.GetEnteredCarCountAsync(Race.RaceId);
        }
        catch
        {
            Toast.Show(L["sessions.teamsFailed"], isError: true);
            entrySelection = await LoadEntrySelectionAsync();
            await RefreshPitCapacityAsync();
        }
        finally
        {
            isSavingTeams = false;
        }
    }

    private PitWarning safetyCarWarning = default!;
    private PitWarning pitWarning = default!;

    // The user agreed to leave cars out; kept for when the safety car is asked about after that.
    private bool cutGrid;

    private Task StartSessionAsync()
    {
        cutGrid = false;
        return LaunchSessionAsync(withoutSafetyCar: false);
    }

    private Task StartWithCutGridAsync()
    {
        cutGrid = true;
        return LaunchSessionAsync(withoutSafetyCar: false);
    }

    private Task StartWithoutSafetyCarAsync() => LaunchSessionAsync(withoutSafetyCar: true);

    private async Task LaunchSessionAsync(bool withoutSafetyCar)
    {
        if (!Context.CanStartSession || isStarting)
        {
            return;
        }

        isStarting = true;
        string? safetyCarProblem = null;
        string? pitProblem = null;

        try
        {
            var current = conditions.Get(selectedSessionType);

            await SessionLauncher.LaunchSessionAsync(
                Race.RaceId,
                selectedSessionType,
                current.Weather,
                current.SunAngle,
                current.Penalties,
                withoutSafetyCar,
                cutGrid);
            Toast.Show(L[withoutSafetyCar ? "sessions.startedNoSafetyCar" : "sessions.started", RaceFormat.SessionTypeLabel(selectedSessionType)]);
        }
        catch (SafetyCarPitCapacityException ex)
        {
            safetyCarProblem = ex.Message;
        }
        catch (PitCapacityException ex)
        {
            pitProblem = ex.Message;
        }
        catch (Exception ex)
        {
            Toast.Show(ex.Message, isError: true);
        }
        finally
        {
            isStarting = false;
        }

        // Asked once the first attempt is over, so "Yes" can start the session again.
        if (safetyCarProblem is not null)
        {
            await safetyCarWarning.ShowAsync(safetyCarProblem);
        }
        else if (pitProblem is not null)
        {
            await pitWarning.ShowAsync(pitProblem);
        }
    }

    private async Task ImportRaceResultAsync()
    {
        if (!CanImportRaceResult)
        {
            return;
        }

        var selectedFile = raceResultFiles?.FirstOrDefault(f => f.FullPath == selectedRaceResultFile);

        if (selectedFile is null)
        {
            Toast.Show(L["sessions.fileGone"], isError: true);
            return;
        }

        isImportingRaceResult = true;

        try
        {
            // Files the Lua app produced live outside the Content Manager results folder,
            // so they are imported by full path instead of by file name.
            var result = selectedFile.IsLuaResult
                ? await ResultService.ImportRaceResultFromPathAsync(Race.RaceId, selectedFile.FullPath, selectedFile.FileName)
                : await ResultService.ImportRaceResultAsync(Race.RaceId, selectedFile.FileName);

            if (selectedFile.IsLuaResult)
            {
                // Record it so the auto-import worker does not offer the same file again.
                await LuaResultImportService.RecordManualImportAsync(selectedFile.FullPath, selectedFile.FileName);
            }

            Toast.Show(
                L["sessions.importedFrom", result.Imported, result.Skipped, selectedFile.FileName],
                result.Skipped > 0);

            selectedSessionType = SessionType.Race;
            selectedTab = RacePopupTab.Race;
            sessionsCache = (await RaceService.GetRaceSessionsAsync(Race.RaceId)).ToList();
            ShowCelebration(SessionType.Race);
        }
        catch (Exception ex)
        {
            Toast.Show(ex.Message, isError: true);
        }
        finally
        {
            isImportingRaceResult = false;
        }
    }

    private FolderPicker sessionResultPicker = default!;

    /// <summary>Opens the file picker in the folder the Lua app saves practice or qualifying results in.</summary>
    private async Task OpenSessionResultPicker()
    {
        var config = await GameConfigService.GetAsync();
        var root = LuaResultPaths.ResolveRoot(config?.LuaResultPath);
        var folder = Path.Combine(
            root,
            selectedSessionType == SessionType.Practice ? LuaResultPaths.PracticeFolder : LuaResultPaths.QualifyingFolder);

        sessionResultPicker.Open(Directory.Exists(folder) ? folder : Directory.Exists(root) ? root : null);
    }

    private async Task HandleSessionResultPickedAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        isImportingSessionResult = true;

        try
        {
            var fileName = Path.GetFileName(path);

            if (new FileInfo(path).Length > MaxResultFileBytes)
            {
                throw new InvalidOperationException(L["sessions.fileTooLarge"]);
            }

            await using var stream = File.OpenRead(path);
            var result = await ResultService.ImportSessionResultAsync(Race.RaceId, selectedSessionType, stream, fileName);

            // Record it so the auto-import worker does not import the same file again.
            await LuaResultImportService.RecordManualImportAsync(path, fileName);

            Toast.Show(L["sessions.imported", result.Imported, result.Skipped], result.Skipped > 0);

            sessionsCache = (await RaceService.GetRaceSessionsAsync(Race.RaceId)).ToList();
            ShowCelebration(selectedSessionType);
        }
        catch (Exception ex)
        {
            Toast.Show(ex.Message, isError: true);
        }
        finally
        {
            isImportingSessionResult = false;
        }
    }

    private void RequireChampionshipAndSeason()
    {
        if (string.IsNullOrEmpty(ChampionshipName) || string.IsNullOrEmpty(SeasonName))
        {
            throw new InvalidOperationException(L["sessions.noSeason"]);
        }
    }

    private async Task PollSteamAsync()
    {
        try
        {
            var running = SteamStatus.IsRunning();

            if (running == steamRunning)
            {
                return;
            }

            await InvokeAsync(() =>
            {
                steamRunning = running;
                StateHasChanged();
            });
        }
        catch (ObjectDisposedException)
        {
            // The dialog closed while the check was running.
        }
    }

    public void Dispose()
    {
        RaceSessionChangeNotifier.Imported -= OnLuaResultImported;
        steamTimer?.Dispose();
    }
}
