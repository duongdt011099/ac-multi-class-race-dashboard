namespace MulticlassRace.Services.Tour;

/// <summary>The whole guided tour as read from <c>Tour/tour-steps.json</c>.</summary>
public sealed class TourDefinition
{
    public TourWelcome Welcome { get; set; } = new();

    public List<TourStep> Steps { get; set; } = new();
}

/// <summary>The first-launch question: take the tour, or never ask again.</summary>
public sealed class TourWelcome
{
    public string Title { get; set; } = "Welcome!";

    public string Message { get; set; } = "Would you like a quick tour of the dashboard?";

    public string StartLabel { get; set; } = "Yes, show me around";

    public string DeclineLabel { get; set; } = "No thanks, don't show again";
}

/// <summary>The text of <c>Tour/tour-steps.{code}.json</c>: a translation laid over the English script.</summary>
public sealed class TourTranslation
{
    public TourWelcomeText? Welcome { get; set; }

    public Dictionary<string, TourStepText> Steps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class TourWelcomeText
{
    public string? Title { get; set; }

    public string? Message { get; set; }

    public string? StartLabel { get; set; }

    public string? DeclineLabel { get; set; }
}

public sealed class TourStepText
{
    public string? Title { get; set; }

    public string? Message { get; set; }
}

public sealed class TourStep
{
    public string Id { get; set; } = string.Empty;

    public string? Title { get; set; }

    public string Message { get; set; } = string.Empty;

    /// <summary>Page to open before the step is shown; an empty string is the home page.</summary>
    public string? Route { get; set; }

    /// <summary>Career tab to open before the step is shown (career tour only).</summary>
    public string? Tab { get; set; }

    /// <summary>CSS selector of the element to highlight with a glowing ring. Without one nothing is highlighted.</summary>
    public string? Target { get; set; }

    /// <summary>When true, clicking the highlighted element moves the tour on.</summary>
    public bool PassThrough { get; set; }
}
