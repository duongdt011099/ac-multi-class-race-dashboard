using MulticlassRace.Tests.Support;
using System.Text.RegularExpressions;
using Bunit;
using MulticlassRace.Builders;
using MulticlassRace.Models;
using MulticlassRace.ViewModels;
using multi_class_race_dashboard.Components.Shared;

namespace MulticlassRace.Tests.ViewModels;

public class AiRangeTests
{
    [Fact]
    public void Constructor_ClampsAndOrdersTheEnds()
    {
        var range = new AiRange(120, 85);

        Assert.Equal(85, range.Min);
        Assert.Equal(100, range.Max);
        Assert.False(range.IsFixed);
        Assert.Equal(100, range.StoredMax);
    }

    [Fact]
    public void From_TreatsAMissingMaxAsASingleValue()
    {
        Assert.Null(AiRange.From(null, 95));
        Assert.Equal(AiRange.Fixed(90), AiRange.From(90, null));
        Assert.Null(AiRange.Fixed(90).StoredMax);
        Assert.Equal("90", AiRange.Fixed(90).ToString());
        Assert.Equal("85-95", new AiRange(85, 95).ToString());
    }

    [Theory]
    [InlineData("90", 90, 90)]
    [InlineData(" 85-95 ", 85, 95)]
    [InlineData("95..85", 85, 95)]
    [InlineData("85–95", 85, 95)]
    public void Parse_ReadsSingleValuesAndRanges(string text, int min, int max)
    {
        Assert.Equal(new AiRange(min, max), AiRange.Parse(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1-2-3")]
    public void Parse_RejectsAnythingElse(string? text)
    {
        Assert.Null(AiRange.Parse(text));
    }

    [Fact]
    public void Pick_StaysInsideTheRangeAndReachesBothEnds()
    {
        var range = new AiRange(88, 90);
        var random = new Random(7);
        var seen = Enumerable.Range(0, 200).Select(_ => range.Pick(random)).ToHashSet();

        Assert.Equal(new HashSet<int> { 88, 89, 90 }, seen);
    }

    [Fact]
    public void DriverFormModel_RangeFillsBothColumns()
    {
        var form = new DriverFormModel { DriverName = "A", CarDisplayName = "c", Car = "c", Skin = "s" };

        form.StrengthRange = new AiRange(85, 95);
        form.AggressionRange = AiRange.Fixed(40);

        Assert.Equal((85, 95), (form.DriverStrength, form.DriverStrengthMax));
        Assert.Equal(40, form.DriverAgression);
        Assert.Null(form.DriverAgressionMax);

        form.StrengthRange = null;

        Assert.Null(form.DriverStrength);
        Assert.Null(form.DriverStrengthMax);
    }

    [Fact]
    public void QuickRaceSettings_DefaultToFixedValuesAndKeepARange()
    {
        var settings = new QuickRaceSettingsModel();

        Assert.Equal(AiRange.Fixed(100), settings.DifficultyRange);
        Assert.Equal(AiRange.Fixed(50), settings.AggressionRange);

        settings.DifficultyRange = new AiRange(90, 98);

        Assert.Equal((90, 98), (settings.AiDifficulty, settings.AiDifficultyMax));
    }

    private static Race Race() => new()
    {
        RaceName = "R",
        Status = RaceStatus.NotStarted,
        Season = null!,
        PointSetting = null!,
        Sessions = new List<Session>(),
        EnteredTeams = new List<Team>(),
        TrackName = "spa",
        NumberOfLaps = 5
    };

    private static List<int> CarValues(string ini, string key) =>
        Regex.Matches(ini, $"^{key}=(\\d+)", RegexOptions.Multiline).Select(m => int.Parse(m.Groups[1].Value)).ToList();

    [Fact]
    public void RaceIni_RollsEachCarAValueInsideItsRange()
    {
        var human = new Driver { DriverName = "Me", CarDisplayName = "Me", Car = "car_a", Skin = "s", IsHuman = true };
        var opponents = Enumerable.Range(0, 40)
            .Select(i => new Driver
            {
                DriverName = $"Bot {i}",
                CarDisplayName = "Bot",
                Car = "car_b",
                Skin = "s",
                DriverStrength = 80,
                DriverStrengthMax = 95,
                DriverAgression = 30
            })
            .ToList();

        var ini = new RaceIniBuilder().Build(Race(), SessionType.Race, human, opponents, "3_clear", -16, random: new Random(1));

        // [RACE] AI_LEVEL=100 is the first line; the cars follow.
        var levels = CarValues(ini, "AI_LEVEL").Skip(1).ToList();
        var aggressions = CarValues(ini, "AI_AGGRESSION");

        Assert.Equal(40, levels.Count);
        Assert.All(levels, l => Assert.InRange(l, 80, 95));
        Assert.True(levels.Distinct().Count() > 1, "A range should not give every car the same level.");
        Assert.All(aggressions, a => Assert.Equal(30, a));
    }

    [Fact]
    public void RaceIni_WritesAFixedValueAsIs_AndNothingWhenNotSet()
    {
        var bot = new Driver { DriverName = "Bot", CarDisplayName = "Bot", Car = "car_b", Skin = "s", DriverStrength = 92 };

        var ini = new RaceIniBuilder().Build(Race(), SessionType.Race, null, new[] { bot }, "3_clear", -16);

        Assert.Equal(new[] { 100, 92 }, CarValues(ini, "AI_LEVEL"));
        Assert.Empty(CarValues(ini, "AI_AGGRESSION"));
    }
}

public class AiRangeDragTests
{
    [Fact]
    public void DraggingMinusOutOfASingleValue_SpreadsTheRangeEvenly()
    {
        var range = AiRange.Fixed(90).DragMinus(86.2);

        Assert.Equal(new AiRange(86, 94), range);
        Assert.Equal(90, range.Mid);
        Assert.Equal(4, range.Spread);
    }

    [Fact]
    public void DraggingPlus_MirrorsTheMinusEnd()
    {
        Assert.Equal(new AiRange(87, 93), new AiRange(88, 92).DragPlus(93));
    }

    [Theory]
    [InlineData(89.5)]
    [InlineData(90)]
    [InlineData(97)]
    public void DraggingMinusBackOntoTheMiddle_MakesItASingleValue(double position)
    {
        Assert.Equal(AiRange.Fixed(90), new AiRange(85, 95).DragMinus(position));
    }

    [Fact]
    public void DraggingPlusBackOntoTheMiddle_MakesItASingleValue()
    {
        Assert.Equal(AiRange.Fixed(90), new AiRange(85, 95).DragPlus(90.6));
    }

    [Fact]
    public void AnOddRangeKeepsItsHalfWayMiddle()
    {
        var range = new AiRange(89, 90).DragMinus(87);

        Assert.Equal(new AiRange(87, 92), range);
        Assert.Equal(89.5, range.Mid);
    }

    [Fact]
    public void DraggingTheMiddle_MovesTheWholeRangeAndStopsAtTheEnds()
    {
        var range = new AiRange(85, 95);

        Assert.Equal(new AiRange(80, 90), range.DragMid(85));
        Assert.Equal(new AiRange(90, 100), range.DragMid(99));
        Assert.Equal(new AiRange(50, 60), range.DragMid(10, lower: 50));
    }

    [Fact]
    public void ASpreadPastTheTopIsCut_AtTheEndOfTheScale()
    {
        Assert.Equal(new AiRange(94, 100), AiRange.Fixed(98).DragMinus(94));
    }
}

public class AiRangeSliderTests : LocalizedTestContext
{
    public AiRangeSliderTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void ShowsTheValueAndSpread_LikeContentManager()
    {
        var cut = RenderComponent<AiRangeSlider>(p => p.Add(c => c.Value, new AiRange(88, 94)));
        var summary = cut.Find(".ai-range__summary").TextContent;

        Assert.Contains("91", summary);
        Assert.Contains("±3", summary);
        Assert.Contains("88–94", summary);
        Assert.Equal(3, cut.FindAll("[data-handle]").Count);
        Assert.Empty(cut.FindAll("input"));
    }

    [Fact]
    public void ASingleValueShowsNoSpread()
    {
        var cut = RenderComponent<AiRangeSlider>(p => p.Add(c => c.Value, AiRange.Fixed(90)));

        Assert.Equal("90", cut.Find(".ai-range__summary").TextContent.Trim());
        Assert.Contains("ai-range__track--fixed", cut.Find(".ai-range__track").ClassList);
    }

    [Fact]
    public async Task DraggingOnlyRedraws_UntilTheHandleIsLetGo()
    {
        var changes = new List<AiRange?>();
        var cut = RenderComponent<AiRangeSlider>(p => p
            .Add(c => c.Value, AiRange.Fixed(90))
            .Add(c => c.ValueChanged, v => changes.Add(v)));

        await cut.InvokeAsync(() => cut.Instance.OnDragStart("minus"));
        await cut.InvokeAsync(() => cut.Instance.OnDrag("minus", 87));

        Assert.Empty(changes);
        Assert.Contains("±3", cut.Find(".ai-range__summary").TextContent);

        await cut.InvokeAsync(() => cut.Instance.OnDragEnd("minus", 86));

        Assert.Equal(new AiRange?[] { new AiRange(86, 94) }, changes);
    }

    [Fact]
    public void ArrowKeysMoveAFocusedHandle()
    {
        AiRange? changed = null;
        var cut = RenderComponent<AiRangeSlider>(p => p
            .Add(c => c.Value, AiRange.Fixed(90))
            .Add(c => c.ValueChanged, v => changed = v));

        cut.Find("[data-handle=plus]").KeyDown(Key.Right);
        Assert.Equal(new AiRange(89, 91), changed);

        cut.Find("[data-handle=mid]").KeyDown(Key.Left);
        Assert.Equal(AiRange.Fixed(89), changed);
    }

    [Fact]
    public void AnEmptyValueShowsItsTextAndCanBeCleared()
    {
        AiRange? changed = AiRange.Fixed(1);
        var cut = RenderComponent<AiRangeSlider>(p => p
            .Add(c => c.Value, (AiRange?)null)
            .Add(c => c.AllowEmpty, true)
            .Add(c => c.ValueChanged, v => changed = v));

        Assert.Contains("Not set", cut.Find(".ai-range__summary").TextContent);
        Assert.Empty(cut.FindAll(".ai-range__clear"));

        cut.SetParametersAndRender(p => p.Add(c => c.Value, new AiRange(80, 90)));
        cut.Find(".ai-range__clear").Click();

        Assert.Null(changed);
    }
}
