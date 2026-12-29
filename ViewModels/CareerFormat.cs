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

    public static string Tier(double rating) => AppText.Get("career.tier." + Key(CareerRules.Tier(rating)));

    /// <summary>What is left of a part, from 100 (new) to 0 (broken). A part that still runs never shows 0.</summary>
    public static int Condition(double wear) => wear >= 100 ? 0 : Math.Clamp((int)Math.Round(100 - wear), 1, 100);

    /// <summary>Colour of a part on the car drawing and its bar.</summary>
    public static string WearClass(double wear) => wear switch
    {
        >= 100 => "wec-wear--broken",
        >= CareerRules.FailureFrom => "wec-wear--bad",
        >= CareerRules.WornFrom => "wec-wear--worn",
        _ => "wec-wear--good"
    };

    public static string Date(DateOnly date) => date.ToString(AppText.Get("common.dateFormat"), CultureInfo.CurrentUICulture);

    public static string Part(CarPart part) => AppText.Get("career.part." + Key(part));

    public static string Goal(SponsorDeal deal) => Goal(deal.Goal, deal.GoalCount);

    public static string Goal(SponsorGoal goal, int count) => AppText.Get("career.goal." + Key(goal), count);

    /// <summary>Enum value as a translation key: SponsorWeekly is sponsorWeekly.</summary>
    public static string Key<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
