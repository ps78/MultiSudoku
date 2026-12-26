using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Collection",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Collection", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Geometry",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Parameters = table.Column<string>(type: "TEXT", nullable: false),
                    Size = table.Column<int>(type: "INTEGER", nullable: false),
                    CellCount = table.Column<int>(type: "INTEGER", nullable: false),
                    GridCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ExtentRows = table.Column<int>(type: "INTEGER", nullable: false),
                    ExtentCols = table.Column<int>(type: "INTEGER", nullable: false),
                    Symbols = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    StructureHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Geometry", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Source",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Url = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    Licence = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    ImportedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Source", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PuzzleType",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    GeometryId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Rules = table.Column<string>(type: "TEXT", nullable: false),
                    ConstraintKinds = table.Column<string>(type: "TEXT", nullable: false),
                    Solvable = table.Column<bool>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PuzzleType", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PuzzleType_Geometry_GeometryId",
                        column: x => x.GeometryId,
                        principalTable: "Geometry",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Puzzle",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PublicId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    ContentHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PuzzleTypeId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Givens = table.Column<string>(type: "TEXT", nullable: false),
                    Solution = table.Column<string>(type: "TEXT", nullable: true),
                    Symbols = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    GivenCount = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceId = table.Column<int>(type: "INTEGER", nullable: true),
                    SourceRef = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    SourceDifficulty = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Puzzle", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Puzzle_PuzzleType_PuzzleTypeId",
                        column: x => x.PuzzleTypeId,
                        principalTable: "PuzzleType",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Puzzle_Source_SourceId",
                        column: x => x.SourceId,
                        principalTable: "Source",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CollectionPuzzle",
                columns: table => new
                {
                    CollectionId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PuzzleId = table.Column<int>(type: "INTEGER", nullable: false),
                    Ordinal = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectionPuzzle", x => new { x.CollectionId, x.PuzzleId });
                    table.ForeignKey(
                        name: "FK_CollectionPuzzle_Collection_CollectionId",
                        column: x => x.CollectionId,
                        principalTable: "Collection",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CollectionPuzzle_Puzzle_PuzzleId",
                        column: x => x.PuzzleId,
                        principalTable: "Puzzle",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PuzzleConstraint",
                columns: table => new
                {
                    PuzzleId = table.Column<int>(type: "INTEGER", nullable: false),
                    Ordinal = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Cells = table.Column<string>(type: "TEXT", nullable: false),
                    Anchor = table.Column<string>(type: "TEXT", nullable: true),
                    Parameters = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PuzzleConstraint", x => new { x.PuzzleId, x.Ordinal });
                    table.ForeignKey(
                        name: "FK_PuzzleConstraint_Puzzle_PuzzleId",
                        column: x => x.PuzzleId,
                        principalTable: "Puzzle",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Rating",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PuzzleId = table.Column<int>(type: "INTEGER", nullable: false),
                    EngineVersion = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    CatalogueHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Solved = table.Column<bool>(type: "INTEGER", nullable: false),
                    MaxLevel = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    BacktrackCount = table.Column<int>(type: "INTEGER", nullable: false),
                    StepCount = table.Column<int>(type: "INTEGER", nullable: false),
                    StrategyCounts = table.Column<string>(type: "TEXT", nullable: false),
                    ElapsedMs = table.Column<double>(type: "REAL", nullable: false),
                    RatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Rating", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Rating_Puzzle_PuzzleId",
                        column: x => x.PuzzleId,
                        principalTable: "Puzzle",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CollectionPuzzle_PuzzleId",
                table: "CollectionPuzzle",
                column: "PuzzleId");

            migrationBuilder.CreateIndex(
                name: "IX_Geometry_Kind",
                table: "Geometry",
                column: "Kind");

            migrationBuilder.CreateIndex(
                name: "IX_Puzzle_ContentHash",
                table: "Puzzle",
                column: "ContentHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Puzzle_PublicId",
                table: "Puzzle",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Puzzle_PuzzleTypeId",
                table: "Puzzle",
                column: "PuzzleTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_Puzzle_SourceId",
                table: "Puzzle",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_PuzzleConstraint_Kind",
                table: "PuzzleConstraint",
                column: "Kind");

            migrationBuilder.CreateIndex(
                name: "IX_PuzzleType_GeometryId",
                table: "PuzzleType",
                column: "GeometryId");

            migrationBuilder.CreateIndex(
                name: "IX_Rating_Lookup",
                table: "Rating",
                columns: new[] { "CatalogueHash", "MaxLevel", "BacktrackCount", "PuzzleId" });

            migrationBuilder.CreateIndex(
                name: "IX_Rating_PuzzleId_CatalogueHash",
                table: "Rating",
                columns: new[] { "PuzzleId", "CatalogueHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Source_Name",
                table: "Source",
                column: "Name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CollectionPuzzle");

            migrationBuilder.DropTable(
                name: "PuzzleConstraint");

            migrationBuilder.DropTable(
                name: "Rating");

            migrationBuilder.DropTable(
                name: "Collection");

            migrationBuilder.DropTable(
                name: "Puzzle");

            migrationBuilder.DropTable(
                name: "PuzzleType");

            migrationBuilder.DropTable(
                name: "Source");

            migrationBuilder.DropTable(
                name: "Geometry");
        }
    }
}
