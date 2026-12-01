using Bunit;
using multi_class_race_dashboard.Components.Features.Online;
using MulticlassRace.Services.Online;

namespace MulticlassRace.Tests.Components;

public class LobbyRaceResultCardTests : TestContext
{
    private static readonly LobbyRaceResult Result = new("r1", DateTime.UtcNow, "Monza", "GP", new[]
    {
        new LobbyResultRow(1, 1, "Eve", null, "ks_porsche", null, "LMP2", "#e10600", 3, 99_000, 300_000, 2, 98_500, "Porsche"),
        new LobbyResultRow(2, 1, "<b>Bob</b>", null, "ks_mx5", "blue", "GT3", "#2563eb", 3, 100_500, 310_000, 1, 98_000)
    });

    [Fact]
    public void ShowsTheFinishingOrder_WithClassLapsQualifying_AndMyRow()
    {
        var cut = RenderComponent<LobbyRaceResultCard>(p => p
            .Add(c => c.Result, Result)
            .Add(c => c.Saved, true)
            .Add(c => c.IsMine, row => row.Position == 2));

        var rows = cut.FindAll("tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("Eve", rows[0].TextContent);
        Assert.Contains("LMP2 1", rows[0].TextContent);
        Assert.Contains("Porsche", rows[0].TextContent);
        Assert.Contains("1:39.000", rows[0].TextContent);
        Assert.Contains("Qualified", cut.Find("thead").TextContent);

        // Names from other PCs are text, never markup.
        Assert.Contains("<b>Bob</b>", rows[1].TextContent);
        Assert.Contains("wec-online-result__row--mine", rows[1].ClassList);
        Assert.Contains("Monza · GP", cut.Markup);
        Assert.Contains("Saved in your Quick Race history", cut.Find(".wec-online-result__saved").TextContent);
    }

    [Fact]
    public void WithoutQualifying_OrNotSaved_LeavesThoseOut()
    {
        var cut = RenderComponent<LobbyRaceResultCard>(p => p
            .Add(c => c.Result, Result with { Rows = Result.Rows.Select(r => r with { QualifyingPosition = null }).ToList() }));

        Assert.DoesNotContain("Qualified", cut.Find("thead").TextContent);
        Assert.Empty(cut.FindAll(".wec-online-result__saved"));
    }
}
