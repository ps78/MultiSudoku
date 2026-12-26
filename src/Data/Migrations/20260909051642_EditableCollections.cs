using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations
{
    /// <inheritdoc />
    public partial class EditableCollections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Editable",
                table: "Collection",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Editable",
                table: "Collection");
        }
    }
}
