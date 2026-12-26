using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudokuLib.Data.Migrations
{
    /// <summary>
    /// Hands the bundled 5-cross collection to whoever is running the store.
    /// <para>
    /// No schema change — <c>Collection.Editable</c> has been there since
    /// <c>EditableCollections</c> — only the one row's value. <see cref="Import.CrossPuzzleImporter"/>
    /// now declares that collection editable, but an importer only writes on a run, and the stores
    /// that already hold these eighteen puzzles imported them once and will not do it again. So the
    /// change has to travel as a migration or it never reaches the installation that wanted it.
    /// </para>
    /// <para>
    /// Addressed by id rather than by name, because the name is what somebody is now free to
    /// change. A store with no such row — most of them — is untouched, and so is a row somebody
    /// made themselves under that id, which is already editable and stays so.
    /// </para>
    /// </summary>
    public partial class CrossCollectionIsTheUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("UPDATE \"Collection\" SET \"Editable\" = 1 WHERE \"Id\" = 'cross5';");

        /// <summary>
        /// Puts the protection back, which is what this migration being undone means. It cannot
        /// restore a collection that was deleted while it was editable: that is the point of the
        /// change, and a down migration is not an undo of what people did in between.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("UPDATE \"Collection\" SET \"Editable\" = 0 WHERE \"Id\" = 'cross5';");
    }
}
