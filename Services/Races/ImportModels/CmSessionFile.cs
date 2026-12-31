namespace MulticlassRace.Services.Races.ImportModels;

internal sealed class CmSessionFile
{
    public string Track { get; set; } = string.Empty;

    public int Number_Of_Sessions { get; set; }

    public CmPlayer[] Players { get; set; } = Array.Empty<CmPlayer>();

    public CmSession[] Sessions { get; set; } = Array.Empty<CmSession>();

    /// <summary>The player's incidents; written by the dashboard's in-game app only.</summary>
    public CmIncidents? Incidents { get; set; }

    /// <summary>Penalty seconds of each car, already part of the result order; written by the in-game app only.</summary>
    public int[] Penalties { get; set; } = Array.Empty<int>();

    /// <summary>Cars that reached the highest penalty; they are last in the result order.</summary>
    public bool[] Disqualified { get; set; } = Array.Empty<bool>();
}

internal sealed class CmIncidents
{
    public int Contacts { get; set; }

    public int Walls { get; set; }

    public int Cuts { get; set; }
}
