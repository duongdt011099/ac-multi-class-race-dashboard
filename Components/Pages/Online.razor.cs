using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Online;
using MulticlassRace.Services.Settings;
using MulticlassRace.ViewModels;

namespace multi_class_race_dashboard.Components.Pages;

/// <summary>
/// The Online tab: host a LAN lobby or join one. The lobby itself lives in the app-wide
/// <see cref="LobbyClient"/>, so this page only shows it and forwards what the user does.
/// </summary>
public partial class Online : IDisposable
{
    [Inject] private LobbyClient Lobby { get; set; } = default!;

    [Inject] private OnlineProfileStore Profile { get; set; } = default!;

    [Inject] private IHostNetworkCheck NetworkCheck { get; set; } = default!;

    [Inject] private ILanAddressProvider LanAddresses { get; set; } = default!;

    [Inject] private ITrackService TrackService { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;

    [Inject] private IClassSettingService ClassSettingService { get; set; } = default!;

    [Inject] private MulticlassRace.Services.Drivers.IDriverService DriverService { get; set; } = default!;

    [Inject] private IAssettoCorsaContentService ContentService { get; set; } = default!;

    // For the host's Class Setup: the championship drivers and cars the Quick Race driver picker offers.
    private List<DriverModel> teamDrivers = new();
    private IReadOnlyList<CarOptionModel> cars = Array.Empty<CarOptionModel>();

    /// <summary>The cars on this PC, by folder name: the car picker marks the host's other cars as downloads.</summary>
    private HashSet<string> installedCars = new(StringComparer.OrdinalIgnoreCase);
    private bool showCarPicker;

    /// <summary>
    /// This driver had all the race's files at some point in this lobby. From then on, files the race needs later (a car
    /// someone picked, another track) download in the background, shown in the driver list, without the popup.
    /// </summary>
    private bool hadFiles;

    /// <summary>The "Getting the Race Files" popup is up; it closes itself (animated) once the files are ready.</summary>
    private bool downloadPopup;

    private List<ClassSettingModel> classSettings = new();
    private LobbyClassSetup classSetup = new();
    private bool showClassPopup;
    private ContentSyncState? lastContentState;

    // Online races have no offline human driver: each driver brings their own car (next phase).
    private static readonly QuickRaceHuman noHuman = new(string.Empty, string.Empty, string.Empty, string.Empty);

    private bool isLoading = true;
    private string? nickname;
    private string playerId = string.Empty;
    private string joinAddress = string.Empty;
    private string? joinError;
    private bool showNickname;
    private bool isChecking;
    private bool isCreating;
    private bool isJoining;
    private bool skipHostChecks;
    private bool confirmClose;
    private LobbyDriver? kickTarget;

    /// <summary>Null when the network check dialog is closed; otherwise whether it leads to creating a lobby.</summary>
    private bool? networkCheckFor;
    private NetworkCheckReport? networkReport;

    private QuickRaceSettingsModel hostSettings = new();
    private List<TrackOptionModel> tracks = new();
    private List<TrackLayoutOptionModel> layouts = new();
    private string? layoutsFor;
    private IReadOnlyList<LanAddress> lanAddresses = Array.Empty<LanAddress>();

    private bool isBusy => isChecking || isCreating || isJoining;

    protected override async Task OnInitializedAsync()
    {
        Lobby.Changed += OnLobbyChanged;

        try
        {
            nickname = await Profile.GetNicknameAsync();
            playerId = await Profile.GetPlayerIdAsync();
            joinAddress = await Profile.GetLastAddressAsync() ?? string.Empty;
            skipHostChecks = await Profile.GetSkipHostChecksAsync();
            hostSettings = await Profile.GetHostSettingsAsync();
            tracks = (await TrackService.GetTrackOptionsAsync()).ToList();
            classSettings = (await ClassSettingService.GetAllAsync()).ToList();
            teamDrivers = (await DriverService.GetActiveDriversAsync()).Where(d => !d.IsHuman).ToList();
            await LoadCarsAsync();

            // Also when the page opens while already hosting: Class Setup edits the host's saved setup.
            classSetup = await Profile.GetHostClassSetupAsync() ?? LobbyClassSetup.CreateDefault(classSettings);
            await LoadLayoutsAsync();
            lanAddresses = LanAddresses.GetAddresses();

            UpdateDownloadPopup();

            // First visit: the nickname comes before anything else can be done here.
            showNickname = nickname is null && !Lobby.InLobby;
        }
        catch (Exception ex)
        {
            Toast.Show($"Could not load the Online tab: {ex.Message}", isError: true);
        }
        finally
        {
            isLoading = false;
        }
    }

    private void OnLobbyChanged() => _ = InvokeAsync(async () =>
    {
        // The host's track has just been downloaded: read the tracks again so its pictures and name show.
        var state = Lobby.Me?.Content?.State;

        if (state == ContentSyncState.Ready && lastContentState != ContentSyncState.Ready)
        {
            try
            {
                tracks = (await TrackService.GetTrackOptionsAsync()).ToList();
                await LoadCarsAsync();
            }
            catch (Exception)
            {
                // The summary keeps its "not installed" note until the next visit.
            }
        }

        lastContentState = state;

        if (state == ContentSyncState.Ready && !downloadPopup)
        {
            hadFiles = true;
        }

        UpdateDownloadPopup();
        StateHasChanged();
    });

    private async Task SaveNicknameAsync(string value)
    {
        if (await TryAsync(() => Profile.SetNicknameAsync(value), "Could not save the nickname"))
        {
            nickname = value;
            showNickname = false;
        }
    }

    private async Task CreateLobbyAsync()
    {
        if (nickname is null)
        {
            showNickname = true;
            return;
        }

        isChecking = true;

        try
        {
            networkReport = await NetworkCheck.RunAsync();
        }
        finally
        {
            isChecking = false;
        }

        if (skipHostChecks && networkReport.AllPassed)
        {
            await StartHostingAsync();
            return;
        }

        networkCheckFor = true;
    }

    private void OpenNetworkCheck(bool forCreate)
    {
        networkReport = null;
        networkCheckFor = forCreate;
    }

    private void CloseNetworkCheck()
    {
        networkCheckFor = null;
        networkReport = null;
    }

    private async Task ConfirmCreateAsync(bool skipNextTime)
    {
        skipHostChecks = skipNextTime;
        await TryAsync(() => Profile.SetSkipHostChecksAsync(skipNextTime));
        CloseNetworkCheck();
        await StartHostingAsync();
    }

    private async Task StartHostingAsync()
    {
        isCreating = true;
        lanAddresses = LanAddresses.GetAddresses();

        try
        {
            await Lobby.HostAsync(nickname!, playerId, hostSettings.ToLobbySettings(tracks, layouts), classes: await StartingClassesAsync());
        }
        catch (LobbyJoinException ex)
        {
            Toast.Show(ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            Toast.Show($"Could not create the lobby: {ex.Message}", isError: true);
        }
        finally
        {
            isCreating = false;
        }
    }

    private async Task JoinLobbyAsync()
    {
        if (nickname is null)
        {
            showNickname = true;
            return;
        }

        joinError = null;
        isJoining = true;

        try
        {
            await Lobby.JoinAsync(joinAddress, nickname, playerId);
            UpdateDownloadPopup();
            await Profile.SetLastAddressAsync(joinAddress);
        }
        catch (LobbyJoinException ex)
        {
            joinError = ex.Message;
        }
        catch (Exception ex)
        {
            joinError = $"Could not join the lobby: {ex.Message}";
        }
        finally
        {
            isJoining = false;
        }
    }

    private async Task<IReadOnlyList<LobbyClass>> StartingClassesAsync()
    {
        classSetup = await Profile.GetHostClassSetupAsync() ?? LobbyClassSetup.CreateDefault(classSettings);
        return classSetup.Resolve(classSettings);
    }

    private async Task HandleClassSetupChangedAsync()
    {
        await TryAsync(() => Profile.SetHostClassSetupAsync(classSetup), "Could not save the classes");

        if (Lobby.IsHost && Lobby.Status == LobbyConnectionStatus.Connected)
        {
            await TryAsync(() => Lobby.UpdateClassesAsync(classSetup.Resolve(classSettings)), "Could not send the classes to the lobby");
        }
    }

    /// <summary>A driver without the race's files gets the popup; it stays until it has closed itself.</summary>
    private void UpdateDownloadPopup()
    {
        if (!Lobby.InLobby || Lobby.IsHost)
        {
            downloadPopup = false;
            hadFiles = false;
        }
        else if (Lobby.Me?.Content?.State != ContentSyncState.Ready && !hadFiles)
        {
            downloadPopup = true;
        }
    }

    private void HandleDownloadFinished()
    {
        downloadPopup = false;
        hadFiles = true;
    }

    private async Task LoadCarsAsync()
    {
        cars = await ContentService.GetCarOptionsAsync();
        installedCars = cars.Select(c => c.CarId).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The driver's own car, from the host's cars; null when the lobby took it.</summary>
    private async Task<string?> ChooseCarAsync(LobbyCarChoice choice)
    {
        try
        {
            var error = await Lobby.ChooseCarAsync(choice.Car, choice.Skin);

            if (error is not null)
            {
                Toast.Show(error, isError: true);
            }

            return error;
        }
        catch (Exception ex)
        {
            Toast.Show($"Could not pick the car: {ex.Message}", isError: true);
            return ex.Message;
        }
    }

    /// <summary>
    /// AI drivers picked with the Quick Race picker. Names are made to fit online nicknames (and each other) before they
    /// go to the lobby, which turns away anything else.
    /// </summary>
    private async Task AddAiAsync(LobbyAiAdd add)
    {
        var taken = Lobby.Snapshot?.Drivers.Select(d => d.Name).ToList() ?? new List<string>();
        var drivers = new List<LobbyAiDriver>();

        foreach (var entry in add.Entries)
        {
            entry.DriverName = OnlineNickname.MakeUnique(entry.DriverName, taken);
            taken.Add(entry.DriverName);
            drivers.Add(entry.ToLobbyAi());
        }

        try
        {
            if (await Lobby.AddAiDriversAsync(add.ClassId, drivers) is { } error)
            {
                Toast.Show(error, isError: true);
            }
        }
        catch (Exception ex)
        {
            Toast.Show($"Could not add the AI drivers: {ex.Message}", isError: true);
        }
    }

    private async Task UpdateAiAsync((string SlotId, QuickRaceEntryModel Entry) edit)
    {
        var others = Lobby.Snapshot?.Drivers.Where(d => d.SlotId != edit.SlotId).Select(d => d.Name) ?? Enumerable.Empty<string>();
        edit.Entry.DriverName = OnlineNickname.MakeUnique(edit.Entry.DriverName, others);

        try
        {
            if (await Lobby.UpdateAiDriverAsync(edit.SlotId, edit.Entry.ToLobbyAi()) is { } error)
            {
                Toast.Show(error, isError: true);
            }
        }
        catch (Exception ex)
        {
            Toast.Show($"Could not change the AI driver: {ex.Message}", isError: true);
        }
    }

    private Task RemoveAiAsync(LobbyDriver driver) =>
        TryAsync(() => Lobby.RemoveAiDriverAsync(driver.SlotId), "Could not remove the AI driver");

    private Task MoveDriverAsync(LobbyDriverMove move) =>
        TryAsync(() => Lobby.MoveDriverAsync(move.SlotId, move.ClassId, move.BeforeSlotId), "Could not move the driver");

    private Task LeaveAsync() => TryAsync(Lobby.LeaveAsync, "Could not leave the lobby");

    private async Task CloseLobbyAsync()
    {
        isCreating = true;

        try
        {
            await TryAsync(Lobby.LeaveAsync, "Could not close the lobby");
        }
        finally
        {
            isCreating = false;
            confirmClose = false;
        }
    }

    private async Task KickAsync()
    {
        var target = kickTarget;
        kickTarget = null;

        if (target is not null)
        {
            await TryAsync(() => Lobby.KickAsync(target.SlotId), "Could not kick the driver");
        }
    }

    private Task ToggleReadyAsync() =>
        TryAsync(() => Lobby.SetReadyAsync(!(Lobby.Me?.IsReady ?? false)), "Could not change your ready state");

    private async Task<string?> SendChatAsync(string text)
    {
        try
        {
            var error = await Lobby.SendChatAsync(text);

            if (error is not null)
            {
                Toast.Show(error, isError: true);
            }

            return error;
        }
        catch (Exception ex)
        {
            Toast.Show($"The message was not sent: {ex.Message}", isError: true);
            return ex.Message;
        }
    }

    private async Task CopyAsync(string text)
    {
        try
        {
            await JS.InvokeVoidAsync("navigator.clipboard.writeText", text);
            Toast.Show($"Copied {text}");
        }
        catch (JSException)
        {
            Toast.Show("Could not copy the address.", isError: true);
        }
    }

    private async Task LoadLayoutsAsync()
    {
        var track = hostSettings.TrackName;
        layoutsFor = track;
        layouts = string.IsNullOrWhiteSpace(track)
            ? new List<TrackLayoutOptionModel>()
            : (await TrackService.GetTrackLayoutOptionsAsync(track)).ToList();
    }

    private async Task HandleTrackChangedAsync()
    {
        await LoadLayoutsAsync();

        // A track with a default layout needs no choice: a blank layout is that default.
        if (RaceFormRules.HasDefaultLayout(layouts))
        {
            hostSettings.TrackLayout = string.Empty;
        }
    }

    private async Task HandleSettingsChangedAsync()
    {
        if (!string.Equals(layoutsFor, hostSettings.TrackName, StringComparison.OrdinalIgnoreCase))
        {
            await HandleTrackChangedAsync();
        }

        await TryAsync(() => Profile.SetHostSettingsAsync(hostSettings), "Could not save the race settings");

        if (Lobby.IsHost && Lobby.Status == LobbyConnectionStatus.Connected)
        {
            await TryAsync(() => Lobby.UpdateRaceSettingsAsync(hostSettings.ToLobbySettings(tracks, layouts)),
                "Could not send the race settings to the lobby");
        }
    }

    public void Dispose()
    {
        Lobby.Changed -= OnLobbyChanged;
    }
}
