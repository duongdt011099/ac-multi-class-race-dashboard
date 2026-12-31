using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MulticlassRace.Data;

#nullable disable

namespace multi_class_race_dashboard.Migrations
{
    /// <summary>
    /// Lets a trophy belong to a career instead of a championship season, and hands out the trophies existing careers have
    /// already earned. SQLite cannot make a column optional or add a foreign key, so the table is built anew. The
    /// career part mirrors <c>CareerTrophies</c>.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20270102100000_AddCareerTrophies")]
    public partial class AddCareerTrophies : Migration
    {
        private const string OldColumns =
            "AchievementId, Type, DriverId, DriverName, SeasonId, RaceId, ChampionshipName, SeasonName, " +
            "RaceName, TrackName, ClassName, Points, Position, EarnedAt";

        // Ids are stored in upper case.
        private const string NewId =
            "hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || " +
            "'-A' || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6))";

        private const string NoDriver = "'00000000-0000-0000-0000-000000000000'";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            Rebuild(migrationBuilder, withCareers: true);

            // A damaged career document must not stop the app from starting: it simply earns nothing.
            const string careers =
                "(SELECT CareerId, CASE WHEN json_valid(StateJson) THEN StateJson ELSE '{}' END AS Doc FROM Careers)";

            // Podiums of the running season, in races the player drove. The races of earlier seasons are no longer stored.
            migrationBuilder.Sql(
                $"""
                INSERT INTO Achievements ({OldColumns}, CareerId)
                SELECT {NewId},
                    CASE json_extract(r.value, '$.ClassPosition') WHEN 1 THEN 0 WHEN 2 THEN 4 ELSE 5 END,
                    {NoDriver}, COALESCE(json_extract(c.Doc, '$.DriverName'), ''), NULL, NULL,
                    COALESCE(json_extract(c.Doc, '$.TeamName'), ''),
                    {SeriesName("e.value")} || ' ' || substr(json_extract(e.value, '$.Date'), 1, 4),
                    json_extract(e.value, '$.Name'), json_extract(e.value, '$.Circuit'),
                    {ClassName("r.value", "e.value")},
                    COALESCE(json_extract(r.value, '$.Points'), 0), json_extract(r.value, '$.ClassPosition'),
                    json_extract(e.value, '$.Date') || ' 00:00:00', c.CareerId
                FROM {careers} c, json_each(c.Doc, '$.Events') e, json_each(e.value, '$.Results') r
                WHERE json_extract(e.value, '$.Status') = 'Finished'
                  AND COALESCE(json_extract(e.value, '$.Report.Simulated'), 0) = 0
                  AND json_extract(r.value, '$.IsPlayer') = 1
                  AND json_extract(r.value, '$.ClassPosition') BETWEEN 1 AND 3;
                """);

            // The championships of every finished season. An earlier season has no dates any more: it ended with its year.
            migrationBuilder.Sql(
                $"""
                INSERT INTO Achievements ({OldColumns}, CareerId)
                SELECT {NewId}, json_extract(h.value, '$.Position'),
                    {NoDriver}, COALESCE(json_extract(c.Doc, '$.DriverName'), ''), NULL, NULL,
                    COALESCE(json_extract(c.Doc, '$.TeamName'), ''),
                    {SeriesName("h.value")} || ' ' || json_extract(h.value, '$.Year'),
                    NULL, NULL, {ClassName("h.value", "h.value")},
                    COALESCE(json_extract(h.value, '$.Points'), 0), json_extract(h.value, '$.Position'),
                    COALESCE(
                        (SELECT MAX(json_extract(e.value, '$.Date')) FROM json_each(c.Doc, '$.Events') e
                         WHERE json_extract(e.value, '$.Series') = json_extract(h.value, '$.Series')
                           AND substr(json_extract(e.value, '$.Date'), 1, 4) = CAST(json_extract(h.value, '$.Year') AS TEXT)),
                        json_extract(h.value, '$.Year') || '-12-31') || ' 00:00:00',
                    c.CareerId
                FROM {careers} c, json_each(c.Doc, '$.History') h
                WHERE json_extract(h.value, '$.Position') BETWEEN 1 AND 3;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => Rebuild(migrationBuilder, withCareers: false);

        private static void Rebuild(MigrationBuilder migrationBuilder, bool withCareers)
        {
            var column = withCareers ? "\"CareerId\" TEXT NULL," : string.Empty;
            var constraint = withCareers
                ? ", CONSTRAINT \"FK_Achievements_Careers_CareerId\" FOREIGN KEY (\"CareerId\") REFERENCES \"Careers\" (\"CareerId\") ON DELETE CASCADE"
                : string.Empty;

            migrationBuilder.Sql(
                $"""
                CREATE TABLE "Achievements_new" (
                    "AchievementId" TEXT NOT NULL CONSTRAINT "PK_Achievements" PRIMARY KEY,
                    "Type" INTEGER NOT NULL,
                    "DriverId" TEXT NOT NULL,
                    "DriverName" TEXT NOT NULL,
                    "SeasonId" TEXT {(withCareers ? "NULL" : "NOT NULL")},
                    "RaceId" TEXT NULL,
                    {column}
                    "ChampionshipName" TEXT NOT NULL,
                    "SeasonName" TEXT NOT NULL,
                    "RaceName" TEXT NULL,
                    "TrackName" TEXT NULL,
                    "ClassName" TEXT NULL,
                    "Points" INTEGER NOT NULL,
                    "Position" INTEGER NOT NULL,
                    "EarnedAt" TEXT NOT NULL,
                    CONSTRAINT "FK_Achievements_Races_RaceId" FOREIGN KEY ("RaceId") REFERENCES "Races" ("RaceId") ON DELETE CASCADE,
                    CONSTRAINT "FK_Achievements_Seasons_SeasonId" FOREIGN KEY ("SeasonId") REFERENCES "Seasons" ("SeasonId") ON DELETE CASCADE{constraint}
                );
                """);

            migrationBuilder.Sql(
                $"INSERT INTO Achievements_new ({OldColumns}) SELECT {OldColumns} FROM Achievements WHERE SeasonId IS NOT NULL;");
            migrationBuilder.Sql("DROP TABLE Achievements;");
            migrationBuilder.Sql("ALTER TABLE Achievements_new RENAME TO Achievements;");

            migrationBuilder.CreateIndex(name: "IX_Achievements_DriverId", table: "Achievements", column: "DriverId");
            migrationBuilder.CreateIndex(name: "IX_Achievements_RaceId", table: "Achievements", column: "RaceId");
            migrationBuilder.CreateIndex(name: "IX_Achievements_SeasonId", table: "Achievements", column: "SeasonId");

            if (withCareers)
            {
                migrationBuilder.CreateIndex(name: "IX_Achievements_CareerId", table: "Achievements", column: "CareerId");
            }
        }

        private static string SeriesName(string json)
            => $"CASE json_extract({json}, '$.Series') WHEN 'lemans' THEN 'Le Mans' ELSE upper(json_extract({json}, '$.Series')) END";

        /// <summary>A class goes by another name in IMSA.</summary>
        private static string ClassName(string classJson, string seriesJson)
            => $"CASE json_extract({classJson}, '$.Class') WHEN 'Lmp2' THEN 'LMP2' " +
               $"WHEN 'Hypercar' THEN CASE json_extract({seriesJson}, '$.Series') WHEN 'imsa' THEN 'GTP' ELSE 'Hypercar' END " +
               $"ELSE CASE json_extract({seriesJson}, '$.Series') WHEN 'imsa' THEN 'GTD' ELSE 'LMGT3' END END";
    }
}
