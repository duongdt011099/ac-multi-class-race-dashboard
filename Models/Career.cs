namespace MulticlassRace.Models;

/// <summary>
/// One saved career; there can be several. Stored as one JSON document, like the quick race setup: a career has its own team, real
/// drivers and calendar, and none of them belong on the Teams, Drivers or Championship pages.
/// </summary>
public class Career
{
    public Guid CareerId { get; set; }

    /// <summary>The serialized <c>CareerState</c>.</summary>
    public string StateJson { get; set; } = "{}";

    public DateTime UpdatedUtc { get; set; }
}

/// <summary>The steps of the career ladder, lowest first.</summary>
public enum CareerClass
{
    Gt3,
    Lmp2,
    Hypercar
}

/// <summary>Rank of a driver or safety rating, as in Le Mans Ultimate. Everyone starts in Bronze.</summary>
public enum RatingTier
{
    Bronze,
    Silver,
    Gold
}

/// <summary>What the career's money is written in. Only the symbol changes, not the amounts.</summary>
public enum CareerCurrency
{
    Usd,
    Eur,
    Gbp,
    Chf,
    Aud,
    Cad
}

public enum CarPart
{
    Engine,
    Gearbox,
    Brakes,
    Suspension,
    Electronics
}

/// <summary>What the team can build beside its garage.</summary>
public enum CareerFacility
{
    /// <summary>The engineers, who build better parts than a supplier sells.</summary>
    Workshop,

    /// <summary>Gets ordered parts to the garage faster.</summary>
    Logistics,

    /// <summary>Raises the team's reputation over time.</summary>
    Marketing,

    /// <summary>Makes the teammates better drivers over time.</summary>
    Training
}

public enum PartSource
{
    /// <summary>A standard part, shipped from the supplier's warehouse.</summary>
    Supplier,

    /// <summary>Built by the team's own engineers.</summary>
    Workshop
}

public enum PartStage
{
    /// <summary>Being packed in the warehouse.</summary>
    Packing,
    Shipping,

    /// <summary>On a bench in the team's workshop.</summary>
    Building
}

public enum CareerNoticeKind
{
    PartWorn,
    PartCritical,
    PartBroken,
    PartFitted,
    FacilityReady,
    DriverImproved,

    /// <summary>Repaired by the crew, without the player asking for it.</summary>
    PartRepaired
}

public enum EngineSpec
{
    /// <summary>Lasts longer, a little less power.</summary>
    Endurance,
    Standard,

    /// <summary>More power, wears faster and costs more.</summary>
    Performance
}

public enum EngineMode
{
    Save,
    Normal,
    Push
}

/// <summary>The sponsor places of a team, in the order a better driver opens them.</summary>
public enum SponsorSlot
{
    Title,
    Technical,
    Associate,
    Supplier
}

public enum SponsorGoal
{
    Wins,
    Podiums,
    TopTens
}

public enum CareerEventStatus
{
    Pending,
    Finished,

    /// <summary>The team did not take part; the race was run without it.</summary>
    Withdrawn
}

public enum LedgerKind
{
    StartingBudget,
    SponsorWeekly,
    SponsorSigning,
    SponsorBonus,
    /// <summary>No longer booked; kept so that older careers still load.</summary>
    SponsorEvent,
    Prize,
    ChampionshipBonus,
    EntryCost,
    Salary,
    SigningFee,
    Part,
    NewCar,
    Promotion,
    /// <summary>No longer booked, because the balance cannot drop below zero; kept so that older careers still load.</summary>
    Interest,
    LoanFee,
    LoanIncome,
    DriverSale,
    Facility,
    Upkeep,
    Repair,
    TeamPrize
}
