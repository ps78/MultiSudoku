using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations.User
{
    /// <inheritdoc />
    public partial class RestorePoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RestorePoint",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PuzzleId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Values = table.Column<string>(type: "TEXT", nullable: false),
                    Marks = table.Column<string>(type: "TEXT", nullable: false),
                    SavedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RestorePoint", x => new { x.PlayerId, x.PuzzleId });
                    table.ForeignKey(
                        name: "FK_RestorePoint_Player_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Player",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RestorePoint");
        }
    }
}
