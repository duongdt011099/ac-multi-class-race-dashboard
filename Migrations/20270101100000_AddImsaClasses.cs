using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MulticlassRace.Data;
using MulticlassRace.Data.Seed;

#nullable disable

namespace multi_class_race_dashboard.Migrations
{
    /// <summary>
    /// Adds an IMSA class setting (GTP, LMP2, GTD) next to the WEC one, and puts the main menu's teams in the class that
    /// matches their WEC class. Nothing changes when the user already has a class setting called IMSA. Plain SQL
    /// instead of seed data, because seed data cannot be made to depend on that.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20270101100000_AddImsaClasses")]
    public partial class AddImsaClasses : Migration
    {
        // Ids are stored in upper case.
        private const string Imsa = "2254E881-F300-4154-A84F-600196DE7000";

        private static readonly (string Id, string Name, string Color, string WecItemId, string WecNames)[] Items =
        [
            ("2254E881-F300-4154-A84F-600196DE7081", "GTP", "#e10600", SeedIds.DefaultHypercarItemId, "'HYPERCAR'"),
            ("2254E881-F300-4154-A84F-600196DE7082", "LMP2", "#0057b8", SeedIds.DefaultLmp2ItemId, "'LMP2'"),
            ("2254E881-F300-4154-A84F-600196DE7083", "GTD", "#3fa34d", SeedIds.DefaultGt3ItemId, "'GT3', 'LMGT3'")
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "INSERT INTO \"ClassSettings\" (\"ClassSettingId\", \"ClassSettingName\", \"IsDefault\") " +
                $"SELECT '{Imsa}', 'IMSA', 0 WHERE NOT EXISTS (SELECT 1 FROM \"ClassSettings\" WHERE upper(trim(\"ClassSettingName\")) = 'IMSA');");

            for (var i = 0; i < Items.Length; i++)
            {
                var item = Items[i];

                migrationBuilder.Sql(
                    "INSERT INTO \"ClassSettingItems\" (\"ClassSettingItemId\", \"ClassSettingId\", \"Name\", \"Order\", \"Color\") " +
                    $"SELECT '{item.Id}', \"ClassSettingId\", '{item.Name}', {i + 1}, '{item.Color}' FROM \"ClassSettings\" WHERE \"ClassSettingId\" = '{Imsa}';");

                // The WEC class may have been renamed into something else, so its name has to fit as well.
                migrationBuilder.Sql(
                    "INSERT INTO \"TeamClassSettingItem\" (\"ClassSettingItemsClassSettingItemId\", \"TeamsTeamId\") " +
                    "SELECT n.\"ClassSettingItemId\", t.\"TeamId\" FROM \"TeamClassSettingItem\" x " +
                    "JOIN \"Teams\" t ON t.\"TeamId\" = x.\"TeamsTeamId\" AND t.\"ChampionshipId\" IS NULL " +
                    "JOIN \"ClassSettingItems\" w ON w.\"ClassSettingItemId\" = x.\"ClassSettingItemsClassSettingItemId\" " +
                    $"JOIN \"ClassSettingItems\" n ON n.\"ClassSettingItemId\" = '{item.Id}' " +
                    $"WHERE w.\"ClassSettingItemId\" = '{item.WecItemId.ToUpperInvariant()}' AND upper(trim(w.\"Name\")) IN ({item.WecNames});");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            var ids = string.Join(", ", System.Linq.Enumerable.Select(Items, i => $"'{i.Id}'"));

            migrationBuilder.Sql($"DELETE FROM \"TeamClassSettingItem\" WHERE \"ClassSettingItemsClassSettingItemId\" IN ({ids});");
            migrationBuilder.Sql($"DELETE FROM \"ClassSettingItems\" WHERE \"ClassSettingItemId\" IN ({ids});");
            migrationBuilder.Sql($"DELETE FROM \"ClassSettings\" WHERE \"ClassSettingId\" = '{Imsa}';");
        }
    }
}
