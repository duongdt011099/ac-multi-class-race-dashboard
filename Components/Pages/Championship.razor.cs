using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MulticlassRace.Common;
using MulticlassRace.ViewModels;
using MulticlassRace.Services.Championships;
using MulticlassRace.Services.Settings;

namespace multi_class_race_dashboard.Components.Pages;

public partial class Championship
{
    private enum SortColumn
    {
        Championship,
        Status
    }

    [Inject] private IChampionshipService ChampionshipService { get; set; } = default!;

    [Inject] private ISeasonService SeasonService { get; set; } = default!;

    [Inject] private IClassSettingService ClassSettingService { get; set; } = default!;

    [Inject] private NavigationManager Nav { get; set; } = default!;

    private readonly SortState<SortColumn> sort = new(SortColumn.Championship);

    private List<ChampionshipModel>? championships;
    private ChampionshipFormModel? editingChampionship;
    private bool isCreating;
    private bool isSaving;
    private ChampionshipModel? confirmDeleteChampionship;
    private bool isDeleting;
    private ChampionshipModel? selectedChampionship;
    private ChampionshipFormModel? detailsForm;
    private bool isSavingDetails;
    private List<SeasonModel>? seasons;
    private string? newSeasonName;
    private List<ClassSettingModel> classSettings = new();
    private Guid newSeasonClassSettingId;
    private int newSeasonRounds = MulticlassRace.Models.Season.DefaultNumberOfRounds;
    private bool isAddingSeason;
    private SeasonModel? confirmDeleteSeason;
    private bool isDeletingSeason;
    private SeasonModel? cloningSeason;
    private string? cloneSeasonName;
    private bool isCloningSeason;
    private bool isAddingSeasonOpen;
    private SeasonEditFormModel? editingSeason;
    private bool isSavingSeason;

    private IEnumerable<ChampionshipModel> DisplayChampionships
    {
        get
        {
            if (championships is null)
            {
                return Array.Empty<ChampionshipModel>();
            }

            return sort.Column switch
            {
                SortColumn.Championship => sort.Apply(championships, c => c.ChampionshipName),
                SortColumn.Status => sort.Apply(championships, c => c.IsActive),
                _ => championships
            };
        }
    }

    protected override async Task OnInitializedAsync()
    {
        await LoadChampionshipsAsync();
    }

    private async Task LoadChampionshipsAsync()
    {
        championships = (await ChampionshipService.GetActiveChampionshipsAsync()).ToList();
    }

    private void OpenCreate()
    {
        isCreating = true;
        editingChampionship = new ChampionshipFormModel
        {
            ChampionshipId = Guid.NewGuid(),
            ChampionshipName = string.Empty,
            IsActive = true
        };
    }

    private void CancelEdit()
    {
        if (isSaving)
        {
            return;
        }

        editingChampionship = null;
        isCreating = false;
    }

    private async Task SaveChampionshipAsync()
    {
        if (editingChampionship is null
            || !RequireText(editingChampionship.ChampionshipName, "Championship name is required."))
        {
            return;
        }

        isSaving = true;

        try
        {
            var form = editingChampionship;
            var creating = isCreating;
            var saved = await TryAsync(async () =>
            {
                if (creating)
                {
                    await ChampionshipService.CreateChampionshipAsync(form);
                }
                else
                {
                    await ChampionshipService.UpdateChampionshipAsync(form);
                }

                await LoadChampionshipsAsync();
            }, "Could not save championship");

            if (saved)
            {
                isSaving = false;
                Toast.Show(creating ? "Championship created." : "Championship updated.");
                CancelEdit();
            }
        }
        finally
        {
            isSaving = false;
        }
    }

    private async Task DeleteChampionshipAsync()
    {
        if (confirmDeleteChampionship is null)
        {
            return;
        }

        isDeleting = true;

        try
        {
            var target = confirmDeleteChampionship;
            await TryAsync(async () =>
            {
                await ChampionshipService.DeleteChampionshipAsync(target.ChampionshipId);
                confirmDeleteChampionship = null;
                await LoadChampionshipsAsync();
                Toast.Show($"Championship '{target.ChampionshipName}' deleted.");
            }, "Could not delete championship");
        }
        finally
        {
            isDeleting = false;
        }
    }

    private async Task OpenSeasons(ChampionshipModel championship)
    {
        selectedChampionship = championship;
        detailsForm = null;
        newSeasonName = null;
        seasons = null;

        classSettings = (await ClassSettingService.GetAllAsync()).ToList();
        newSeasonClassSettingId = classSettings.FirstOrDefault(c => c.IsDefault)?.ClassSettingId ?? Guid.Empty;

        await LoadSeasonsAsync();
    }

    private IEnumerable<ClassSettingModel> OrderedClassSettings =>
        classSettings.OrderBy(c => c.ClassSettingName, StringComparer.OrdinalIgnoreCase);

    private IEnumerable<SelectOption> ClassSettingOptions =>
        OrderedClassSettings.Select(c => new SelectOption(c.ClassSettingId.ToString(), c.ClassSettingName));

    private void NewSeasonClassSettingChanged(string value)
    {
        newSeasonClassSettingId = Guid.TryParse(value, out var parsed) ? parsed : Guid.Empty;
    }

    private static string StateIcon(SeasonState state) => state switch
    {
        SeasonState.Completed => "bi-flag-fill",
        SeasonState.InProgress => "bi-play-circle-fill",
        SeasonState.NotStarted => "bi-hourglass-split",
        _ => "bi-exclamation-triangle-fill"
    };

    private async Task LoadSeasonsAsync()
    {
        if (selectedChampionship is null)
        {
            return;
        }

        seasons = (await SeasonService.GetSeasonsByChampionshipAsync(selectedChampionship.ChampionshipId)).ToList();
    }

    // The championship is edited from its seasons popup, in a small dialog on top of it.
    private void OpenDetailsEdit()
    {
        if (selectedChampionship is null)
        {
            return;
        }

        detailsForm = new ChampionshipFormModel
        {
            ChampionshipId = selectedChampionship.ChampionshipId,
            ChampionshipName = selectedChampionship.ChampionshipName,
            IsActive = selectedChampionship.IsActive
        };
    }

    private void CloseDetailsEdit()
    {
        if (!isSavingDetails)
        {
            detailsForm = null;
        }
    }

    private async Task SaveDetailsAsync()
    {
        if (detailsForm is null || selectedChampionship is null
            || !RequireText(detailsForm.ChampionshipName, "Championship name is required."))
        {
            return;
        }

        isSavingDetails = true;

        try
        {
            var form = detailsForm;
            var saved = await TryAsync(async () =>
            {
                await ChampionshipService.UpdateChampionshipAsync(form);
                await LoadChampionshipsAsync();
            }, "Could not save championship");

            if (saved)
            {
                selectedChampionship = championships?.FirstOrDefault(c => c.ChampionshipId == form.ChampionshipId)
                    ?? selectedChampionship;
                Toast.Show("Championship updated.");
                isSavingDetails = false;
                CloseDetailsEdit();
            }
        }
        finally
        {
            isSavingDetails = false;
        }
    }

    private void CloseSeasons()
    {
        if (!isAddingSeason && !isDeletingSeason && !isCloningSeason && !isSavingDetails && !isSavingSeason)
        {
            detailsForm = null;
            isAddingSeasonOpen = false;
            editingSeason = null;
            selectedChampionship = null;
            seasons = null;
            newSeasonName = null;
        }
    }

    private void NavigateToRaces(SeasonModel season)
    {
        if (selectedChampionship is null)
        {
            return;
        }

        Nav.NavigateTo($"/races?championshipId={selectedChampionship.ChampionshipId}&seasonId={season.SeasonId}");
    }

    private void OpenAddSeason()
    {
        newSeasonName = null;
        newSeasonRounds = MulticlassRace.Models.Season.DefaultNumberOfRounds;
        newSeasonClassSettingId = classSettings.FirstOrDefault(c => c.IsDefault)?.ClassSettingId ?? Guid.Empty;
        isAddingSeasonOpen = true;
    }

    private void CloseAddSeason()
    {
        if (!isAddingSeason)
        {
            isAddingSeasonOpen = false;
        }
    }

    private async Task HandleNewSeasonEnter(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
        {
            await AddSeasonAsync();
        }
    }

    private async Task AddSeasonAsync()
    {
        if (selectedChampionship is null || !RequireText(newSeasonName, "Season name is required."))
        {
            return;
        }

        if (newSeasonClassSettingId == Guid.Empty)
        {
            Toast.Show("Select a class system for the season.", isError: true);
            return;
        }

        isAddingSeason = true;

        try
        {
            var championship = selectedChampionship;
            await TryAsync(async () =>
            {
                await SeasonService.CreateSeasonAsync(
                    championship.ChampionshipId, newSeasonName!, newSeasonClassSettingId, newSeasonRounds);
                newSeasonName = null;
                isAddingSeasonOpen = false;
                await LoadSeasonsAsync();
                await LoadChampionshipsAsync();
                Toast.Show($"Season added to '{championship.ChampionshipName}'.");
            }, "Could not add season");
        }
        finally
        {
            isAddingSeason = false;
        }
    }

    private void OpenSeasonEdit(SeasonModel season)
    {
        editingSeason = SeasonEditFormModel.From(season);
    }

    private void CloseSeasonEdit()
    {
        if (!isSavingSeason)
        {
            editingSeason = null;
        }
    }

    private void EditSeasonClassSettingChanged(string value)
    {
        if (editingSeason is not null)
        {
            editingSeason.ClassSettingId = Guid.TryParse(value, out var parsed) ? parsed : Guid.Empty;
        }
    }

    private async Task SaveSeasonEditAsync()
    {
        if (editingSeason is null)
        {
            return;
        }

        var form = editingSeason;

        if (!form.RoundsChanged && !form.ClassSettingChosen)
        {
            CloseSeasonEdit();
            return;
        }

        isSavingSeason = true;

        try
        {
            var saved = await TryAsync(async () =>
            {
                if (form.ClassSettingChosen)
                {
                    await SeasonService.SetSeasonClassSettingAsync(form.SeasonId, form.ClassSettingId);
                }

                if (form.RoundsChanged)
                {
                    await SeasonService.SetSeasonRoundsAsync(form.SeasonId, form.NumberOfRounds!.Value);
                }
            }, "Could not save the season");

            // Reload either way: part of the change may have been saved, and the season may have just finished.
            await LoadSeasonsAsync();

            if (saved)
            {
                Toast.Show($"Season '{form.SeasonName}' updated.");
                isSavingSeason = false;
                CloseSeasonEdit();
            }
        }
        finally
        {
            isSavingSeason = false;
        }
    }

    // Deleting starts from the Edit dialog; the usual confirmation follows.
    private void RequestDeleteEditingSeason()
    {
        if (editingSeason is null || !editingSeason.CanDelete)
        {
            return;
        }

        confirmDeleteSeason = seasons?.FirstOrDefault(s => s.SeasonId == editingSeason.SeasonId);
        editingSeason = null;
    }

    private async Task DeleteSeasonAsync()
    {
        if (confirmDeleteSeason is null)
        {
            return;
        }

        isDeletingSeason = true;

        try
        {
            var target = confirmDeleteSeason;
            await TryAsync(async () =>
            {
                await SeasonService.DeleteSeasonAsync(target.SeasonId);
                confirmDeleteSeason = null;
                await LoadSeasonsAsync();
                await LoadChampionshipsAsync();
                Toast.Show($"Season '{target.SeasonName}' deleted.");
            }, "Could not delete season");
        }
        finally
        {
            isDeletingSeason = false;
        }
    }

    private void OpenCloneDialog(SeasonModel season)
    {
        cloningSeason = season;
        cloneSeasonName = $"{season.SeasonName} (copy)";
    }

    private void CloseCloneDialog()
    {
        if (!isCloningSeason)
        {
            cloningSeason = null;
            cloneSeasonName = null;
        }
    }

    private async Task HandleCloneNameEnter(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
        {
            await CloneSeasonAsync();
        }
    }

    private async Task CloneSeasonAsync()
    {
        if (cloningSeason is null || !RequireText(cloneSeasonName, "Season name is required."))
        {
            return;
        }

        isCloningSeason = true;

        try
        {
            var source = cloningSeason;
            var name = cloneSeasonName!;
            await TryAsync(async () =>
            {
                await SeasonService.CloneSeasonAsync(source.SeasonId, name);
                cloningSeason = null;
                cloneSeasonName = null;
                await LoadSeasonsAsync();
                await LoadChampionshipsAsync();
                Toast.Show($"Season '{name}' cloned.");
            }, "Could not clone season");
        }
        finally
        {
            isCloningSeason = false;
        }
    }
}
