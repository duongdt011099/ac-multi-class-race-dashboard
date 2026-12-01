using MulticlassRace.Infrastructure;

namespace MulticlassRace.Tests.Infrastructure;

public class DashboardInstanceTests
{
    [Fact]
    public void TryClaimNext_GivesEachCopyItsOwnNumber()
    {
        // A real dashboard may already hold a number on this PC, so only the order is checked.
        using var first = DashboardInstance.TryClaimNext();
        using var second = DashboardInstance.TryClaimNext();

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.True(second!.Number > first!.Number);
    }

    [Fact]
    public void TryClaimNext_ReusesANumberOnceItsCopyHasExited()
    {
        int number;

        using (var copy = DashboardInstance.TryClaimNext())
        {
            number = copy!.Number;
        }

        using var again = DashboardInstance.TryClaimNext();

        Assert.Equal(number, again!.Number);
    }
}
