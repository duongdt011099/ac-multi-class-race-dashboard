using System.Globalization;
using MulticlassRace.Models;
using MulticlassRace.Services.Career;

namespace MulticlassRace.ViewModels;

/// <summary>How the career pages write money, dates and part names.</summary>
public static class CareerFormat
{
    public static string Symbol(CareerCurrency currency) => currency switch
    {
        CareerCurrency.Eur => "€",
        CareerCurrency.Gbp => "£",
        CareerCurrency.Chf => "CHF ",
        CareerCurrency.Aud => "A$",
        CareerCurrency.Cad => "C$",
        _ => "$"
    };

    public static string Money(long amount, CareerCurrency currency)
        => (amount < 0 ? "-" : string.Empty) + Symbol(currency) + Math.Abs(amount).ToString("N0", CultureInfo.CurrentUICulture);

    /// <summary>With a plus sign, for income and expenses.</summary>
    public static string Change(long amount, CareerCurrency currency) => (amount > 0 ? "+" : string.Empty) + Money(amount, currency);

    /// <summary>What is written on a driver's suit.</summary>
    public static string Surname(string name) => name.Contains(' ') ? name[(name.IndexOf(' ') + 1)..] : name;

    public static string Tier(double rating) => AppText.Get("career.tier." + Key(CareerRules.Tier(rating)));

    /// <summary>What is left of a part, from 100 (new) to 0 (broken). A part that still runs never shows 0.</summary>
    public static int Condition(double wear) => wear >= 100 ? 0 : Math.Clamp((int)Math.Round(100 - wear), 1, 100);

    /// <summary>Colour of a part's condition.</summary>
    public static string WearClass(double wear) => wear switch
    {
        >= 100 => "wec-wear--broken",
        >= CareerRules.FailureFrom => "wec-wear--bad",
        >= CareerRules.WornFrom => "wec-wear--worn",
        _ => "wec-wear--good"
    };

    public static string Date(DateOnly date) => date.ToString(AppText.Get("common.dateFormat"), CultureInfo.CurrentUICulture);

    public static string Part(CarPart part) => AppText.Get("career.part." + Key(part));

    public static string Facility(CareerFacility facility) => AppText.Get("career.facility." + Key(facility));

    public static string Stage(PartStage stage) => AppText.Get("career.stage." + Key(stage));

    public static string Notice(CareerNotice notice) => AppText.Get(
        "career.notice." + Key(notice.Kind),
        notice.Part is { } part ? Part(part) : notice.Facility is { } facility ? Facility(facility) : notice.Driver ?? string.Empty,
        notice.Level);

    public static string NoticeClass(CareerNoticeKind kind) => kind switch
    {
        CareerNoticeKind.PartBroken => "wec-wear--broken",
        CareerNoticeKind.PartCritical => "wec-wear--bad",
        CareerNoticeKind.PartWorn => "wec-wear--worn",
        _ => "wec-wear--good"
    };

    // ---------- Icons ----------

    public static string Icon(SessionType session) => session switch
    {
        SessionType.Practice => "bi-cone-striped",
        SessionType.Qualifying => "bi-stopwatch",
        _ => "bi-flag-fill"
    };

    public static string Icon(CarPart part) => part switch
    {
        CarPart.Engine => "bi-fan",
        CarPart.Gearbox => "bi-gear-wide-connected",
        CarPart.Brakes => "bi-disc",
        CarPart.Suspension => "bi-arrows-collapse",
        _ => "bi-cpu"
    };

    public static string Icon(CareerFacility facility) => facility switch
    {
        CareerFacility.Workshop => "bi-tools",
        CareerFacility.Logistics => "bi-boxes",
        CareerFacility.Marketing => "bi-megaphone-fill",
        _ => "bi-controller"
    };

    public static string Icon(PartStage stage) => stage switch
    {
        PartStage.Packing => "bi-box-seam-fill",
        PartStage.Shipping => "bi-globe-americas",
        _ => "bi-tools"
    };

    public static string Icon(CareerNoticeKind kind) => kind switch
    {
        CareerNoticeKind.PartFitted => "bi-check2-circle",
        CareerNoticeKind.FacilityReady => "bi-building-check",
        CareerNoticeKind.DriverImproved => "bi-graph-up-arrow",
        CareerNoticeKind.PartRepaired => "bi-wrench-adjustable",
        _ => "bi-exclamation-triangle-fill"
    };

    public static string Goal(SponsorDeal deal) => Goal(deal.Goal, deal.GoalCount);

    public static string Goal(SponsorGoal goal, int count) => AppText.Get("career.goal." + Key(goal), count);

    /// <summary>Enum value as a translation key: SponsorWeekly is sponsorWeekly.</summary>
    public static string Key<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
