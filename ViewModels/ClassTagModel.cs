namespace MulticlassRace.ViewModels;

public class ClassTagModel
{
    public Guid ClassSettingItemId { get; set; }

    public Guid ClassSettingId { get; set; }

    public string ItemName { get; set; } = string.Empty;

    public string SettingName { get; set; } = string.Empty;

    public string Color { get; set; } = "#52525b";

    public int Order { get; set; }

    /// <summary>Colours the edge of a banner row after the first class; empty (the grey default) without one.</summary>
    public static string? AccentStyle(IReadOnlyList<ClassTagModel> tags) =>
        tags.Count == 0 ? null : $"--hero-accent: {tags[0].Color}";
}
