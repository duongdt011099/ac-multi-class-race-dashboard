namespace MulticlassRace.Services.Tour;

/// <summary>Lets the main menu ask the layout to start the guided tour.</summary>
public class GuidedTourRequest
{
    /// <summary>The script for the page that creates a career.</summary>
    public const string CareerSetup = "career-setup-tour";

    /// <summary>The script for a running career.</summary>
    public const string Career = "career-tour";

    public event Action? Requested;

    public void Request() => Requested?.Invoke();

    /// <summary>A career page opened: ask once whether to show its tour. The value is the tour script.</summary>
    public event Action<string>? CareerOffered;

    /// <summary>The user asked for a career tour.</summary>
    public event Action<string>? CareerRequested;

    /// <summary>The career page that a tour belongs to is gone.</summary>
    public event Action? CareerLeft;

    /// <summary>The tour needs this career tab on screen.</summary>
    public event Action<string>? CareerTabRequested;

    public void OfferCareer(string script) => CareerOffered?.Invoke(script);

    public void RequestCareer(string script) => CareerRequested?.Invoke(script);

    public void LeaveCareer() => CareerLeft?.Invoke();

    public void RequestCareerTab(string tab) => CareerTabRequested?.Invoke(tab);
}
