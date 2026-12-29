using MulticlassRace.Models;
using Microsoft.AspNetCore.Components;
using MulticlassRace.Common;
using MulticlassRace.ViewModels;
using multi_class_race_dashboard.Components.Shared;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Drivers;
using MulticlassRace.Services.Teams;

namespace multi_class_race_dashboard.Components.Pages;

public partial class Drivers : IDisposable
{
    /// <summary>A driver with a car but no skin gets a random skin when a session starts.</summary>
    private static bool IsRandomSkin(DriverModel driver) =>
        !string.IsNullOrWhiteSpace(driver.Car) && string.IsNullOrWhiteSpace(driver.Skin);

    private const int PageSize = 10;

    /// <summary>The saved name is often just the folder id, so the game's own name wins once the car list is read.</summary>
    private string CarName(DriverModel driver) =>
        !driver.HasCar ? L["drivers.noCar"]
        : carOptions.FirstOrDefault(c => string.Equals(c.CarId, driver.Car, StringComparison.OrdinalIgnoreCase))?.DisplayName
        ?? (string.IsNullOrWhiteSpace(driver.CarDisplayName) ? driver.Car : driver.CarDisplayName);

    [Inject] private IDriverService DriverService { get; set; } = default!;

    [Inject] private ITeamService TeamService { get; set; } = default!;

    [Inject] private IAssettoCorsaGameConfigService ConfigService { get; set; } = default!;

    [Inject] private IAssettoCorsaContentService CarContentService { get; set; } = default!;

    [Inject] private NavigationManager Nav { get; set; } = default!;

    /// <summary>Set by the top bar's driver card: open this driver's editor straight away.</summary>
    [SupplyParameterFromQuery(Name = "edit")] public Guid? EditDriverId { get; set; }

    [Inject] private DriverDataChangeNotifier DriverNotifier { get; set; } = default!;

    [Inject] private GameConfigChangeNotifier ConfigNotifier { get; set; } = default!;

    private readonly SortState<DriverSortColumn> sort = new(DriverSortColumn.Driver);

    private List<DriverModel>? drivers;
    private List<TeamModel> teamOptions = new();
    private List<CarOptionModel> carOptions = new();
    private DriverFormModel? editingDriver;
    private bool isCreating;
    private bool isSaving;
    private bool isImporting;
    private bool isLoadingCars;
    private DriverModel? confirmDeleteDriver;
    private bool isDeleting;
    private DriverModel? viewingCar;
    private string? viewingCarDisplayName;
    private int currentPage = 1;
    private string selectedClassFilter = "";
    private string searchTerm = "";
    private string presetPath = "";
    private FolderPicker presetPicker = default!;

    private bool onlyWithoutCar;
    private bool isBatchMode;
    private bool showBatchModal;
    private readonly HashSet<Guid> selectedIds = new();

    private IReadOnlySet<string> UsedDriverNames =>
        (drivers?.Select(d => d.DriverName) ?? Enumerable.Empty<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private IEnumerable<SelectOption> ClassFilterOptions
    {
        get
        {
            var options = DriverListQuery.ClassNames(drivers ?? new()).Select(name => new SelectOption(name, name));

            return drivers is not null && DriverListQuery.HasUncategorized(drivers)
                ? options.Append(new SelectOption(DriverListQuery.UncategorizedKey, L["drivers.uncategorized"]))
                : options;
        }
    }

    private int WithoutCarCount => drivers?.Count(d => !d.HasCar) ?? 0;

    private IEnumerable<DriverModel> FilteredDrivers => DriverListQuery.Apply(
        onlyWithoutCar ? drivers!.Where(d => !d.HasCar) : drivers ?? new(), selectedClassFilter, searchTerm, sort);

    private PagedList<DriverModel> PagedDrivers
    {
        get
        {
            var page = PagedList<DriverModel>.Create(FilteredDrivers, currentPage, PageSize);
            currentPage = page.Page;
            return page;
        }
    }

    protected override void OnInitialized()
    {
        ConfigNotifier.Changed += OnConfigChanged;
    }

    protected override async Task OnInitializedAsync()
    {
        var config = await ConfigService.GetAsync();
        presetPath = ContentManagerPaths.ResolvePreset(config?.PresetPath);
        teamOptions = (await TeamService.GetActiveTeamsAsync()).ToList();
        await LoadDriversAsync();
        OpenRequestedDriver();

        // The car list is only needed by the edit dialog, so it must not hold up the table.
        _ = LoadCarsInBackgroundAsync();
    }

    protected override void OnParametersSet() => OpenRequestedDriver();

    // The Teams page picks the id up from the query string and opens that team's editor.
    private static string TeamsLink(Guid teamId) => $"teams?edit={teamId}";

    // It does not navigate to clear the query: that reloads the page and throws away the dialog just opened.
    private void OpenRequestedDriver()
    {
        if (EditDriverId is not { } id || drivers is null || editingDriver?.DriverId == id)
        {
            return;
        }

        var driver = drivers.FirstOrDefault(d => d.DriverId == id);

        if (driver is not null)
        {
            OpenEdit(driver);
        }
        else
        {
            Toast.Show(L["drivers.notFound"], isError: true);
        }
    }

    private async Task LoadCarsInBackgroundAsync()
    {
        try
        {
            await LoadCarsAsync();
            await InvokeAsync(StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
            // The page was left before the list finished loading.
        }
    }

    private async void OnConfigChanged()
    {
        try
        {
            var config = await ConfigService.GetAsync();
            presetPath = ContentManagerPaths.ResolvePreset(config?.PresetPath);
            await LoadCarsAsync();
            await InvokeAsync(StateHasChanged);
        }
        catch
        {
            // A failed refresh leaves the previous lists in place; the next change tries again.
        }
    }

    private async Task LoadCarsAsync()
    {
        isLoadingCars = true;

        try
        {
            carOptions = (await CarContentService.GetCarOptionsAsync()).ToList();
        }
        catch (Exception ex)
        {
            Toast.Show(L["drivers.carListFailed", ex.Message], isError: true);
        }
        finally
        {
            isLoadingCars = false;
        }
    }

    private async Task LoadDriversAsync(bool resetView = true)
    {
        drivers = (await DriverService.GetActiveDriversAsync()).ToList();

        if (resetView)
        {
            currentPage = 1;
            searchTerm = "";
        }
    }

    private void HandleClassFilterChanged(string value)
    {
        selectedClassFilter = value;
        currentPage = 1;
    }

    private void HandleSearchChanged(string value)
    {
        searchTerm = value;
        currentPage = 1;
    }

    /// <summary>Lists only the drivers without a car, ready to be ticked and given one together.</summary>
    private void ChooseCars()
    {
        onlyWithoutCar = true;
        isBatchMode = true;
        currentPage = 1;
        selectedIds.Clear();
    }

    private void ShowAllDrivers()
    {
        onlyWithoutCar = false;
        isBatchMode = false;
        currentPage = 1;
        selectedIds.Clear();
    }

    private void SelectAllFiltered()
    {
        var ids = FilteredDrivers.Select(d => d.DriverId).ToList();

        if (ids.All(selectedIds.Contains))
        {
            selectedIds.Clear();
        }
        else
        {
            selectedIds.UnionWith(ids);
        }
    }

    private void HandleBatchButton()
    {
        if (!isBatchMode)
        {
            isBatchMode = true;
        }
        else if (selectedIds.Count == 0)
        {
            isBatchMode = false;
        }
        else
        {
            showBatchModal = true;
        }
    }

    private void ToggleSelected(Guid id, bool selected)
    {
        if (selected)
        {
            selectedIds.Add(id);
        }
        else
        {
            selectedIds.Remove(id);
        }
    }

    private bool AllPageSelected(PagedList<DriverModel> paged) =>
        paged.Items.Any() && paged.Items.All(d => selectedIds.Contains(d.DriverId));

    private void ToggleAll(PagedList<DriverModel> paged, bool selected)
    {
        foreach (var driver in paged.Items)
        {
            ToggleSelected(driver.DriverId, selected);
        }
    }

    private async Task SaveBatchAsync((CarOptionModel? Car, AiRange? Aggression, AiRange? Strength) values)
    {
        if (values.Car is null && values.Aggression is null && values.Strength is null)
        {
            Toast.Show(L["drivers.batchNeedsAi"], isError: true);
            return;
        }

        isSaving = true;

        try
        {
            var ids = selectedIds.ToList();

            var saved = await TryAsync(async () =>
            {
                if (values.Car is { } car)
                {
                    await DriverService.BatchUpdateCarAsync(ids, car.CarId, car.DisplayName, await CarContentService.GetSkinsAsync(car.CarId));
                }

                await DriverService.BatchUpdateAiAsync(ids, values.Aggression, values.Strength);
                await LoadDriversAsync();
            }, L["drivers.saveManyFailed"]);

            if (saved)
            {
                DriverNotifier.NotifyChanged();
                Toast.Show(L["drivers.updatedMany", ids.Count]);
                showBatchModal = false;
                selectedIds.Clear();

                // Stay in the flow while there are drivers left to give a car.
                onlyWithoutCar &= WithoutCarCount > 0;
                isBatchMode = onlyWithoutCar;
            }
        }
        finally
        {
            isSaving = false;
        }
    }

    private void OpenCreate()
    {
        // New cars may have been added to the game since the list was read.
        _ = LoadCarsInBackgroundAsync();
        isCreating = true;
        editingDriver = new DriverFormModel
        {
            DriverId = Guid.NewGuid(),
            DriverName = string.Empty,
            CarDisplayName = string.Empty,
            Car = string.Empty,
            Skin = string.Empty,
            IsActive = true
        };
    }

    // A row click edits the driver; while batch-selecting it ticks the row instead.
    private void HandleRowClick(DriverModel driver)
    {
        if (isBatchMode)
        {
            ToggleSelected(driver.DriverId, !selectedIds.Contains(driver.DriverId));
            return;
        }

        OpenEdit(driver);
    }

    private void OpenEdit(DriverModel driver)
    {
        _ = LoadCarsInBackgroundAsync();
        isCreating = false;
        editingDriver = new DriverFormModel
        {
            DriverId = driver.DriverId,
            DriverName = driver.DriverName,
            CarDisplayName = driver.CarDisplayName,
            Car = driver.Car,
            Skin = driver.Skin,
            Nationality = driver.Nationality,
            Age = driver.Age,
            DriverAgression = driver.DriverAgression,
            DriverAgressionMax = driver.DriverAgressionMax,
            DriverStrength = driver.DriverStrength,
            DriverStrengthMax = driver.DriverStrengthMax,
            TeamId = driver.TeamId,
            TeamName = driver.TeamName,
            IsActive = driver.IsActive
        };
    }

    private async Task OpenCarImageAsync(DriverModel driver)
    {
        viewingCar = driver;
        viewingCarDisplayName = string.IsNullOrWhiteSpace(driver.CarDisplayName)
            ? driver.Car
            : driver.CarDisplayName.Trim();

        try
        {
            var displayName = await CarContentService.GetCarDisplayNameAsync(driver.Car);

            if (viewingCar?.DriverId == driver.DriverId && !string.IsNullOrWhiteSpace(displayName))
            {
                viewingCarDisplayName = displayName;
            }
        }
        catch
        {
            // The folder id and any saved display name are still useful when AC metadata is unreadable.
        }
    }

    private void CloseCarImage()
    {
        viewingCar = null;
        viewingCarDisplayName = null;
    }

    private void RequestDeleteEditing()
    {
        if (editingDriver is null)
        {
            return;
        }

        var match = drivers?.FirstOrDefault(d => d.DriverId == editingDriver.DriverId);

        if (match is null)
        {
            Toast.Show(L["drivers.notLoaded"], isError: true);
            return;
        }

        editingDriver = null;
        isCreating = false;
        confirmDeleteDriver = match;
    }

    private void CancelEdit()
    {
        if (isSaving)
        {
            return;
        }

        editingDriver = null;
        isCreating = false;
    }

    private async Task SaveDriverAsync()
    {
        if (editingDriver is null
            || !RequireText(editingDriver.DriverName, L["drivers.nameRequired"])
            || !RequireText(editingDriver.Car, L["drivers.carRequired"]))
        {
            return;
        }

        isSaving = true;

        try
        {
            var form = editingDriver;
            var creating = isCreating;

            var saved = await TryAsync(async () =>
            {
                if (creating)
                {
                    await DriverService.CreateDriverAsync(form);
                }
                else
                {
                    await DriverService.UpdateDriverAsync(form);
                }

                await LoadDriversAsync(resetView: creating);
            }, L["drivers.saveFailed"]);

            if (saved)
            {
                isSaving = false;
                DriverNotifier.NotifyChanged();
                Toast.Show(creating ? L["drivers.created"] : L["drivers.updated"]);
                CancelEdit();
            }
        }
        finally
        {
            isSaving = false;
        }
    }

    private async Task DeleteDriverAsync()
    {
        if (confirmDeleteDriver is null)
        {
            return;
        }

        isDeleting = true;

        try
        {
            var target = confirmDeleteDriver;

            await TryAsync(async () =>
            {
                await DriverService.DeleteDriverAsync(target.DriverId);
                confirmDeleteDriver = null;
                await LoadDriversAsync();
                DriverNotifier.NotifyChanged();
                Toast.Show(L["drivers.deleted", target.DriverName]);
            }, L["drivers.deleteFailed"]);
        }
        finally
        {
            isDeleting = false;
        }
    }

    private async Task OpenPresetPicker()
    {
        if (isImporting)
        {
            return;
        }

        var config = await ConfigService.GetAsync();
        var path = ContentManagerPaths.ResolvePreset(config?.PresetPath);

        if (!Directory.Exists(path))
        {
            Toast.Show(L["drivers.presetFolderMissing", path], isError: true);
            return;
        }

        presetPath = path;
        presetPicker.Open(path);
    }

    private async Task ImportPresetFromPath(string? presetFilePath)
    {
        if (string.IsNullOrWhiteSpace(presetFilePath))
        {
            return;
        }

        isImporting = true;

        try
        {
            await TryAsync(async () =>
            {
                var result = await DriverService.ImportAssettoCorsaPresetFileAsync(presetFilePath);

                Toast.Show(L["drivers.imported", result.PresetName, result.Added, result.Skipped]);

                await LoadDriversAsync();
                DriverNotifier.NotifyChanged();
            }, L["drivers.importFailed"]);
        }
        finally
        {
            isImporting = false;
        }
    }

    public void Dispose()
    {
        ConfigNotifier.Changed -= OnConfigChanged;
    }
}
