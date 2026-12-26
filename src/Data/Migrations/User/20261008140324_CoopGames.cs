using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations.User
{
    /// <inheritdoc />
    public partial class CoopGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Collaborative",
                table: "PlayerResult",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "CoopGame",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    PuzzleId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    GeometryId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Givens = table.Column<string>(type: "TEXT", nullable: false),
                    Solution = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    HostId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    GuestId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    HostGrids = table.Column<string>(type: "TEXT", nullable: false),
                    GuestGrids = table.Column<string>(type: "TEXT", nullable: false),
                    Values = table.Column<string>(type: "TEXT", nullable: false),
                    Marks = table.Column<string>(type: "TEXT", nullable: false),
                    HostUndo = table.Column<string>(type: "TEXT", nullable: false),
                    GuestUndo = table.Column<string>(type: "TEXT", nullable: false),
                    HintKeys = table.Column<string>(type: "TEXT", nullable: false),
                    CheckKeys = table.Column<string>(type: "TEXT", nullable: false),
                    MarksFilled = table.Column<bool>(type: "INTEGER", nullable: false),
                    ElapsedMs = table.Column<long>(type: "INTEGER", nullable: false),
                    Version = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    AcceptedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoopGame", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoopGame_Player_GuestId",
                        column: x => x.GuestId,
                        principalTable: "Player",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CoopGame_Player_HostId",
                        column: x => x.HostId,
                        principalTable: "Player",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoopGame_GuestId",
                table: "CoopGame",
                column: "GuestId");

            migrationBuilder.CreateIndex(
                name: "IX_CoopGame_HostId",
                table: "CoopGame",
                column: "HostId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoopGame");

            migrationBuilder.DropColumn(
                name: "Collaborative",
                table: "PlayerResult");
        }
    }
}
