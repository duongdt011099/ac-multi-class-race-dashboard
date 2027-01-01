using MulticlassRace.Models;
using MulticlassRace.Services.Career;

namespace MulticlassRace.ViewModels;

/// <summary>What js/garage-3d.js draws; the property names are its options.</summary>
public sealed record GarageScene(string Scene, string Base, string Accent, string Team)
{
    public string? Part { get; init; }

    public string? Spec { get; init; }

    public string? Facility { get; init; }

    public int Level { get; init; }

    public double Wear { get; init; }

    public string? WearColor { get; init; }

    public bool Building { get; init; }

    public double Progress { get; init; }

    /// <summary>The part in the showroom.</summary>
    public static GarageScene OfPart(CareerState state, CarPart part)
    {
        var car = state.Garage[0];
        var wear = car.Wear.GetValueOrDefault(part);

        return Of(state, "part") with
        {
            Part = part.ToString(),
            Spec = car.EngineSpec.ToString(),
            Level = car.Levels.GetValueOrDefault(part),
            Wear = Math.Round(wear),
            WearColor = wear >= CareerRules.FailureFrom ? "#ff4438" : "#ffc02e"
        };
    }

    /// <summary>The way from the factory on the map, or the bench the part is built on.</summary>
    public static GarageScene OfOrder(CareerState state, CareerPartOrder order)
        => Of(state, order.Source == PartSource.Workshop ? "building" : "shipping") with
        {
            Part = order.Part.ToString(),
            Spec = order.Spec.ToString(),
            Level = order.Level,
            Progress = order.Stage(state.Today) == PartStage.Packing ? 0 : CareerProject.Share(order.Source == PartSource.Workshop ? order.Ordered : order.Ships, order.Arrives, state.Today)
        };

    public static GarageScene OfFacility(CareerState state, CareerFacility facility)
    {
        var project = CareerEngine.ProjectOf(state, facility);

        return Of(state, "facility") with
        {
            Facility = facility.ToString(),
            Level = CareerEngine.LevelOf(state, facility),
            Building = project is not null,
            Progress = project?.Progress(state.Today) ?? 0
        };
    }

    private static GarageScene Of(CareerState state, string scene) => new(scene, state.Logo.Base, state.Logo.Accent, state.TeamName);
}
