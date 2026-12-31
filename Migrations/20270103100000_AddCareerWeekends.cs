using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MulticlassRace.Data;

#nullable disable

namespace multi_class_race_dashboard.Migrations
{
    /// <summary>
    /// Practice, qualifying and the race of a career event are on different days. The events of saved careers only know
    /// the day of the race, so they get the other two; the days mirror those of <c>CareerCatalog</c>. IMSA's race at
    /// Mosport also moves to a free weekend, unless it was raced already: it was on the day of the WEC race in São Paulo. The tables stay as
    /// they are: a career is one JSON document.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20270103100000_AddCareerWeekends")]
    public partial class AddCareerWeekends : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            const string circuit = "json_extract(e.value, '$.Circuit')";
            const string longWeek = circuit + " IN ('Circuit de la Sarthe', 'Daytona International Speedway')";
            const string secondRace = "json_extract(e.value, '$.Series') = 'alms' AND json_extract(e.value, '$.Name') LIKE '%Race 2'";
            const string oldDay = "json_extract(e.value, '$.Date')";
            const string raceDay =
                "CASE WHEN json_extract(e.value, '$.Name') = 'Chevrolet Grand Prix' AND json_extract(e.value, '$.Status') = 'Pending' " +
                "AND substr(" + oldDay + ", 6) = '07-11' THEN date(" + oldDay + ", '+7 days') ELSE " + oldDay + " END";

            Rewrite(migrationBuilder,
                $"""
                json_set(e.value,
                    '$.Date', {raceDay},
                    '$.PracticeDate', CASE WHEN {secondRace} THEN NULL WHEN {longWeek} THEN date({raceDay}, '-3 days') ELSE date({raceDay}, '-2 days') END,
                    '$.QualifyingDate', CASE WHEN {secondRace} OR {longWeek} THEN date({raceDay}, '-2 days') ELSE date({raceDay}, '-1 days') END)
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => Rewrite(migrationBuilder, "json_remove(e.value, '$.PracticeDate', '$.QualifyingDate', '$.PracticeDone', '$.PracticeResults')");

        // A damaged career document must not stop the app from starting: it is left alone.
        private static void Rewrite(MigrationBuilder migrationBuilder, string change) => migrationBuilder.Sql(
            $"""
            UPDATE Careers
            SET StateJson = json_set(StateJson, '$.Events',
                (SELECT json_group_array(json({change}) ORDER BY e.key) FROM json_each(StateJson, '$.Events') e))
            WHERE CASE WHEN json_valid(StateJson) THEN json_type(StateJson, '$.Events') = 'array' ELSE 0 END;
            """);
    }
}
