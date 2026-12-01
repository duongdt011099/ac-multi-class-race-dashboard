namespace MulticlassRace.Services.Races;

/// <summary>
/// The grid fits the track's pits, but the safety car would need one more. Assetto Corsa loads no more
/// cars than the track has pits and silently drops the rest, and the safety car is the last car, so it
/// would never show up. The session can still start without the safety car.
/// </summary>
public sealed class SafetyCarPitCapacityException : InvalidOperationException
{
    public SafetyCarPitCapacityException(int carCount, int pitCount)
        : base($"The safety car takes a pit slot, but the {carCount} cars already fill all {pitCount} pits of this track.")
    {
        CarCount = carCount;
        PitCount = pitCount;
    }

    public int CarCount { get; }

    public int PitCount { get; }

    /// <summary>Throws when the cars fit the pits but the cars plus the safety car do not.</summary>
    public static void ThrowIfSafetyCarDoesNotFit(int carCount, int? pitCount, bool hasSafetyCar)
    {
        if (hasSafetyCar && pitCount is > 0 && carCount <= pitCount.Value && carCount + 1 > pitCount.Value)
        {
            throw new SafetyCarPitCapacityException(carCount, pitCount.Value);
        }
    }
}
