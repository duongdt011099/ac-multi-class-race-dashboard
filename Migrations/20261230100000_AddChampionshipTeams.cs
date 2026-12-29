using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MulticlassRace.Data;

#nullable disable

namespace multi_class_race_dashboard.Migrations
{
    /// <summary>
    /// A championship owns its teams and drivers. Every existing championship gets a copy of the shared ones as they
    /// are now, and its races, results, trophies and players move over to that copy.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261230100000_AddChampionshipTeams")]
    public partial class AddChampionshipTeams : Migration
    {
        // An id in the way EF writes them.
        private const string NewId =
            "upper(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(6)))";

        private const string ResultsOfChampionship =
            "SELECT 1 FROM \"DriverStandings\" ds JOIN \"Races\" r ON r.\"RaceId\" = ds.\"RaceId\" " +
            "JOIN \"Seasons\" s ON s.\"SeasonId\" = r.\"SeasonId\" ";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in new[] { "Teams", "Driver" })
            {
                // Plain SQL: EF would rebuild the whole table to add the foreign key.
                migrationBuilder.Sql(
                    $"ALTER TABLE \"{table}\" ADD COLUMN \"ChampionshipId\" TEXT NULL REFERENCES \"Championships\" (\"ChampionshipId\") ON DELETE CASCADE;");
                migrationBuilder.CreateIndex($"IX_{table}_ChampionshipId", table, "ChampionshipId");
            }

            // Which copy stands in for which original, per championship.
            migrationBuilder.Sql("CREATE TABLE \"_TeamMap\" (C TEXT NOT NULL, O TEXT NOT NULL, N TEXT NOT NULL, PRIMARY KEY (C, O));");
            migrationBuilder.Sql("CREATE TABLE \"_DriverMap\" (C TEXT NOT NULL, O TEXT NOT NULL, N TEXT NOT NULL, PRIMARY KEY (C, O));");

            migrationBuilder.Sql(
                $"INSERT INTO \"_TeamMap\" SELECT c.\"ChampionshipId\", t.\"TeamId\", {NewId} FROM \"Championships\" c CROSS JOIN \"Teams\" t " +
                "WHERE t.\"IsActive\" = 1 " +
                "OR EXISTS (SELECT 1 FROM \"RaceTeam\" rt JOIN \"Races\" r ON r.\"RaceId\" = rt.\"RaceId\" JOIN \"Seasons\" s ON s.\"SeasonId\" = r.\"SeasonId\" " +
                "WHERE rt.\"EnteredTeamsTeamId\" = t.\"TeamId\" AND s.\"ChampionshipId\" = c.\"ChampionshipId\") " +
                $"OR EXISTS ({ResultsOfChampionship} JOIN \"Driver\" d ON d.\"DriverId\" = ds.\"DriverId\" " +
                "WHERE d.\"TeamId\" = t.\"TeamId\" AND s.\"ChampionshipId\" = c.\"ChampionshipId\");");

            // A player is copied only where they race.
            migrationBuilder.Sql(
                $"INSERT INTO \"_DriverMap\" SELECT c.\"ChampionshipId\", d.\"DriverId\", {NewId} FROM \"Championships\" c CROSS JOIN \"Driver\" d " +
                "WHERE (d.\"IsActive\" = 1 AND d.\"IsHuman\" = 0) " +
                "OR EXISTS (SELECT 1 FROM \"Seasons\" s WHERE s.\"PlayerDriverId\" = d.\"DriverId\" AND s.\"ChampionshipId\" = c.\"ChampionshipId\") " +
                $"OR EXISTS ({ResultsOfChampionship} WHERE ds.\"DriverId\" = d.\"DriverId\" AND s.\"ChampionshipId\" = c.\"ChampionshipId\") " +
                "OR EXISTS (SELECT 1 FROM \"RaceExcludedDrivers\" e JOIN \"Races\" r ON r.\"RaceId\" = e.\"RaceId\" JOIN \"Seasons\" s ON s.\"SeasonId\" = r.\"SeasonId\" " +
                "WHERE e.\"ExcludedDriversDriverId\" = d.\"DriverId\" AND s.\"ChampionshipId\" = c.\"ChampionshipId\");");

            migrationBuilder.Sql(
                "INSERT INTO \"Teams\" (\"TeamId\", \"IsActive\", \"TeamLogo\", \"TeamName\", \"ChampionshipId\") " +
                "SELECT m.N, t.\"IsActive\", t.\"TeamLogo\", t.\"TeamName\", m.C FROM \"_TeamMap\" m JOIN \"Teams\" t ON t.\"TeamId\" = m.O;");
            migrationBuilder.Sql(
                "INSERT INTO \"TeamClassSettingItem\" (\"ClassSettingItemsClassSettingItemId\", \"TeamsTeamId\") " +
                "SELECT i.\"ClassSettingItemsClassSettingItemId\", m.N FROM \"_TeamMap\" m JOIN \"TeamClassSettingItem\" i ON i.\"TeamsTeamId\" = m.O;");
            migrationBuilder.Sql(
                "INSERT INTO \"Driver\" (\"DriverId\", \"Age\", \"Car\", \"CarDisplayName\", \"DriverAgression\", \"DriverAgressionMax\", \"DriverName\", " +
                "\"DriverStrength\", \"DriverStrengthMax\", \"IsActive\", \"IsHuman\", \"Nationality\", \"Skin\", \"TeamId\", \"ChampionshipId\") " +
                "SELECT m.N, d.\"Age\", d.\"Car\", d.\"CarDisplayName\", d.\"DriverAgression\", d.\"DriverAgressionMax\", d.\"DriverName\", " +
                "d.\"DriverStrength\", d.\"DriverStrengthMax\", d.\"IsActive\", d.\"IsHuman\", d.\"Nationality\", d.\"Skin\", " +
                "(SELECT t.N FROM \"_TeamMap\" t WHERE t.C = m.C AND t.O = d.\"TeamId\"), m.C " +
                "FROM \"_DriverMap\" m JOIN \"Driver\" d ON d.\"DriverId\" = m.O;");

            Repoint(migrationBuilder, "RaceTeam", "EnteredTeamsTeamId", "_TeamMap", ByRace("RaceTeam"));
            Repoint(migrationBuilder, "RaceExcludedDrivers", "ExcludedDriversDriverId", "_DriverMap", ByRace("RaceExcludedDrivers"));
            Repoint(migrationBuilder, "DriverStandings", "DriverId", "_DriverMap", ByRace("DriverStandings"));
            Repoint(migrationBuilder, "DriverStandings", "OriginalTeamId", "_TeamMap", ByRace("DriverStandings"));
            Repoint(migrationBuilder, "Achievements", "DriverId", "_DriverMap",
                "(SELECT s.\"ChampionshipId\" FROM \"Seasons\" s WHERE s.\"SeasonId\" = \"Achievements\".\"SeasonId\")");
            Repoint(migrationBuilder, "Seasons", "PlayerDriverId", "_DriverMap", "\"Seasons\".\"ChampionshipId\"");

            migrationBuilder.Sql("DROP TABLE \"_DriverMap\";");
            migrationBuilder.Sql("DROP TABLE \"_TeamMap\";");
        }

        private static string ByRace(string table) =>
            $"(SELECT s.\"ChampionshipId\" FROM \"Races\" r JOIN \"Seasons\" s ON s.\"SeasonId\" = r.\"SeasonId\" WHERE r.\"RaceId\" = \"{table}\".\"RaceId\")";

        // An id without a copy (a driver deleted long ago) stays as it is.
        private static void Repoint(MigrationBuilder migrationBuilder, string table, string column, string map, string championship) =>
            migrationBuilder.Sql(
                $"UPDATE \"{table}\" SET \"{column}\" = COALESCE((SELECT m.N FROM \"{map}\" m WHERE m.O = \"{table}\".\"{column}\" AND m.C = {championship}), \"{column}\");");

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The copies stay: results point at them.
            foreach (var table in new[] { "Driver", "Teams" })
            {
                migrationBuilder.DropIndex($"IX_{table}_ChampionshipId", table);
                migrationBuilder.DropColumn("ChampionshipId", table);
            }
        }
    }
}
