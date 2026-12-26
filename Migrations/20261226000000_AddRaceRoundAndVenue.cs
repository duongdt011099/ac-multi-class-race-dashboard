using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MulticlassRace.Data;

#nullable disable

namespace multi_class_race_dashboard.Migrations
{
    /// <summary>Races made from a calendar preset keep their round number and real circuit; both are null for other races.</summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261226000000_AddRaceRoundAndVenue")]
    public partial class AddRaceRoundAndVenue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RoundNumber",
                table: "Races",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Venue",
                table: "Races",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "RoundNumber", table: "Races");
            migrationBuilder.DropColumn(name: "Venue", table: "Races");
        }
    }
}
