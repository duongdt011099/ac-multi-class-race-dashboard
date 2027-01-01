using MulticlassRace.Models;
using MulticlassRace.Services.Career;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services;

/// <summary>Practice, qualifying and the race are on days of their own.</summary>
public class CareerWeekendTests
{
    private static CareerState NewCareer() => CareerEngine.Create(
        new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" }, new Random(1));

    /// <summary>A career on the day of its first session.</summary>
    private static CareerState OnTheFirstDay(Action<CareerSettings>? settings = null)
    {
        var state = NewCareer();
        settings?.Invoke(state.Settings);

        while (!state.IsRaceWeek)
        {
            CareerEngine.Advance(state, 7);
        }

        return state;
    }

    [Fact]
    public void Sessions_FollowEachOther_OnTheirOwnDays()
    {
        Assert.All(NewCareer().Events, e =>
        {
            Assert.True(e.QualifyingDate < e.Date);
            Assert.True(e.PracticeDate is null || e.PracticeDate < e.QualifyingDate);
        });
    }

    [Fact]
    public void AWeekend_GoesFromPracticeToTheRace_StoppingAtEverySession()
    {
        var state = OnTheFirstDay();
        var ev = state.NextEvent!;
        Assert.Equal((SessionType.Practice, ev.PracticeDate), (state.NextSession!.Type, state.Today));

        CareerEngine.SkipPractice(state, ev);
        Assert.Empty(ev.PracticeResults);
        CareerEngine.Advance(state, 7);
        Assert.Equal((SessionType.Qualifying, ev.QualifyingDate), (state.NextSession!.Type, state.Today));

        CareerEngine.RunQualifying(state, ev, new Random(1));
        Assert.Equal(ev.QualifyingResults.Select(r => r.Driver), ev.Qualifying);
        Assert.Equal(ev.QualifyingResults.OrderBy(r => r.BestLapMs).Select(r => r.Driver), ev.Qualifying);
        Assert.Contains(ev.QualifyingResults, r => r.IsPlayer);

        CareerEngine.Advance(state, 7);
        Assert.Equal((SessionType.Race, ev.Date), (state.NextSession!.Type, state.Today));
    }

    [Fact]
    public void ASession_CannotBeRunOnAnotherDay()
    {
        var state = NewCareer();
        Assert.Throws<InvalidOperationException>(() => CareerEngine.SkipPractice(state, state.NextEvent!));

        state = OnTheFirstDay();
        Assert.Throws<InvalidOperationException>(() => CareerEngine.RunQualifying(state, state.NextEvent!, new Random(1)));
        Assert.Throws<InvalidOperationException>(() => CareerEngine.SkipPractice(state, state.Events[1]));
    }

    [Fact]
    public void SessionsThatAreSwitchedOff_AreLeftOut()
    {
        var state = OnTheFirstDay(s => s.Practice = s.Qualifying = false);

        Assert.Equal((SessionType.Race, state.NextEvent!.Date), (state.NextSession!.Type, state.Today));
        Assert.Equal(SessionType.Race, Assert.Single(state.Weekend(state.NextEvent)).Type);
    }

    [Fact]
    public void SittingOut_LetsTheRivalsQualifyAndRace()
    {
        var state = OnTheFirstDay();
        var ev = state.NextEvent!;

        CareerEngine.Withdraw(state, ev, new Random(1));

        Assert.NotEmpty(ev.QualifyingResults);
        Assert.DoesNotContain(ev.QualifyingResults.Concat(ev.Results), r => r.IsTeam);
    }

    [Theory]
    [InlineData(360, 5, null)]
    [InlineData(1440, 5, 33)]
    [InlineData(360, 10, 30)]
    [InlineData(100, 25, null)]
    [InlineData(120, 25, null)]
    [InlineData(240, 25, 30)]
    [InlineData(1440, 10, 68)]
    [InlineData(360, 50, 84)]
    [InlineData(360, 100, 168)]
    [InlineData(1440, 50, 240)]
    [InlineData(1440, 100, 240)]
    public void DrivingTime_GrowsWithTheLengthThatIsDriven_FromHalfAnHourToFourHours(int realMinutes, int percent, int? expected)
        => Assert.Equal(expected, CareerRules.MaxStintMinutes(CareerRules.RaceMinutes(realMinutes, percent)));
}
