using Microsoft.EntityFrameworkCore;
using MulticlassRace.Models;
using MulticlassRace.Repositories;
using MulticlassRace.Services.Settings;
using MulticlassRace.Tests.Support;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services;

public class ClassSettingServiceTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private ClassSettingService CreateService()
    {
        return new ClassSettingService(new ClassSettingRepository(_db.CreateContext()));
    }

    private async Task<ClassSettingFormModel> CreateSettingAsync()
    {
        await CreateService().CreateAsync(new ClassSettingFormModel
        {
            ClassSettingName = "GT",
            Items =
            {
                new ClassSettingItemFormModel { Name = "GT3", Color = "#ff0000" },
                new ClassSettingItemFormModel { Name = "GT4", Color = "#00ff00" }
            }
        });

        var model = (await CreateService().GetAllAsync()).Single(s => s.ClassSettingName == "GT");

        return new ClassSettingFormModel
        {
            ClassSettingId = model.ClassSettingId,
            ClassSettingName = model.ClassSettingName,
            IsDefault = model.IsDefault,
            Items = model.Items.Select(i => new ClassSettingItemFormModel
            {
                ClassSettingItemId = i.ClassSettingItemId,
                Name = i.Name,
                Order = i.Order,
                Color = i.Color
            }).ToList()
        };
    }

    [Fact]
    public async Task Update_RenamesRecolorsAddsAndRemovesItems_KeepingTeamLinks()
    {
        var form = await CreateSettingAsync();
        var gt3Id = form.Items.Single(i => i.Name == "GT3").ClassSettingItemId;
        var gt4Id = form.Items.Single(i => i.Name == "GT4").ClassSettingItemId;

        using (var context = _db.CreateContext())
        {
            var gt3 = await context.ClassSettingItems.SingleAsync(i => i.ClassSettingItemId == gt3Id);
            context.Teams.Add(new Team { TeamId = Guid.NewGuid(), TeamName = "Team A", ClassSettingItems = { gt3 } });
            await context.SaveChangesAsync();
        }

        form.ClassSettingName = "GT renamed";
        form.Items.Single(i => i.ClassSettingItemId == gt3Id).Color = "#123456";
        form.Items.RemoveAll(i => i.ClassSettingItemId == gt4Id);
        form.Items.Add(new ClassSettingItemFormModel { Name = "GTE", Color = "#0000ff" });

        await CreateService().UpdateAsync(form);

        using var verify = _db.CreateContext();
        var saved = await verify.ClassSettings
            .Include(s => s.Items).ThenInclude(i => i.Teams)
            .SingleAsync(s => s.ClassSettingId == form.ClassSettingId);

        Assert.Equal("GT renamed", saved.ClassSettingName);
        Assert.Equal(new[] { "GT3", "GTE" }, saved.Items.OrderBy(i => i.Order).Select(i => i.Name));
        var gt3Saved = saved.Items.Single(i => i.Name == "GT3");
        Assert.Equal(gt3Id, gt3Saved.ClassSettingItemId);
        Assert.Equal("#123456", gt3Saved.Color);
        Assert.Equal("Team A", Assert.Single(gt3Saved.Teams).TeamName);
        Assert.False(await verify.ClassSettingItems.AnyAsync(i => i.ClassSettingItemId == gt4Id));
    }

    [Fact]
    public async Task Update_AddingItemToExistingSetting_DoesNotThrowConcurrencyError()
    {
        var form = await CreateSettingAsync();
        form.Items.Add(new ClassSettingItemFormModel { Name = "Cup", Color = "#abcdef" });

        await CreateService().UpdateAsync(form);

        using var verify = _db.CreateContext();
        Assert.Equal(3, await verify.ClassSettingItems.CountAsync(i => i.ClassSettingId == form.ClassSettingId));
    }
}
