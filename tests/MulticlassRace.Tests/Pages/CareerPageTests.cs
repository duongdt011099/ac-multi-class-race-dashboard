using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MulticlassRace.Models;
using MulticlassRace.Services.Career;
using MulticlassRace.Tests.Support;
using MulticlassRace.ViewModels;
using CareerPage = multi_class_race_dashboard.Components.Pages.CareerPage;

namespace MulticlassRace.Tests.Pages;

public class CareerPageTests : PageTestContext
{
    private sealed class RecordingLauncher : ICareerLauncher
    {
        public List<SessionType> Launches { get; } = new();

        public Task LaunchAsync(Guid careerId, SessionType sessionType, bool cutGrid = false)
        {
            Launches.Add(sessionType);
            return Task.CompletedTask;
        }
    }

    private readonly RecordingLauncher launcher = new();

    public CareerPageTests()
    {
        Services.AddScoped<ICareerService, CareerService>();
        Services.AddSingleton<ICareerLauncher>(launcher);
        Services.AddSingleton<CareerChangeNotifier>();
    }

    /// <summary>Opens a career that is already set up, with its calendar confirmed.</summary>
    private IRenderedComponent<CareerPage> RenderCareer(Action<CareerState>? change = null)
    {
        Create("Test Team", state =>
        {
            foreach (var circuit in state.Events.Select(e => e.Circuit).Distinct())
            {
                state.Tracks[circuit] = new CareerTrack { TrackName = "monza" };
            }

            foreach (var model in CareerEngine.MissingCars(state).ToList())
            {
                state.Cars[model.Key] = "ferrari_499p";
            }

            CareerEngine.ConfirmCalendar(state);
            CareerEngine.SignCrew(state, CareerEngine.SuggestCrew(state).Select(d => d.Name).ToList());
            change?.Invoke(state);
        });
        var cut = RenderComponent<CareerPage>();
        cut.WaitForElement(".wec-save__open").Click();
        cut.WaitForElement(".wec-career-bar");
        return cut;
    }

    private Guid Create(string team, Action<CareerState>? change = null)
    {
        using var scope = Services.CreateScope();
        var careers = scope.ServiceProvider.GetRequiredService<ICareerService>();
        var id = careers.CreateAsync(new CareerFormModel { DriverName = "Test Player", TeamName = team }).GetAwaiter().GetResult().Id;

        if (change is not null)
        {
            careers.UpdateAsync(id, change).GetAwaiter().GetResult();
        }

        return id;
    }

    /// <summary>The setup of a first career, past the question about the rivals.</summary>
    private IRenderedComponent<CareerPage> RenderSetup()
    {
        DriverService.Drivers.Add(FakeDriverService.Driver("Alonso"));
        var cut = RenderComponent<CareerPage>();
        cut.WaitForElement(".wec-starter__card").Click();
        cut.WaitForElement("#career-team");
        return cut;
    }

    /// <summary>On the renderer's own thread: a redraw between finding a button and clicking it would replace the button.</summary>
    private static void Click(IRenderedComponent<CareerPage> cut, string label, string scope = "")
        => cut.InvokeAsync(() => cut.FindAll(scope + " button").First(b => b.TextContent.Contains(label)).Click()).GetAwaiter().GetResult();

    private static string Bar(IRenderedComponent<CareerPage> cut) => cut.Find(".wec-career-bar").TextContent;

    [Fact]
    public void OpenedCareer_ShowsTheTeamAndTheFirstRaceOfTheYear()
    {
        var cut = RenderCareer();

        Assert.Contains("Test Team", Bar(cut));
        Assert.Contains("GT3", Bar(cut));
        Assert.Contains("24 Hours of Daytona", cut.Find(".wec-career-next").TextContent);
    }

    [Fact]
    public void EveryTab_Renders()
    {
        var cut = RenderCareer();

        for (var i = 0; i < cut.FindAll(".wec-career-tabs .wec-tab").Count; i++)
        {
            cut.FindAll(".wec-career-tabs .wec-tab")[i].Click();
            Assert.DoesNotMatch(@">\s*career\.[a-z]", cut.Markup);
        }
    }

    [Fact]
    public void SeveralCareers_AreListed_AndDeletingOneKeepsTheOthers()
    {
        Create("Alpha");
        Create("Beta");
        var cut = RenderComponent<CareerPage>();
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".wec-save__open").Count));

        cut.FindAll("article.wec-save").Single(s => s.TextContent.Contains("Alpha")).QuerySelectorAll("button").Last().Click();
        cut.WaitForElement(".wec-modal__btn--danger").Click();

        cut.WaitForAssertion(() => Assert.Contains("Beta", Assert.Single(cut.FindAll("article.wec-save")).TextContent));
    }

    [Fact]
    public void WithoutAnyDriver_TheCareerIsLocked()
    {
        var cut = RenderComponent<CareerPage>();

        cut.WaitForElement(".wec-career-locked");
        Assert.Empty(cut.FindAll("#career-team"));
    }

    [Fact]
    public void NewSeason_FirstAsksForTheRounds()
    {
        Create("Test Team");
        var cut = RenderComponent<CareerPage>();
        cut.WaitForElement(".wec-save__open").Click();

        cut.WaitForElement(".wec-review");
        Assert.Empty(cut.FindAll(".wec-career-next"));
    }

    [Fact]
    public void ABronzeDriver_HasOneSponsorPlace_AndTheOthersAreLocked()
    {
        var cut = RenderCareer();

        Click(cut, "Sponsors", ".wec-career-tabs");

        Assert.Equal(4, cut.FindAll(".wec-place").Count);
        Assert.Equal(3, cut.FindAll(".wec-place__box--locked").Count);
    }

    [Fact]
    public void AGoldDriver_SignsASponsor_AfterConfirming()
    {
        var cut = RenderCareer(state => state.Rating = 90);
        Click(cut, "Sponsors", ".wec-career-tabs");
        Assert.Equal(3, cut.FindAll(".wec-place__box--free").Count);

        cut.Find(".wec-place__box--free").Click();
        cut.WaitForElement(".wec-modal .wec-deal").Click();
        cut.WaitForElement(".wec-confirm .wec-modal__btn--primary").Click();

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".wec-place__box--free").Count));
    }

    [Fact]
    public async Task SimulatedQualifying_OnATrackWithTooFewPits_AsksFirst_AndYesRunsASmallerField()
    {
        TrackService.PitCount = 20;
        var cut = RenderCareer(state =>
        {
            state.Settings.Practice = false;
            state.Settings.SafetyCar = true;
            CareerEngine.Advance(state, 60);
        });

        Click(cut, "Simulate qualifying");
        cut.WaitForElement(".wec-confirm .wec-modal__btn--primary").Click();
        cut.WaitForAssertion(() => Assert.Contains("only 20 pit boxes", cut.Find(".wec-sc-warning__message").TextContent));
        cut.Find(".wec-sc-warning__no").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-sc-warning__no")));
        Assert.Empty(cut.FindAll(".wec-confirm"));
        Assert.Contains(cut.FindAll("button"), b => b.TextContent.Contains("Simulate qualifying"));

        Click(cut, "Simulate qualifying");
        cut.WaitForElement(".wec-confirm .wec-modal__btn--primary").Click();
        cut.WaitForElement(".wec-sc-warning__yes").Click();
        cut.WaitForAssertion(() => Assert.Contains("Test Player", cut.Find(".wec-modal").TextContent), TimeSpan.FromSeconds(10));

        // One of the 20 pits is kept for the safety car.
        var service = Services.GetRequiredService<ICareerService>();
        var saved = await service.GetAsync((await service.GetAllAsync()).Single().Id);
        Assert.Equal(19, saved!.NextEvent!.QualifyingResults.Count);
    }

    [Fact]
    public void SimulatedRace_OnATrackWithTooFewPits_AsksBothQuestions()
    {
        TrackService.PitCount = 20;
        var cut = RenderCareer(state =>
        {
            state.Settings.Practice = state.Settings.Qualifying = false;
            CareerEngine.Advance(state, 60);
        });

        Click(cut, "Simulate race");
        cut.WaitForElement(".wec-confirm .wec-modal__btn--primary").Click();
        cut.WaitForElement(".wec-sc-warning__yes").Click();

        cut.WaitForAssertion(() => Assert.Contains("Test Player", cut.Find(".wec-modal").TextContent), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void SimulatedRace_ShowsItsResult_AndMovesToTheNextOne()
    {
        TrackService.PitCount = 60;
        var cut = RenderCareer(state =>
        {
            state.Settings.Practice = state.Settings.Qualifying = false;
            CareerEngine.Advance(state, 60);
        });

        Click(cut, "Simulate race");
        cut.WaitForElement(".wec-confirm .wec-modal__btn--primary").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Test Player", cut.Find(".wec-modal").TextContent);
            Assert.DoesNotContain("Daytona", cut.Find(".wec-career-next").TextContent);
        }, TimeSpan.FromSeconds(10));
        Assert.Empty(launcher.Launches);
    }

    [Fact]
    public void RaceResult_MarksADisqualifiedCar_AndShowsTheSecondsOfAPenalty()
    {
        CareerResultRow Row(string driver, int place, int seconds, bool disqualified = false) => new()
        {
            Driver = driver, Team = driver, Class = CareerClass.Gt3, ClassPosition = place, Laps = 20,
            PenaltySeconds = seconds, Disqualified = disqualified
        };

        var cut = RenderComponent<multi_class_race_dashboard.Components.Features.Career.CareerResultModal>(p => p
            .Add(m => m.TeamClass, CareerClass.Gt3)
            .Add(m => m.Event, new CareerEvent
            {
                Name = "Test Race",
                Results = [Row("Clean", 1, 0), Row("Late", 2, 30), Row("Out", 3, 120, disqualified: true)]
            }));
        var rows = cut.FindAll(".wec-table tbody tr");

        Assert.Empty(rows[0].QuerySelectorAll(".wec-penalty"));
        Assert.Equal("2", rows[1].QuerySelector("td")!.TextContent.Trim());
        Assert.Equal("+30 s", rows[1].QuerySelector(".wec-penalty")!.TextContent);
        Assert.Equal("DSQ", rows[2].QuerySelector("td")!.TextContent.Trim());
        Assert.DoesNotContain("+120", rows[2].TextContent);
    }

    [Fact]
    public void TeamTab_ShowsTheCrews_AndSavesANewLook()
    {
        var cut = RenderCareer();
        Click(cut, "Team", ".wec-career-tabs");
        cut.WaitForElement(".wec-crew");

        Click(cut, "Edit look");
        cut.WaitForElement(".wec-look");
        Click(cut, "Asian");
        Click(cut, "Long");
        Click(cut, "Save", ".wec-modal");

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-look")));
        Assert.Equal(("asian", "long01"), (Saved().Look!.Face, Saved().Look!.Hair));
    }

    [Fact]
    public void Setup_LeavesTheOwnCarToTheTeamTab_AndListsTheOtherTeams()
    {
        var cut = RenderCareer();
        Click(cut, "Setup", ".wec-career-tabs");
        Assert.DoesNotContain("career-team-model", cut.Markup);

        Click(cut, "Other teams");
        cut.WaitForElement(".wec-rival");
        Assert.Equal(CareerEngine.Rivals(Saved()).Count, cut.FindAll(".wec-rival").Count);

        cut.InvokeAsync(() => cut.Find(".wec-rival").Click()).GetAwaiter().GetResult();
        cut.WaitForElement(".wec-carpick");
    }

    [Fact]
    public void AutoRepair_IsSwitchedOnForTheOpenPart_AfterShowingThePrice()
    {
        var cut = RenderCareer(state => state.Garage[0].Wear[CarPart.Engine] = 80);
        Click(cut, "Garage", ".wec-career-tabs");
        Assert.Equal("false", cut.WaitForElement(".wec-gx-auto").GetAttribute("aria-checked"));

        cut.InvokeAsync(() => cut.Find(".wec-gx-auto").Click()).GetAwaiter().GetResult();
        cut.WaitForElement(".wec-confirm .wec-modal__btn--primary").Click();

        cut.WaitForAssertion(() => Assert.Equal("true", cut.Find(".wec-gx-auto").GetAttribute("aria-checked")));
        Assert.Equal(CareerRules.RepairedWear, Saved().Garage[0].Wear[CarPart.Engine]);
        Assert.Equal([CarPart.Engine], Saved().AutoRepairs);
    }

    [Fact]
    public void SeasonEnd_ExtendsEveryoneWithOneButton_AndOnlyOffersNewDriversForEmptySeats()
    {
        var cut = RenderCareer(state =>
        {
            while (!state.SeasonOver)
            {
                CareerEngine.Withdraw(state, state.NextEvent!, new Random(1));
            }

            state.Money = 5_000_000;
            state.Reputation = 100;
        });
        Assert.Equal(5, CareerEngine.Renewable(Saved()).Count);
        Assert.Empty(cut.FindAll(".wec-renew .bi-person-plus"));

        cut.InvokeAsync(() => cut.Find(".wec-renew .wec-cta").Click()).GetAwaiter().GetResult();
        cut.WaitForElement(".wec-confirm .wec-modal__btn--primary").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-renew .wec-cta")));
        Assert.All(Saved().Teammates, t => Assert.True(t.Extended));
    }

    [Fact]
    public void PracticeDay_CanBeSkipped()
    {
        var cut = RenderCareer(state => CareerEngine.Advance(state, 60));
        Assert.Equal(SessionType.Practice, Saved().NextSession!.Type);

        Click(cut, "Skip", ".wec-career-next");

        cut.WaitForAssertion(() => Assert.Equal(SessionType.Qualifying, Saved().NextSession!.Type));
        Assert.Empty(launcher.Launches);
    }

    private CareerState Saved()
    {
        using var scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ICareerService>().GetAllAsync().GetAwaiter().GetResult()[0];
    }

    [Fact]
    public void Setup_StopsAtTheFirstMissingField()
    {
        var cut = RenderSetup();

        Click(cut, "Race rules");

        Assert.Contains("Enter a team name.", cut.Markup);
        cut.Find("#career-team").Input("Test Team");
        Assert.DoesNotContain("Enter a team name.", cut.Markup);
    }

    [Fact]
    public void Setup_AsksWhoToRaceAgainst_AndOwnTeamsNeedAClass()
    {
        DriverService.Drivers.Add(FakeDriverService.Driver("Alonso"));

        var cut = RenderComponent<CareerPage>();

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".wec-starter__card").Count));
        Assert.True(cut.FindAll(".wec-starter__card")[1].HasAttribute("disabled"));
    }

    private IRenderedComponent<multi_class_race_dashboard.Components.Features.Career.CareerLogoEditor> RenderLogoEditor(CareerLogo logo)
        => RenderComponent<multi_class_race_dashboard.Components.Features.Career.CareerLogoEditor>(p => p
            .Add(x => x.Logo, logo).Add(x => x.TeamName, "Test Team").Add(x => x.OnChange, l => chosenLogo = l));

    private CareerLogo? chosenLogo;

    [Fact]
    public void DesignedLogo_TakesTheChosenShapeSymbolAndColors()
    {
        var logo = new CareerLogo();

        foreach (var label in new[] { "Shape 3", "Symbol 4", "Colors 2" })
        {
            RenderLogoEditor(logo).Find($"[aria-label='{label}']").Click();
            logo = chosenLogo ?? logo;
        }

        Assert.Equal((LogoShape.Hexagon, LogoSymbol.Crown, CareerLogo.Palettes[1].Base), (logo.Shape, logo.Symbol, logo.Base));
    }

    [Fact]
    public void UploadedLogo_ReplacesTheDesign_AndANonImageIsRefused()
    {
        var cut = RenderLogoEditor(new CareerLogo());
        cut.FindAll("button").First(b => b.TextContent.Contains("Upload")).Click();
        var input = cut.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>();

        input.UploadFiles(InputFileContent.CreateFromText("no", "notes.txt", contentType: "text/plain"));
        Assert.Null(chosenLogo);

        input.UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "logo.png", contentType: "image/png"));
        cut.WaitForAssertion(() => Assert.Contains("/uploads/team-logos/", System.Text.Json.JsonSerializer.Serialize(chosenLogo)));
    }

    [Theory]
    [InlineData("Saigon Racing", null, "SR")]
    [InlineData("Đội", null, "ĐỘ")]
    [InlineData("", null, "GT")]
    [InlineData("Saigon Racing", "abcd", "ABC")]
    public void Initials_ComeFromTheTeamName_UnlessTyped(string team, string? typed, string expected)
        => Assert.Equal(expected, new CareerLogo { Initials = typed }.InitialsFor(team));

    [Fact]
    public void Color_AcceptsOnlyHex()
    {
        Assert.Equal("#A1b2c3", CareerLogo.ColorOr("#A1b2c3", "#000000"));
        Assert.Equal("#000000", CareerLogo.ColorOr("red;background:url(x)", "#000000"));
    }
}
