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

        public Task LaunchAsync(Guid careerId, SessionType sessionType)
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

    private IRenderedComponent<CareerPage> RenderCareer()
    {
        var cut = RenderComponent<CareerPage>();
        cut.Find("#career-driver").Input("Test Player");
        cut.Find("#career-team").Input("Test Team");
        Click(cut, "Race rules");
        Click(cut, "Start career");
        cut.WaitForElement(".wec-career-bar", TimeSpan.FromSeconds(10));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-career-week button[disabled]")), TimeSpan.FromSeconds(10));
        return cut;
    }

    /// <summary>On the renderer's own thread: a redraw between finding a button and clicking it would replace the button.</summary>
    private static void Click(IRenderedComponent<CareerPage> cut, string label)
        => cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains(label)).Click()).GetAwaiter().GetResult();

    private static string Bar(IRenderedComponent<CareerPage> cut) => cut.Find(".wec-career-bar").TextContent;

    [Fact]
    public void NewCareer_StartsInGt3_WithTheFirstRaceOfTheYear()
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

        foreach (var label in new[] { "Garage", "Drivers", "Sponsors", "Standings", "Finances", "Setup", "Calendar" })
        {
            cut.FindAll(".wec-career-tabs .wec-tab").First(t => t.TextContent.Trim() == label).Click();
            Assert.DoesNotContain("career.", cut.Markup.Replace("career.css", string.Empty));
        }
    }

    [Fact]
    public void ChangeInATab_RedrawsTheWholePage()
    {
        var cut = RenderCareer();
        var before = Bar(cut);

        Click(cut, "Sponsor event");

        cut.WaitForAssertion(() => Assert.NotEqual(before, Bar(cut)));
    }

    [Fact]
    public void SigningADriver_ListsThemAsYours()
    {
        var cut = RenderCareer();
        Click(cut, "Drivers");
        var row = cut.FindAll(".wec-career-market tbody tr").Last();
        var name = row.Children[1].TextContent;

        row.QuerySelector("button")!.Click();

        cut.WaitForAssertion(() => Assert.Contains(name, cut.Find(".wec-career-mate").TextContent));
    }

    [Fact]
    public void SimulatedRace_ShowsItsResult_AndMovesToTheNextOne()
    {
        var cut = RenderCareer();

        for (var i = 0; i < 10 && cut.FindAll(".wec-career-week").Count > 0; i++)
        {
            // Clicks are ignored while the page saves, so every week is waited for.
            var before = Bar(cut);
            Click(cut, "Workshop");
            cut.WaitForAssertion(() =>
            {
                Assert.NotEqual(before, Bar(cut));
                Assert.Empty(cut.FindAll(".wec-career-week button[disabled]"));
            }, TimeSpan.FromSeconds(10));
        }

        Click(cut, "Simulate race");

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Test Player", cut.Find(".wec-modal").TextContent);
            Assert.Contains("Sebring", cut.Find(".wec-career-next").TextContent);
        });
        Assert.Empty(launcher.Launches);
    }

    [Fact]
    public void StartWithoutATeamName_GoesBackToTheTeamStep()
    {
        var cut = RenderComponent<CareerPage>();
        cut.Find("#career-driver").Input("Test Player");
        Click(cut, "Race rules");

        Click(cut, "Start career");

        cut.WaitForElement("#career-team");
        Assert.Empty(cut.FindAll(".wec-career-bar"));
    }

    [Fact]
    public async Task DesignedLogo_IsKeptWithTheCareer()
    {
        var cut = RenderComponent<CareerPage>();
        cut.Find("#career-driver").Input("Test Player");
        cut.Find("#career-team").Input("Test Team");
        Click(cut, "Logo");
        cut.Find("[aria-label='Shape 3']").Click();
        cut.Find("[aria-label='Symbol 4']").Click();
        cut.Find("[aria-label='Colors 2']").Click();
        Click(cut, "Race rules");
        Click(cut, "Start career");
        cut.WaitForElement(".wec-career-bar svg.wec-crest");

        var logo = (await Services.GetRequiredService<ICareerService>().GetAllAsync()).Single().Logo;
        Assert.Equal((LogoShape.Hexagon, LogoSymbol.Crown, CareerLogo.Palettes[1].Base), (logo.Shape, logo.Symbol, logo.Base));
    }

    [Fact]
    public void UploadedLogo_ReplacesTheDesign_AndANonImageIsRefused()
    {
        var cut = RenderComponent<CareerPage>();
        cut.Find("#career-team").Input("Test Team");
        Click(cut, "Logo");
        Click(cut, "Upload");
        var input = cut.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>();

        input.UploadFiles(InputFileContent.CreateFromText("no", "notes.txt", contentType: "text/plain"));
        Assert.NotNull(cut.Find(".wec-setup-hero svg.wec-crest"));

        input.UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "logo.png", contentType: "image/png"));
        cut.WaitForAssertion(() => Assert.Contains("/uploads/team-logos/", cut.Find(".wec-setup-hero img.wec-crest").GetAttribute("src")));

        Click(cut, "Design");
        Assert.NotNull(cut.Find(".wec-setup-hero svg.wec-crest"));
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
