using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations
{
    /// <inheritdoc />
    public partial class RatingMetrics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Rating_Lookup",
                table: "Rating");

            migrationBuilder.AddColumn<int>(
                name: "DeductionCount",
                table: "Rating",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "FirstMoveScore",
                table: "Rating",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "FirstPlacementScore",
                table: "Rating",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ForcedStepCount",
                table: "Rating",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Level",
                table: "Rating",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "LongestEliminationRun",
                table: "Rating",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MaxScore",
                table: "Rating",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<double>(
                name: "MeanOptions",
                table: "Rating",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MetricsVersion",
                table: "Rating",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MinOptions",
                table: "Rating",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TechniqueCount",
                table: "Rating",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TotalScore",
                table: "Rating",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // Every rating already stored was measured by version 1 of the metrics: a technique
            // level and a backtrack count, and none of the columns above. Saying so is what makes
            // them show as stale and land back in the rating queue, rather than reading as current
            // ratings whose every score happens to be zero. Level backfills from MaxLevel because
            // that is exactly what the label used to be written from, so nothing on screen changes
            // meaning before those rows are measured again.
            migrationBuilder.Sql(
                "UPDATE Rating SET MetricsVersion = 1, Level = MaxLevel WHERE MetricsVersion = 0;");

            migrationBuilder.CreateIndex(
                name: "IX_Rating_Currency",
                table: "Rating",
                columns: new[] { "CatalogueHash", "MetricsVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_Rating_Lookup",
                table: "Rating",
                columns: new[] { "CatalogueHash", "Level", "BacktrackCount", "PuzzleId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Rating_Currency",
                table: "Rating");

            migrationBuilder.DropIndex(
                name: "IX_Rating_Lookup",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "DeductionCount",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "FirstMoveScore",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "FirstPlacementScore",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "ForcedStepCount",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "Level",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "LongestEliminationRun",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "MaxScore",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "MeanOptions",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "MetricsVersion",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "MinOptions",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "TechniqueCount",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "TotalScore",
                table: "Rating");

            migrationBuilder.CreateIndex(
                name: "IX_Rating_Lookup",
                table: "Rating",
                columns: new[] { "CatalogueHash", "MaxLevel", "BacktrackCount", "PuzzleId" });
        }
    }
}
