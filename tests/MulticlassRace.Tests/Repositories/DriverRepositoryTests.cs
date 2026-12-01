using Microsoft.Extensions.Logging.Abstractions;
using MulticlassRace.Models;
using MulticlassRace.Repositories;
using MulticlassRace.Tests.Support;

namespace MulticlassRace.Tests.Repositories;

public class DriverRepositoryTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task SeedAsync(params string[] names)
    {
        await using var context = _db.CreateContext();
        foreach (var name in names)
        {
            context.Driver.Add(new Driver { DriverId = Guid.NewGuid(), DriverName = name, CarDisplayName = "", Car = "c", Skin = "s" });
        }

        await context.SaveChangesAsync();
    }

    private async Task<List<string>> SearchAsync(string? term)
    {
        await using var context = _db.CreateContext();
        var repo = new DriverRepository(context, NullLogger<DriverRepository>.Instance);
        return (await repo.SearchUnassignedDriversAsync(term)).Select(d => d.DriverName).ToList();
    }

    [Theory]
    [InlineData("Giovi")]
    [InlineData("giovi")]
    [InlineData("ANTONIO")]
    [InlineData("  antonio gio ")]
    public async Task Search_MatchesNamePart_IgnoringCase(string term)
    {
        await SeedAsync("Antonio Giovinazzi", "Kevin Estre");

        Assert.Equal(new[] { "Antonio Giovinazzi" }, await SearchAsync(term));
    }

    [Fact]
    public async Task Search_TreatsLikeWildcardsAsText()
    {
        await SeedAsync("Driver_1", "DriverX1", "100% Pace");

        Assert.Equal(new[] { "Driver_1" }, await SearchAsync("r_1"));
        Assert.Equal(new[] { "100% Pace" }, await SearchAsync("0%"));
    }
}
