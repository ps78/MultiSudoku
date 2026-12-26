using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations.User
{
    /// <inheritdoc />
    public partial class Duels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Duel",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    PuzzleId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    GeometryId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Givens = table.Column<string>(type: "TEXT", nullable: false),
                    Solution = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    ChallengerId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    OpponentId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Blanks = table.Column<int>(type: "INTEGER", nullable: false),
                    ChallengerFilled = table.Column<int>(type: "INTEGER", nullable: false),
                    OpponentFilled = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    AcceptedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    StartsAt = table.Column<long>(type: "INTEGER", nullable: true),
                    FinishedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    Outcome = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    WinnerId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    LeftBy = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Note = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    WinnerMs = table.Column<long>(type: "INTEGER", nullable: true),
                    Version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Duel", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Duel_Player_ChallengerId",
                        column: x => x.ChallengerId,
                        principalTable: "Player",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Duel_Player_OpponentId",
                        column: x => x.OpponentId,
                        principalTable: "Player",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Duel_ChallengerId",
                table: "Duel",
                column: "ChallengerId");

            migrationBuilder.CreateIndex(
                name: "IX_Duel_OpponentId",
                table: "Duel",
                column: "OpponentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Duel");
        }
    }
}
