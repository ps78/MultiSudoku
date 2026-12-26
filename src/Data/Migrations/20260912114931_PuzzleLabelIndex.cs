using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations
{
    /// <inheritdoc />
    public partial class PuzzleLabelIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Puzzle_Label",
                table: "Puzzle",
                column: "Label",
                filter: "\"Label\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Puzzle_Label",
                table: "Puzzle");
        }
    }
}
