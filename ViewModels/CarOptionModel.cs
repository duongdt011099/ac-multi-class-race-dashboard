namespace MulticlassRace.ViewModels;

/// <summary>AC car folder id for storage and lookup, plus its friendly UI name.</summary>
public sealed record CarOptionModel(string CarId, string DisplayName)
{
    /// <summary>The class and tags the car gives itself in its own info file, such as "gt3" or "#LMP2".</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}
