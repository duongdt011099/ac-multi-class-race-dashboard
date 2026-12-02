using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.ViewModels;

public class SeasonListTests
{
    private static SeasonModel Season(string name, int? rounds = 8, int finished = 0, bool isFinished = false, DateTime? finishedAt = null) =>
        new()
        {
            SeasonId = Guid.NewGuid(),
            SeasonName = name,
            NumberOfRounds = rounds,
            RaceCount = finished,
            FinishedRaceCount = finished,
            IsFinished = isFinished,
            FinishedAt = finishedAt
        };

    [Fact]
    public void State_FollowsRoundsAndFinishedRaces()
    {
        Assert.Equal(SeasonState.NotStarted, Season("A").State);
        Assert.Equal(SeasonState.InProgress, Season("A", finished: 2).State);
        Assert.Equal(SeasonState.RoundsNotSet, Season("A", rounds: null, finished: 3).State);
        Assert.Equal(SeasonState.Completed, Season("A", rounds: 2, finished: 2, isFinished: true).State);
    }

    [Fact]
    public void CompletedSeason_IsReadOnly()
    {
        var completed = Season("A", rounds: 2, finished: 2, isFinished: true);

        Assert.False(completed.CanDelete);
        Assert.False(completed.CanEdit);
        Assert.True(Season("B").CanDelete);
    }

    [Fact]
    public void Progress_IsShareOfRoundsFinished()
    {
        Assert.Equal(25, Season("A", rounds: 8, finished: 2).ProgressPercent);
        Assert.Equal("2 / 8", Season("A", rounds: 8, finished: 2).ProgressText);
        Assert.Equal(0, Season("A", rounds: null, finished: 2).ProgressPercent);
        Assert.Equal("—", Season("A", rounds: null).ProgressText);
        Assert.Equal(100, Season("A", rounds: 2, finished: 2, isFinished: true).ProgressPercent);
    }

    [Fact]
    public void Order_PutsOpenSeasonsFirstAndNewestCompletedNext()
    {
        var ordered = SeasonList.Order(new[]
        {
            Season("2023", rounds: 2, finished: 2, isFinished: true, finishedAt: new DateTime(2023, 12, 1)),
            Season("Legacy", rounds: null),
            Season("2025", rounds: 2, finished: 2, isFinished: true, finishedAt: new DateTime(2025, 12, 1)),
            Season("2027"),
            Season("2026", finished: 3)
        });

        Assert.Equal(new[] { "2026", "2027", "Legacy", "2025", "2023" }, ordered.Select(s => s.SeasonName));
    }

    [Fact]
    public void Summary_CountsOpenAndCompleted()
    {
        Assert.Equal("1 season · 1 open", SeasonList.Summary(new[] { Season("A") }));
        Assert.Equal("3 seasons · 1 open · 2 completed", SeasonList.Summary(new[]
        {
            Season("A"),
            Season("B", isFinished: true),
            Season("C", isFinished: true)
        }));
    }

    [Fact]
    public void EditForm_LimitsRoundsAndLocksAClassThatIsSet()
    {
        var season = Season("A", rounds: 8, finished: 3);
        season.ClassSettingId = Guid.NewGuid();
        season.ClassSettingName = "WEC";

        var form = SeasonEditFormModel.From(season);

        Assert.Equal(3, form.MinRounds);
        Assert.StartsWith("At least 3, since 3 races are already added.", form.RoundsHint);
        Assert.True(form.ClassSettingLocked);
        Assert.False(form.RoundsChanged);
        form.NumberOfRounds = 10;
        Assert.True(form.RoundsChanged);
        Assert.False(form.ClassSettingChosen);
    }

    [Fact]
    public void EditForm_LetsAnOlderSeasonPickItsClassOnce()
    {
        var form = SeasonEditFormModel.From(Season("Legacy", rounds: null));

        Assert.False(form.ClassSettingLocked);
        Assert.False(form.ClassSettingChosen);
        Assert.Equal("The season finishes when this many races are finished.", form.RoundsHint);
        form.ClassSettingId = Guid.NewGuid();
        Assert.True(form.ClassSettingChosen);
    }
}
