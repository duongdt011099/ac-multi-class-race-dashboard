using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MulticlassRace.Data;

#nullable disable

namespace multi_class_race_dashboard.Migrations
{
    /// <summary>
    /// AI strength and aggression become ranges: the existing columns hold the low end and the new
    /// *Max columns the high end, null for a single value, so every existing driver keeps its value.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261129000000_AddDriverAiRanges")]
    public partial class AddDriverAiRanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DriverAgressionMax",
                table: "Driver",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DriverStrengthMax",
                table: "Driver",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DriverAgressionMax",
                table: "Driver");

            migrationBuilder.DropColumn(
                name: "DriverStrengthMax",
                table: "Driver");
        }
    }
}
