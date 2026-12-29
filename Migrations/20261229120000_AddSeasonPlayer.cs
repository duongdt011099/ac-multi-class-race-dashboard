using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MulticlassRace.Data;

#nullable disable

namespace multi_class_race_dashboard.Migrations
{
    /// <summary>
    /// The player's driver and car now belong to a season instead of being one marked driver of the driver list.
    /// The driver that was marked until now becomes the player of every existing season, so results stay linked.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261229120000_AddSeasonPlayer")]
    public partial class AddSeasonPlayer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Plain SQL: EF would rebuild the whole table to add the foreign key.
            migrationBuilder.Sql(
                "ALTER TABLE \"Seasons\" ADD COLUMN \"PlayerDriverId\" TEXT NULL REFERENCES \"Driver\" (\"DriverId\") ON DELETE SET NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_Seasons_PlayerDriverId",
                table: "Seasons",
                column: "PlayerDriverId");

            // There was never more than one marked driver on purpose; any other goes back to the list.
            migrationBuilder.Sql(
                "UPDATE \"Driver\" SET \"IsHuman\" = 0 WHERE \"IsHuman\" = 1 AND \"DriverId\" <> " +
                "(SELECT \"DriverId\" FROM \"Driver\" WHERE \"IsHuman\" = 1 ORDER BY \"IsActive\" DESC, rowid LIMIT 1);");
            migrationBuilder.Sql("UPDATE \"Driver\" SET \"IsActive\" = 1 WHERE \"IsHuman\" = 1;");
            migrationBuilder.Sql(
                "UPDATE \"Seasons\" SET \"PlayerDriverId\" = (SELECT \"DriverId\" FROM \"Driver\" WHERE \"IsHuman\" = 1 LIMIT 1);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Seasons_PlayerDriverId", table: "Seasons");
            migrationBuilder.DropColumn(name: "PlayerDriverId", table: "Seasons");
        }
    }
}
