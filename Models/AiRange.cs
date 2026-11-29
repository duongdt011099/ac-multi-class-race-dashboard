using System.Globalization;

namespace MulticlassRace.Models;

/// <summary>
/// An AI strength (AI_LEVEL) or aggression (AI_AGGRESSION) range, as Content Manager offers it: each
/// launch gives the car a random whole value between <see cref="Min"/> and <see cref="Max"/> (both included).
/// A fixed value is a range with Min equal to Max. Stored as two columns: the min, and the max or null
/// when it equals the min.
/// </summary>
public readonly record struct AiRange
{
    public const int Lowest = 0;

    public const int Highest = 100;

    public AiRange(int min, int max)
    {
        min = Math.Clamp(min, Lowest, Highest);
        max = Math.Clamp(max, Lowest, Highest);
        (Min, Max) = min <= max ? (min, max) : (max, min);
    }

    public int Min { get; }

    public int Max { get; }

    public bool IsFixed => Min == Max;

    /// <summary>The max column value: null when the range is a single value.</summary>
    public int? StoredMax => IsFixed ? null : Max;

    /// <summary>The range from the stored min and max columns; null when no min is stored.</summary>
    public static AiRange? From(int? min, int? max) => min is { } low ? new AiRange(low, max ?? low) : null;

    public static AiRange Fixed(int value) => new(value, value);

    /// <summary>The middle of the range: the value a slider's centre handle shows.</summary>
    public double Mid => (Min + Max) / 2.0;

    /// <summary>Half the width of the range: the "±" a slider shows.</summary>
    public double Spread => (Max - Min) / 2.0;

    /// <summary>
    /// Moves the "minus" handle to <paramref name="position"/>. The range stays centred on its middle,
    /// so the "plus" end mirrors it; within 1 of the middle it becomes a single value.
    /// </summary>
    public AiRange DragMinus(double position)
    {
        if (Mid - position < 1)
        {
            return Fixed(RoundMid());
        }

        var min = (int)Math.Round(position, MidpointRounding.AwayFromZero);
        return new AiRange(min, Min + Max - min);
    }

    /// <summary>Moves the "plus" handle; the "minus" end mirrors it (see <see cref="DragMinus"/>).</summary>
    public AiRange DragPlus(double position)
    {
        if (position - Mid < 1)
        {
            return Fixed(RoundMid());
        }

        var max = (int)Math.Round(position, MidpointRounding.AwayFromZero);
        return new AiRange(Min + Max - max, max);
    }

    /// <summary>Moves the centre handle: the whole range shifts, kept inside <paramref name="lower"/>-<paramref name="upper"/>.</summary>
    public AiRange DragMid(double position, int lower = Lowest, int upper = Highest)
    {
        var shift = (int)Math.Round(position - Mid, MidpointRounding.AwayFromZero);
        var least = lower - Min;
        var most = upper - Max;

        if (least <= most)
        {
            shift = Math.Clamp(shift, least, most);
        }

        return new AiRange(Min + shift, Max + shift);
    }

    private int RoundMid() => (int)Math.Round(Mid, MidpointRounding.AwayFromZero);

    /// <summary>A random whole value inside the range, both ends included.</summary>
    public int Pick(Random random) => IsFixed ? Min : random.Next(Min, Max + 1);

    /// <summary>"90" for a fixed value, "85-95" for a range.</summary>
    public override string ToString() => IsFixed
        ? Min.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{Min}-{Max}");

    /// <summary>Reads "90" or "85-95" (also "85..95", "85–95"); null when it is neither.</summary>
    public static AiRange? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.TrimStart().StartsWith('-'))
        {
            return null;
        }

        var parts = text.Replace("..", "-").Replace('–', '-').Split('-', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 1 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var single))
        {
            return single < 0 ? null : Fixed(single);
        }

        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var low)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var high))
        {
            return new AiRange(low, high);
        }

        return null;
    }
}
