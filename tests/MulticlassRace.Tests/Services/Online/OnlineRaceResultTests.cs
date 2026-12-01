using MulticlassRace.Services.Online;

namespace MulticlassRace.Tests.Services.Online;

/// <summary>Result files as Assetto Corsa's race server writes them, for the tests.</summary>
internal static class AcServerResultSamples
{
    /// <summary>
    /// Three cars on the entry list plus a slot nobody drove. Eve (car 2) wins on 3 laps; Hosty (car 0) is second on
    /// the same laps but more time; Bob (car 1) has the fastest race time but a lap less.
    /// </summary>
    public const string Race = """
        {
          "TrackName": "ks_monza", "TrackConfig": "", "Type": "RACE", "RaceLaps": 3,
          "Cars": [
            { "CarId": 0, "Driver": { "Name": "Hosty", "Guid": "76561197960265729" }, "Model": "ks_mx5", "Skin": "red" },
            { "CarId": 1, "Driver": { "Name": "Bob", "Guid": "76561197960265730" }, "Model": "ks_mx5", "Skin": "blue" },
            { "CarId": 2, "Driver": { "Name": "Eve", "Guid": "76561197960265731" }, "Model": "ks_porsche", "Skin": "white" },
            { "CarId": 3, "Driver": { "Name": "", "Guid": "" }, "Model": "ks_mx5", "Skin": "red" }
          ],
          "Result": [
            { "DriverName": "Bob", "DriverGuid": "76561197960265730", "CarId": 1, "CarModel": "ks_mx5", "BestLap": 101000, "TotalTime": 205000 },
            { "DriverName": "Hosty", "DriverGuid": "76561197960265729", "CarId": 0, "CarModel": "ks_mx5", "BestLap": 100500, "TotalTime": 310000 },
            { "DriverName": "Eve", "DriverGuid": "76561197960265731", "CarId": 2, "CarModel": "ks_porsche", "BestLap": 99000, "TotalTime": 300000 },
            { "DriverName": "", "DriverGuid": "", "CarId": 3, "CarModel": "ks_mx5", "BestLap": 999999999, "TotalTime": 0 }
          ],
          "Laps": [
            { "DriverGuid": "76561197960265729", "CarId": 0, "LapTime": 105000 },
            { "DriverGuid": "76561197960265729", "CarId": 0, "LapTime": 104500 },
            { "DriverGuid": "76561197960265729", "CarId": 0, "LapTime": 100500 },
            { "DriverGuid": "76561197960265730", "CarId": 1, "LapTime": 104000 },
            { "DriverGuid": "76561197960265730", "CarId": 1, "LapTime": 101000 },
            { "DriverGuid": "76561197960265731", "CarId": 2, "LapTime": 101000 },
            { "DriverGuid": "76561197960265731", "CarId": 2, "LapTime": 100000 },
            { "DriverGuid": "76561197960265731", "CarId": 2, "LapTime": 99000 }
          ]
        }
        """;

    /// <summary>Bob on pole, then Eve; Hosty set no time.</summary>
    public const string Qualifying = """
        {
          "TrackName": "ks_monza", "Type": "QUALIFY",
          "Result": [
            { "DriverName": "Bob", "DriverGuid": "76561197960265730", "CarId": 1, "BestLap": 98000, "TotalTime": 98000 },
            { "DriverName": "Eve", "DriverGuid": "76561197960265731", "CarId": 2, "BestLap": 98500, "TotalTime": 98500 },
            { "DriverName": "Hosty", "DriverGuid": "76561197960265729", "CarId": 0, "BestLap": 999999999, "TotalTime": 0 }
          ],
          "Laps": []
        }
        """;

    public static readonly OnlineGridCar[] Grid =
    {
        new("Hosty", "76561197960265729", "ks_mx5", "red", "GT3", "#2563eb", "Mazda MX-5"),
        new("Bob", "76561197960265730", "ks_mx5", "blue", "GT3", "#2563eb", "Mazda MX-5"),
        new("Eve", "76561197960265731", "ks_porsche", "white", "LMP2", "#e10600", "Porsche")
    };
}

public sealed class OnlineRaceResultTests
{
    [Fact]
    public void Race_IsInFinishingOrder_MostLapsThenLeastTime_RankedInEachClass()
    {
        var race = AcServerResults.TryRead(AcServerResultSamples.Race)!;

        var result = AcServerResults.Build(race, null, AcServerResultSamples.Grid, "Monza", null, DateTime.UtcNow)!;

        Assert.Equal(new[] { "Eve", "Hosty", "Bob" }, result.Rows.Select(r => r.Name));
        Assert.Equal(new[] { 1, 2, 3 }, result.Rows.Select(r => r.Position));
        Assert.Equal(new[] { 1, 1, 2 }, result.Rows.Select(r => r.ClassPosition));
        Assert.Equal(new[] { "LMP2", "GT3", "GT3" }, result.Rows.Select(r => r.ClassName));
        Assert.Equal(new[] { 3, 3, 2 }, result.Rows.Select(r => r.Laps));
        Assert.Equal(99000, result.Rows[0].BestLapMs);
        Assert.Equal(300000, result.Rows[0].TotalTimeMs);
        Assert.Equal("Porsche", result.Rows[0].CarName);
        Assert.Equal("76561197960265729", result.Rows[1].SteamId);
        Assert.All(result.Rows, r => Assert.Null(r.QualifyingPosition));
        Assert.Equal("Monza", result.TrackName);
    }

    [Fact]
    public void Race_AfterQualifying_KeepsWhereEachCarQualified()
    {
        var race = AcServerResults.TryRead(AcServerResultSamples.Race)!;
        var qualifying = AcServerResults.TryRead(AcServerResultSamples.Qualifying)!;
        Assert.True(qualifying.IsQualifying);

        var rows = AcServerResults.Build(race, qualifying, AcServerResultSamples.Grid, null, null, DateTime.UtcNow)!.Rows;

        Assert.Equal(2, rows.Single(r => r.Name == "Eve").QualifyingPosition);
        Assert.Equal(98500, rows.Single(r => r.Name == "Eve").QualifyingTimeMs);
        Assert.Equal(1, rows.Single(r => r.Name == "Bob").QualifyingPosition);
        Assert.Null(rows.Single(r => r.Name == "Hosty").QualifyingPosition);
    }

    [Fact]
    public void Race_NobodyCompletedALap_HasNothingToKeep()
    {
        var race = AcServerResults.TryRead(AcServerResultSamples.Race)!;
        race.Laps.Clear();

        Assert.Null(AcServerResults.Build(race, null, AcServerResultSamples.Grid, null, null, DateTime.UtcNow));
    }

    [Fact]
    public void ACarNotOnTheGrid_KeepsTheServersNameAndNoClass()
    {
        var race = AcServerResults.TryRead(AcServerResultSamples.Race)!;

        var rows = AcServerResults.Build(race, null, AcServerResultSamples.Grid.Take(2).ToArray(), null, null, DateTime.UtcNow)!.Rows;

        var eve = rows.Single(r => r.Name == "Eve");
        Assert.Equal(string.Empty, eve.ClassName);
        Assert.Equal("ks_porsche", eve.Car);
        Assert.Equal(1, eve.ClassPosition);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"Type\": \"RA")]
    [InlineData("not json")]
    public void AHalfWrittenFile_IsNotAResult(string json)
    {
        Assert.Null(AcServerResults.TryRead(json));
    }
}
