using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations.User
{
    /// <inheritdoc />
    public partial class ScannedPuzzles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ScannedPuzzle",
                columns: table => new
                {
                    PublicId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    GeometryId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Givens = table.Column<string>(type: "TEXT", nullable: false),
                    Solution = table.Column<string>(type: "TEXT", nullable: false),
                    Rating = table.Column<string>(type: "TEXT", nullable: true),
                    FirstScannedBy = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScannedPuzzle", x => x.PublicId);
                });

            migrationBuilder.CreateTable(
                name: "PlayerScan",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PuzzleId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Label = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ScannedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerScan", x => new { x.PlayerId, x.PuzzleId });
                    table.ForeignKey(
                        name: "FK_PlayerScan_Player_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Player",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlayerScan_ScannedPuzzle_PuzzleId",
                        column: x => x.PuzzleId,
                        principalTable: "ScannedPuzzle",
                        principalColumn: "PublicId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerScan_PuzzleId",
                table: "PlayerScan",
                column: "PuzzleId");

            migrationBuilder.CreateIndex(
                name: "IX_ScannedPuzzle_FirstScannedBy_CreatedAt",
                table: "ScannedPuzzle",
                columns: new[] { "FirstScannedBy", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlayerScan");

            migrationBuilder.DropTable(
                name: "ScannedPuzzle");
        }
    }
}
