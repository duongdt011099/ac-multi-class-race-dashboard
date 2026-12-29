namespace MulticlassRace.Services.Races.ImportModels;

internal sealed class CmSessionFile
{
    public string Track { get; set; } = string.Empty;

    public int Number_Of_Sessions { get; set; }

    public CmPlayer[] Players { get; set; } = Array.Empty<CmPlayer>();

    public CmSession[] Sessions { get; set; } = Array.Empty<CmSession>();

    /// <summary>The player's incidents; written by the dashboard's in-game app only.</summary>
    public CmIncidents? Incidents { get; set; }
}

internal sealed class CmIncidents
{
    public int Contacts { get; set; }

    public int Walls { get; set; }

    public int Cuts { get; set; }
}
