using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPuzzleLabel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Label",
                table: "Puzzle",
                type: "TEXT",
                maxLength: 128,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Label",
                table: "Puzzle");
        }
    }
}
