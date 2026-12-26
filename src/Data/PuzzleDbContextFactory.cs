using Microsoft.EntityFrameworkCore.Design;

namespace SudokuLib.Data;

/// <summary>
/// Lets <c>dotnet ef</c> build a context without the project having a host to ask.
/// <para>
/// Only the design-time tools use this — adding a migration needs a model, not a database, so the
/// path it resolves to never has to exist.
/// </para>
/// </summary>
public class PuzzleDbContextFactory : IDesignTimeDbContextFactory<PuzzleDbContext>
{
    public PuzzleDbContext CreateDbContext(string[] args) => PuzzleDatabase.Open();
}
