using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations.User
{
    /// <inheritdoc />
    public partial class FriendsAndSavedGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "BestAt",
                table: "PlayerResult",
                newName: "LastSolvedAt");

            migrationBuilder.AddColumn<int>(
                name: "Checks",
                table: "PlayerResult",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "Friendship",
                columns: table => new
                {
                    PlayerA = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PlayerB = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    RequestedBy = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    RequestedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    AcceptedAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Friendship", x => new { x.PlayerA, x.PlayerB });
                    table.ForeignKey(
                        name: "FK_Friendship_Player_PlayerA",
                        column: x => x.PlayerA,
                        principalTable: "Player",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Friendship_Player_PlayerB",
                        column: x => x.PlayerB,
                        principalTable: "Player",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SavedGame",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PuzzleId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    GeometryId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Givens = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Values = table.Column<string>(type: "TEXT", nullable: false),
                    Marks = table.Column<string>(type: "TEXT", nullable: false),
                    History = table.Column<string>(type: "TEXT", nullable: false),
                    ElapsedMs = table.Column<long>(type: "INTEGER", nullable: false),
                    HintKeys = table.Column<string>(type: "TEXT", nullable: false),
                    CheckKeys = table.Column<string>(type: "TEXT", nullable: false),
                    MarksFilled = table.Column<bool>(type: "INTEGER", nullable: false),
                    StartedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    SavedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedGame", x => new { x.PlayerId, x.PuzzleId });
                    table.ForeignKey(
                        name: "FK_SavedGame_Player_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Player",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Friendship_PlayerB",
                table: "Friendship",
                column: "PlayerB");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Friendship");

            migrationBuilder.DropTable(
                name: "SavedGame");

            migrationBuilder.DropColumn(
                name: "Checks",
                table: "PlayerResult");

            migrationBuilder.RenameColumn(
                name: "LastSolvedAt",
                table: "PlayerResult",
                newName: "BestAt");
        }
    }
}
