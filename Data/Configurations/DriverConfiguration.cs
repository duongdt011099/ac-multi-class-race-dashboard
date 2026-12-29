using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MulticlassRace.Models;

namespace MulticlassRace.Data.Configurations;

public sealed class DriverConfiguration : IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Driver> builder)
    {
        builder.HasOne<Championship>()
            .WithMany()
            .HasForeignKey(d => d.ChampionshipId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
