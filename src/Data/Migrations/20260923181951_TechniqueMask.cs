using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations
{
    /// <inheritdoc />
    public partial class TechniqueMask : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "TechniqueMask",
                table: "Rating",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Rating_Techniques",
                table: "Rating",
                columns: new[] { "CatalogueHash", "TechniqueMask", "PuzzleId" },
                filter: "\"TechniqueMask\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Rating_Techniques",
                table: "Rating");

            migrationBuilder.DropColumn(
                name: "TechniqueMask",
                table: "Rating");
        }
    }
}
