namespace MulticlassRace.Services.Races;

/// <summary>
/// More cars are entered than the track has pit boxes, or they leave none for the safety car, and Assetto Corsa
/// loads no more cars than that. The session can still start with a smaller grid once the user agrees.
/// </summary>
public sealed class PitCapacityException : InvalidOperationException
{
    public PitCapacityException(int carCount, int pitCount, int startCount)
        : base(carCount > pitCount
            ? AppText.Get("err.pitBoxes", carCount, pitCount, carCount - startCount)
            : AppText.Get("err.safetyCarPits", carCount, pitCount))
    {
        CarCount = carCount;
        PitCount = pitCount;
        StartCount = startCount;
    }

    public int CarCount { get; }

    public int PitCount { get; }

    /// <summary>The cars that start when the grid is cut.</summary>
    public int StartCount { get; }
}

/// <summary>Cuts a grid to the pit boxes of a track.</summary>
public static class PitCapacity
{
    /// <summary>A track that reports no pit count is not checked.</summary>
    public static bool IsExceeded(int carCount, int? pitCount) => pitCount is > 0 && carCount > pitCount.Value;

    /// <summary>The cars that can start. One pit box is kept for the safety car, so it does not have to be asked about too.</summary>
    public static int StartCount(int pitCount, bool hasSafetyCar) => Math.Max(1, pitCount - (hasSafetyCar ? 1 : 0));

    /// <summary>
    /// The cars that keep their place, in the order given. Every class gives up cars in proportion to its size,
    /// from the end of <paramref name="bestFirst"/>; a class keeps at least one car while there is room, and the
    /// player always races.
    /// </summary>
    public static IReadOnlyList<T> Cut<T>(
        IReadOnlyList<T> bestFirst, int capacity, Func<T, string> classOf, Func<T, bool> isPlayer)
    {
        var classes = bestFirst
            .GroupBy(classOf)
            .Select(g => (Total: g.Count(), Kept: g.ToList()))
            .ToList();
        var count = bestFirst.Count;

        while (count > capacity)
        {
            var from = classes
                .Where(c => c.Kept.Any(car => !isPlayer(car)))
                .OrderByDescending(c => (c.Kept.Count - 1.0) / c.Total)
                .ThenByDescending(c => c.Total)
                .Select(c => c.Kept)
                .FirstOrDefault();

            if (from is null)
            {
                break;
            }

            from.RemoveAt(from.FindLastIndex(car => !isPlayer(car)));
            count--;
        }

        var kept = classes.SelectMany(c => c.Kept).ToHashSet();
        return bestFirst.Where(kept.Contains).ToList();
    }
}
