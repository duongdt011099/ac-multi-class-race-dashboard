using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MulticlassRace.Data;

#nullable disable

namespace multi_class_race_dashboard.Migrations
{
    /// <summary>A player can have a second driver in their team. Existing players start without one.</summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261231100000_AddSecondDriver")]
    public partial class AddSecondDriver : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.AddColumn<Guid>(name: "TeammateOfId", table: "Driver", type: "TEXT", nullable: true);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.DropColumn(name: "TeammateOfId", table: "Driver");
    }
}
