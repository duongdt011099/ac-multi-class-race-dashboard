using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Online;

public enum LobbyClassMode
{
    /// <summary>The host makes up the classes (name and colour).</summary>
    Custom,

    /// <summary>The classes are those of one of the host's class settings.</summary>
    ExistingClasses
}

/// <summary>
/// How the host has set up the lobby's classes, kept between lobbies. Like Quick Race, both the custom classes and
/// the chosen class setting are remembered, so switching between them never throws either away.
/// </summary>
public sealed class LobbyClassSetup
{
    public LobbyClassMode Mode { get; set; } = LobbyClassMode.ExistingClasses;

    public Guid? ClassSettingId { get; set; }

    public List<LobbyClass> CustomClasses { get; set; } = new();

    /// <summary>Class ids in the order the host dragged them into; classes not listed keep their own order, after these.</summary>
    public List<string> ClassOrder { get; set; } = new();

    /// <summary>A class of a class setting keeps the setting item's id, so picking the same setting again keeps drivers where they were.</summary>
    public static LobbyClass FromItem(ClassSettingItemModel item) =>
        new(item.ClassSettingItemId.ToString("N"), item.Name, LobbyState.SafeColor(item.Color));

    /// <summary>First lobby: the default class setting when there is one, otherwise one custom class.</summary>
    public static LobbyClassSetup CreateDefault(IReadOnlyList<ClassSettingModel> classSettings)
    {
        var setting = classSettings.FirstOrDefault(s => s.IsDefault) ?? classSettings.FirstOrDefault();

        return setting is null
            ? new LobbyClassSetup { Mode = LobbyClassMode.Custom, CustomClasses = { NewCustomClass(Array.Empty<LobbyClass>()) } }
            : new LobbyClassSetup { Mode = LobbyClassMode.ExistingClasses, ClassSettingId = setting.ClassSettingId };
    }

    /// <summary>The classes this setup gives the lobby right now, in the host's order.</summary>
    public IReadOnlyList<LobbyClass> Resolve(IReadOnlyList<ClassSettingModel> classSettings)
    {
        IEnumerable<LobbyClass> classes;

        if (Mode == LobbyClassMode.ExistingClasses)
        {
            var setting = classSettings.FirstOrDefault(s => s.ClassSettingId == ClassSettingId);
            classes = setting is null ? Array.Empty<LobbyClass>() : setting.Items.OrderBy(i => i.Order).Select(FromItem);
        }
        else
        {
            classes = CustomClasses;
        }

        return classes
            .Select((c, index) => (Class: c, Index: index))
            .OrderBy(x => ClassOrder.IndexOf(x.Class.ClassId) is var at and >= 0 ? at : int.MaxValue)
            .ThenBy(x => x.Index)
            .Select(x => x.Class)
            .Take(LobbyProtocol.MaxClasses)
            .ToList();
    }

    /// <summary>Moves a class to where another one is (dragging a column header onto another). True when the order changed.</summary>
    public bool MoveClass(string classId, string targetClassId, IReadOnlyList<ClassSettingModel> classSettings)
    {
        var order = Resolve(classSettings).Select(c => c.ClassId).ToList();
        var from = order.IndexOf(classId);
        var to = order.IndexOf(targetClassId);

        if (from < 0 || to < 0 || from == to)
        {
            return false;
        }

        order.RemoveAt(from);
        order.Insert(to, classId);
        ClassOrder = order;
        return true;
    }

    private static readonly string[] Palette = { "#e10600", "#2563eb", "#16a34a", "#f59e0b", "#9333ea", "#0891b2", "#db2777", "#65a30d" };

    /// <summary>"Class n" with the first unused name and colour.</summary>
    public static LobbyClass NewCustomClass(IReadOnlyList<LobbyClass> existing)
    {
        var number = existing.Count + 1;

        while (existing.Any(c => string.Equals(c.Name, $"Class {number}", StringComparison.OrdinalIgnoreCase)))
        {
            number++;
        }

        var color = Palette.FirstOrDefault(p => existing.All(c => !string.Equals(c.Color, p, StringComparison.OrdinalIgnoreCase))) ?? Palette[0];
        return new LobbyClass(Guid.NewGuid().ToString("N"), $"Class {number}", color);
    }
}

/// <summary>A driver dropped into a class: in front of (or behind) <see cref="BeforeSlotId"/>, or at the end when null.</summary>
public sealed record LobbyDriverMove(string SlotId, string ClassId, string? BeforeSlotId);

/// <summary>AI drivers the host picked for a class with the Quick Race driver picker.</summary>
public sealed record LobbyAiAdd(string ClassId, IReadOnlyList<QuickRaceEntryModel> Entries);
