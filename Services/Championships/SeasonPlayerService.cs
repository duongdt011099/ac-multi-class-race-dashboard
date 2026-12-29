using MulticlassRace.Mapping;
using MulticlassRace.Models;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Championships;

/// <summary>The player's own driver and car, chosen for each season before its first race.</summary>
public interface ISeasonPlayerService
{
    /// <summary>The player of a season; null when none is chosen yet.</summary>
    Task<DriverModel?> GetAsync(Guid seasonId);

    /// <summary>The form for a season, filled with its player or else with the one of the latest season.</summary>
    Task<SeasonPlayerForm> GetFormAsync(Guid seasonId);

    Task SaveAsync(Guid seasonId, SeasonPlayerForm form);
}

public class SeasonPlayerService : ISeasonPlayerService
{
    private readonly ISeasonPlayerRepository _players;
    private readonly AssettoCorsaPathResolver _pathResolver;
    private readonly IAssettoCorsaContentService _content;

    public SeasonPlayerService(ISeasonPlayerRepository players, AssettoCorsaPathResolver pathResolver, IAssettoCorsaContentService content)
    {
        _content = content;
        _players = players;
        _pathResolver = pathResolver;
    }

    public async Task<DriverModel?> GetAsync(Guid seasonId)
    {
        var player = (await _players.GetAsync(seasonId))?.ToModel((await _pathResolver.GetAsync()).Path);

        // Drivers from before this setup may have no display name; the car then goes by its name in the game.
        if (player is not null && string.IsNullOrWhiteSpace(player.CarDisplayName))
        {
            player.CarDisplayName = await _content.GetCarDisplayNameAsync(player.Car) ?? player.Car;
        }

        if (player is not null)
        {
            player.SecondDriverName = (await _players.GetSecondDriverAsync(player.DriverId))?.DriverName;
        }

        return player;
    }

    public async Task<SeasonPlayerForm> GetFormAsync(Guid seasonId)
    {
        var own = await _players.GetAsync(seasonId);

        if ((own ?? await _players.GetLatestAsync()) is not { } player)
        {
            return new SeasonPlayerForm();
        }

        var second = await _players.GetSecondDriverAsync(player.DriverId);

        return new SeasonPlayerForm
        {
            SecondDriver = second is null ? null : new SeasonDriverForm
            {
                DriverId = own is null ? null : second.DriverId,
                DriverName = second.DriverName,
                Nationality = second.Nationality,
                Car = second.Car,
                CarDisplayName = second.CarDisplayName,
                Skin = second.Skin,
                Strength = second.StrengthRange
            },
            DriverName = player.DriverName,
            Nationality = player.Nationality,
            TeamName = player.Team?.TeamName.Trim() ?? string.Empty,
            Car = player.Car,
            CarDisplayName = player.CarDisplayName,
            Skin = player.Skin
        };
    }

    public async Task SaveAsync(Guid seasonId, SeasonPlayerForm form)
    {
        var name = form.DriverName.Trim();
        var teamName = form.TeamName.Trim();

        if (name.Length == 0 || string.IsNullOrWhiteSpace(form.Car) || teamName.Length == 0)
        {
            throw new InvalidOperationException(AppText.Get("err.playerIncomplete"));
        }

        // Results are matched by name, so two drivers with the same one would share their points.
        if (await _players.IsNameTakenAsync(seasonId, name))
        {
            throw new InvalidOperationException(AppText.Get("err.playerNameTaken", name));
        }

        if (form.SecondDriver is { } second)
        {
            var secondName = second.DriverName.Trim();

            if (secondName.Length == 0 || string.IsNullOrWhiteSpace(second.Car))
            {
                throw new InvalidOperationException(AppText.Get("err.playerIncomplete"));
            }

            if (string.Equals(secondName, name, StringComparison.OrdinalIgnoreCase) || await _players.IsNameTakenAsync(seasonId, secondName))
            {
                throw new InvalidOperationException(AppText.Get("err.playerNameTaken", secondName));
            }
        }

        await _players.SaveAsync(seasonId, ToDriver(form), form.SecondDriver is null ? null : ToDriver(form.SecondDriver), teamName, form.ClassItemId);
    }

    private static Driver ToDriver(SeasonDriverForm form) => new()
    {
        DriverId = form.DriverId ?? Guid.Empty,
        DriverName = form.DriverName.Trim(),
        Nationality = string.IsNullOrWhiteSpace(form.Nationality) ? null : form.Nationality.Trim(),
        Car = form.Car.Trim(),
        CarDisplayName = form.CarDisplayName.Trim(),
        Skin = form.Skin.Trim(),
        DriverStrength = form.Strength?.Min,
        DriverStrengthMax = form.Strength?.StoredMax
    };
}
