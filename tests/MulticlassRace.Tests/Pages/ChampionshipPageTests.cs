using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using multi_class_race_dashboard.Components.Pages;
using MulticlassRace.Tests.Support;
using Season = MulticlassRace.Models.Season;
using MulticlassRace.Services.Notifications;

namespace MulticlassRace.Tests.Pages;

public class ChampionshipPageTests : PageTestContext
{
    private static void Create(IRenderedComponent<Championship> cut, string name)
    {
        cut.Find(".wec-toolbar__btn").Click();
        cut.WaitForElement("#champ-manual").Click();
        cut.Find("#championship-name").Change(name);
        cut.Find(".wec-modal__btn--primary").Click();
    }

    [Fact]
    public void Renders_EmptyStateWhenNoChampionships()
    {
        var cut = RenderComponent<Championship>();

        cut.WaitForAssertion(() => Assert.Equal("No championships found", cut.Find("td.wec-empty").TextContent));
    }

    [Fact]
    public void Create_AddsRowAndClosesModal()
    {
        var cut = RenderComponent<Championship>();
        cut.WaitForElement(".wec-toolbar__btn");

        Create(cut, "WEC 2026");

        cut.WaitForAssertion(() =>
        {
            Assert.Empty(cut.FindAll(".wec-modal"));
            Assert.Contains("WEC 2026", cut.Find("tbody").TextContent);
        });
    }

    [Theory]
    [InlineData(0, "WEC", 9, false)]
    [InlineData(1, "IMSA", 11, true)]
    [InlineData(2, "ELMS", 6, true)]
    public async Task CreateFromPreset_CreatesTheCalendarWithoutTracks(int preset, string name, int rounds, bool newClasses)
    {
        var cut = RenderComponent<Championship>();
        cut.WaitForElement(".wec-toolbar__btn").Click();
        cut.WaitForElement("#champ-use-preset").Click();
        cut.FindAll(".wec-preset")[preset].Click();
        Assert.Equal(rounds, cut.FindAll(".wec-preset-rounds li").Count);

        cut.Find(".wec-modal__btn--primary").Click();

        var nav = Services.GetRequiredService<NavigationManager>();
        cut.WaitForAssertion(() => Assert.Contains("/races?championshipId=", nav.Uri));

        await using var context = Db.CreateContext();
        var season = await context.Seasons
            .Include(s => s.Championship).Include(s => s.ClassSetting).Include(s => s.Races)
            .SingleAsync();
        Assert.Equal((name, "2027", rounds), (season.Championship.ChampionshipName, season.SeasonName, season.NumberOfRounds));
        Assert.Equal(name, season.ClassSetting!.ClassSettingName);
        Assert.Equal(newClasses ? 2 : 1, await context.ClassSettings.CountAsync());
        Assert.Single(await context.ClassSettings.Where(c => c.IsDefault).ToListAsync());
        Assert.Equal(Enumerable.Range(1, rounds), season.Races.Select(r => r.RoundNumber!.Value).Order());
        Assert.All(season.Races, r =>
        {
            Assert.Null(r.TrackName);
            Assert.NotNull(r.Venue);
            Assert.True(r.TimedRaceMinutes is >= 100 and <= 24 * 60);
            Assert.Equal(season.ClassSettingId, r.ClassSettingId);
        });
    }

    [Fact]
    public async Task CreateFromPreset_CanAddTheOfficialClassesBesideASettingWithTheSameName()
    {
        var cut = RenderComponent<Championship>();
        cut.WaitForElement(".wec-toolbar__btn").Click();
        cut.WaitForElement("#champ-use-preset").Click();
        cut.Find("#preset-class").Change("");
        cut.Find(".wec-modal__btn--primary").Click();

        var nav = Services.GetRequiredService<NavigationManager>();
        cut.WaitForAssertion(() => Assert.Contains("/races?championshipId=", nav.Uri));

        await using var context = Db.CreateContext();
        var created = await context.ClassSettings.Include(c => c.Items).SingleAsync(c => c.ClassSettingName == "WEC 2027");
        Assert.Equal(new[] { "Hypercar", "LMGT3" }, created.Items.OrderBy(i => i.Order).Select(i => i.Name));
        Assert.False(created.IsDefault);
    }

    [Fact]
    public void Presets_UseKnownCountriesInCalendarOrder()
    {
        foreach (var preset in MulticlassRace.Services.Championships.ChampionshipPresets.All)
        {
            Assert.All(preset.Rounds, r => Assert.Contains(r.Country, MulticlassRace.Models.Countries.All));
            Assert.Equal(preset.Rounds.OrderBy(r => r.Date), preset.Rounds);
        }
    }

    [Fact]
    public void Create_WithoutName_ShowsRequiredToast()
    {
        ToastMessage? toast = null;
        Toast.ToastChanged += message => toast = message;

        var cut = RenderComponent<Championship>();
        cut.WaitForElement(".wec-toolbar__btn");
        Create(cut, "  ");

        Assert.Equal("Championship name is required.", toast?.Message);
        Assert.NotEmpty(cut.FindAll(".wec-modal"));
    }

    [Fact]
    public void Sorting_ByChampionshipTogglesDirection()
    {
        var cut = RenderComponent<Championship>();
        cut.WaitForElement(".wec-toolbar__btn");
        Create(cut, "Alpha");
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")));
        Create(cut, "Beta");
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")));

        IEnumerable<string> Names() => cut.FindAll("tbody tr .wec-champ__name").Select(td => td.TextContent);
        Assert.Equal(new[] { "Alpha", "Beta" }, Names());

        cut.Find("th .wec-table__sort").Click();

        Assert.Equal(new[] { "Beta", "Alpha" }, Names());
    }

    [Fact]
    public void ClickingRow_OpensSeasonsModalAndAddsSeason()
    {
        var cut = RenderComponent<Championship>();
        cut.WaitForElement(".wec-toolbar__btn");
        Create(cut, "WEC");
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")));

        cut.Find("tbody tr").Click();
        cut.WaitForAssertion(() => Assert.Contains("No seasons yet", cut.Markup));
        Assert.Contains("WEC — Seasons", cut.Find(".wec-modal__header span").TextContent);

        cut.FindAll(".wec-seasons__toolbar-actions .wec-toolbar__btn").Single(b => b.TextContent.Contains("Add season")).Click();
        cut.Find("#new-season-name").Input("2026");
        cut.FindAll(".wec-modal__btn--primary").Last().Click();

        cut.WaitForAssertion(() => Assert.Equal(new[] { "2026" }, SeasonNames(cut)));
        Assert.Empty(cut.FindAll("#new-season-name"));
        Assert.Contains("Not started", cut.Find(".wec-season-state").TextContent);
        Assert.Equal("1 season · 1 open", cut.Find(".wec-seasons__summary").TextContent);
    }

    private async Task<IRenderedComponent<Championship>> OpenSeasonsModalAsync(params Season[] seasons)
    {
        await using (var context = Db.CreateContext())
        {
            var championship = new MulticlassRace.Models.Championship { ChampionshipId = Guid.NewGuid(), ChampionshipName = "WEC" };
            foreach (var season in seasons)
            {
                season.Championship = championship;
            }

            context.Seasons.AddRange(seasons);
            await context.SaveChangesAsync();
        }

        var cut = RenderComponent<Championship>();
        cut.WaitForElement("tbody tr.wec-row-clickable").Click();
        cut.WaitForElement(".wec-season-row");
        return cut;
    }

    /// <summary>Without the line about the player that follows each name.</summary>
    private static IEnumerable<string> SeasonNames(IRenderedComponent<Championship> cut)
        => cut.FindAll("td.wec-seasons__name").Select(n => n.TextContent[..4]);

    private static Season NewSeason(string name, int? rounds = 8, bool finished = false) => new()
    {
        SeasonId = Guid.NewGuid(),
        SeasonName = name,
        Championship = null!,
        NumberOfRounds = rounds,
        IsFinished = finished,
        FinishedAt = finished ? new DateTime(2025, 11, 1) : null
    };

    [Fact]
    public async Task SeasonsModal_ListsOpenSeasonsFirstAndLocksCompletedOnes()
    {
        var cut = await OpenSeasonsModalAsync(NewSeason("2025", rounds: 1, finished: true), NewSeason("2026"));

        Assert.Equal(new[] { "2026", "2025" }, SeasonNames(cut));

        var completed = cut.Find(".wec-season-row--completed");
        Assert.Contains("Completed", completed.TextContent);
        Assert.Null(completed.QuerySelector("button[title='Edit 2025']"));
        Assert.NotNull(completed.QuerySelector(".wec-seasons__lock"));

        Assert.NotNull(cut.Find(".wec-season-row--notstarted").QuerySelector("button[title='Edit 2026']"));
        Assert.Equal("2 seasons · 1 open · 1 completed", cut.Find(".wec-seasons__summary").TextContent);
    }

    [Fact]
    public async Task EditSeason_SavesRoundsWithoutLeavingThePage()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        var cut = await OpenSeasonsModalAsync(NewSeason("2026"));
        var startUri = nav.Uri;

        cut.Find("button[title='Edit 2026']").Click();
        cut.Find("#edit-season-rounds").Change("10");
        cut.FindAll(".wec-modal__btn--primary").Last().Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#edit-season-rounds")));
        Assert.Equal("0 / 10", cut.Find(".wec-season-progress__text").TextContent);
        Assert.Equal(startUri, nav.Uri);
    }

    [Fact]
    public async Task EditSeason_DeleteAsksForConfirmationAndRemovesTheSeason()
    {
        var cut = await OpenSeasonsModalAsync(NewSeason("2026"), NewSeason("2027"));

        cut.Find("button[title='Edit 2026']").Click();
        cut.Find(".wec-modal__btn--danger-ghost").Click();
        cut.Find(".wec-modal__btn--danger").Click();

        cut.WaitForAssertion(() => Assert.Equal(new[] { "2027" }, SeasonNames(cut)));
    }

    [Fact]
    public async Task ClickingSeasonRow_OpensItsRaces()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        var cut = await OpenSeasonsModalAsync(NewSeason("2026"));

        cut.Find(".wec-season-row").Click();

        Assert.Contains("/races?championshipId=", nav.Uri);
    }

    [Fact]
    public async Task EditChampionship_RenamesFromTheSeasonsModal()
    {
        var cut = await OpenSeasonsModalAsync(NewSeason("2026"));

        cut.FindAll(".wec-seasons__toolbar-actions .wec-toolbar__btn").Single(b => b.TextContent.Contains("Edit championship")).Click();
        cut.Find("#championship-detail-name").Change("WEC Endurance");
        cut.FindAll(".wec-modal__btn--primary").Last().Click();

        cut.WaitForAssertion(() => Assert.Contains("WEC Endurance — Seasons", cut.Find(".wec-modal__header span").TextContent));
        Assert.Empty(cut.FindAll("#championship-detail-name"));
    }

    [Fact]
    public void DeleteChampionship_ConfirmsAndRemovesRow()
    {
        var cut = RenderComponent<Championship>();
        cut.WaitForElement(".wec-toolbar__btn");
        Create(cut, "Gone");
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")));

        cut.Find("button[title='Delete Gone']").Click();
        cut.Find(".wec-modal__btn--danger").Click();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("td.wec-empty")));
    }
}
