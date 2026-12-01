using System.Text.Json;
using System.Text.Json.Serialization;

namespace MulticlassRace.Services.Online;

/// <summary>
/// A result file Assetto Corsa's race server writes into its "results" folder when a session ends
/// (yyyy_M_d_H_m_QUALIFY.json, ..._RACE.json). Only the parts the dashboard reads are mapped.
/// </summary>
public sealed class AcServerResultFile
{
    /// <summary>PRACTICE, QUALIFY or RACE.</summary>
    public string? Type { get; set; }

    public string? TrackName { get; set; }

    public string? TrackConfig { get; set; }

    public List<AcServerResultCar> Cars { get; set; } = new();

    public List<AcServerResultLine> Result { get; set; } = new();

    public List<AcServerResultLap> Laps { get; set; } = new();

    [JsonIgnore]
    public bool IsRace => string.Equals(Type, "RACE", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsQualifying => string.Equals(Type, "QUALIFY", StringComparison.OrdinalIgnoreCase);
}

public sealed class AcServerResultCar
{
    /// <summary>The car's place in the entry list.</summary>
    public int CarId { get; set; }

    public AcServerResultDriver? Driver { get; set; }

    public string? Model { get; set; }

    public string? Skin { get; set; }
}

public sealed class AcServerResultDriver
{
    public string? Name { get; set; }

    public string? Guid { get; set; }
}

public sealed class AcServerResultLine
{
    public string? DriverName { get; set; }

    public string? DriverGuid { get; set; }

    public int CarId { get; set; }

    public string? CarModel { get; set; }

    /// <summary>Best lap in milliseconds; the server writes 999999999 when there is none.</summary>
    public long BestLap { get; set; }

    /// <summary>Time of all laps driven, in milliseconds.</summary>
    public long TotalTime { get; set; }
}

public sealed class AcServerResultLap
{
    public string? DriverGuid { get; set; }

    public int CarId { get; set; }

    public long LapTime { get; set; }
}

/// <summary>A car of the race as the host put it on the entry list (its index there is the server's CarId).</summary>
public sealed record OnlineGridCar(string Name, string? SteamId, string Car, string? Skin, string ClassName, string ClassColor, string? CarName = null);

public static class AcServerResults
{
    /// <summary>Anything this long or longer is the server's "no lap".</summary>
    private const long NoLap = 999_999_000;

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Reads a result file; null when it is not one (or is still half written).</summary>
    public static AcServerResultFile? TryRead(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<AcServerResultFile>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The race in finishing order: most laps first, then the shortest race time; within each class by that same
    /// order. Where each car qualified comes from <paramref name="qualifying"/>, when the race had one. Null when
    /// nobody completed a lap, so there is nothing worth keeping.
    /// </summary>
    public static LobbyRaceResult? Build(
        AcServerResultFile race,
        AcServerResultFile? qualifying,
        IReadOnlyList<OnlineGridCar> grid,
        string? trackName,
        string? layoutName,
        DateTime finishedUtc)
    {
        var lapsByCar = race.Laps
            .Where(l => l.LapTime > 0)
            .GroupBy(l => l.CarId)
            .ToDictionary(g => g.Key, g => g.Count());

        var qualifyingByCar = QualifyingOrder(qualifying);
        var seen = new HashSet<int>();
        var cars = new List<(LobbyResultRow Row, int Index)>();

        foreach (var (line, index) in race.Result.Select((l, i) => (l, i)))
        {
            if (!seen.Add(line.CarId))
            {
                continue;
            }

            var laps = lapsByCar.GetValueOrDefault(line.CarId);
            var gridCar = line.CarId >= 0 && line.CarId < grid.Count ? grid[line.CarId] : null;
            var name = gridCar?.Name ?? line.DriverName?.Trim();

            // An entry nobody drove: the server lists every slot.
            if (string.IsNullOrWhiteSpace(line.DriverName) && laps == 0)
            {
                continue;
            }

            qualifyingByCar.TryGetValue(line.CarId, out var qualified);

            cars.Add((new LobbyResultRow(
                0,
                0,
                string.IsNullOrWhiteSpace(name) ? $"Car {line.CarId + 1}" : name,
                gridCar?.SteamId ?? Blank(line.DriverGuid),
                gridCar?.Car ?? line.CarModel ?? string.Empty,
                gridCar?.Skin,
                gridCar?.ClassName ?? string.Empty,
                gridCar?.ClassColor ?? MulticlassRace.ViewModels.RaceFormat.UnknownClassColor,
                laps,
                Lap(line.BestLap),
                laps > 0 ? Math.Max(0, line.TotalTime) : 0,
                qualified.Position > 0 ? qualified.Position : null,
                qualified.TimeMs > 0 ? qualified.TimeMs : null,
                gridCar?.CarName), index));
        }

        if (cars.All(c => c.Row.Laps == 0))
        {
            return null;
        }

        var ordered = cars
            .OrderByDescending(c => c.Row.Laps)
            .ThenBy(c => c.Row.TotalTimeMs > 0 ? c.Row.TotalTimeMs : long.MaxValue)
            .ThenBy(c => c.Index)
            .Select(c => c.Row)
            .ToList();

        var inClass = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<LobbyResultRow>(ordered.Count);

        for (var i = 0; i < ordered.Count; i++)
        {
            var row = ordered[i];
            inClass[row.ClassName] = inClass.GetValueOrDefault(row.ClassName) + 1;
            rows.Add(row with { Position = i + 1, ClassPosition = inClass[row.ClassName] });
        }

        return new LobbyRaceResult(Guid.NewGuid().ToString("N"), finishedUtc, trackName, layoutName, rows);
    }

    /// <summary>Each car that set a qualifying time: its overall position and best lap.</summary>
    private static Dictionary<int, (int Position, int TimeMs)> QualifyingOrder(AcServerResultFile? qualifying)
    {
        var result = new Dictionary<int, (int, int)>();

        if (qualifying is null)
        {
            return result;
        }

        var timed = qualifying.Result
            .Where(l => Lap(l.BestLap) > 0)
            .GroupBy(l => l.CarId)
            .Select(g => (CarId: g.Key, TimeMs: g.Min(l => Lap(l.BestLap))))
            .OrderBy(x => x.TimeMs)
            .ToList();

        for (var i = 0; i < timed.Count; i++)
        {
            result[timed[i].CarId] = (i + 1, timed[i].TimeMs);
        }

        return result;
    }

    private static int Lap(long ms) => ms is > 0 and < NoLap ? (int)ms : 0;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
