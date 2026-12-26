using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations
{
    /// <summary>
    /// Re-keys the stored ratings for the three techniques that used to go by two names.
    /// <para>
    /// The Learn page, the practice screens and the list of techniques a player knows showed a
    /// technique's catalogue title; a rating's <c>StrategyCounts</c> is keyed by the strategy's own
    /// name; and for three techniques the two were spelled differently. So a player who ticked
    /// "Bi-value universal grave" as known never saw a puzzle that needed one marked as within
    /// reach, because the rating called it "BiValue Universal Grave". There is one name per
    /// technique now, the one the pages already showed.
    /// </para>
    /// <para>
    /// A name is part of <c>TechniqueMapper.CatalogueHash</c>, so the rename changes the hash and
    /// would by itself mark every stored rating stale — three million puzzles to re-rate for a
    /// change that alters nothing any solve does. Nothing about the measurement moved: the same
    /// techniques, at the same levels and scores, in the same order, so the same bits in
    /// <c>TechniqueMask</c>. What a rating written under the old hash says is exactly what one
    /// written under the new hash would say, except for the spelling of three keys, so this carries
    /// the rows across rather than throwing them away.
    /// </para>
    /// <para>
    /// Only the rows written under the catalogue this rename was made from. An older rating is stale
    /// for reasons of its own and stays so. A puzzle that somehow already has a rating under the new
    /// hash keeps that one, since the pair is unique.
    /// </para>
    /// </summary>
    public partial class OneNamePerTechnique : Migration
    {
        private const string Before = "901e186f68004613";
        private const string After = "5049d6599655cf8b";

        /// <summary>The old spelling of each name and the one it is now.</summary>
        private static readonly (string Old, string New)[] Renames =
        [
            ("Line-Block interaction", "Line-block interaction"),
            ("BiValue Universal Grave", "Bi-value universal grave"),
            ("2-String-Kite", "2-string kite"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(Rekey(Before, After, Renames));

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(Rekey(After, Before, [.. Renames.Select(r => (r.New, r.Old))]));

        /// <summary>
        /// The counts are a JSON object written by System.Text.Json with its default options, so a
        /// key is always the name in double quotes followed directly by a colon — which no count
        /// and no other name can contain.
        /// </summary>
        private static string Rekey(string from, string to, (string From, string To)[] names)
        {
            string counts = "\"StrategyCounts\"";
            foreach (var (old, @new) in names)
                counts = $"REPLACE({counts}, '\"{old}\":', '\"{@new}\":')";

            return $"""
                UPDATE "Rating"
                SET "CatalogueHash" = '{to}', "StrategyCounts" = {counts}
                WHERE "CatalogueHash" = '{from}'
                  AND NOT EXISTS (SELECT 1 FROM "Rating" AS "Other"
                                  WHERE "Other"."PuzzleId" = "Rating"."PuzzleId"
                                    AND "Other"."CatalogueHash" = '{to}');
                """;
        }
    }
}
