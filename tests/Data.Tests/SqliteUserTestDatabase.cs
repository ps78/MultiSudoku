using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace SudokuLib.Data.Tests;

/// <summary>
/// A throwaway user store on disk, brought up by running the real migrations.
/// <para>
/// The sibling of <see cref="SqliteTestDatabase"/>, and separate for the same reason the two stores
/// are separate: a test that needs players does not need three million puzzles beside them, and a
/// test that needs puzzles should not be able to reach a player by accident.
/// </para>
/// </summary>
public sealed class SqliteUserTestDatabase : IDisposable
{
    #region Fields

    private readonly List<UserDbContext> _contexts = [];

    #endregion
    #region Constructors

    /// <summary>
    /// Brings a throwaway store up to the current schema, or only as far as
    /// <paramref name="targetMigration"/> when one is named.
    /// <para>
    /// Stopping short is how a migration can be tested as an <i>upgrade</i> rather than as a
    /// creation. The store on the Pi has rows in it that no amount of computing can reproduce, so
    /// what matters about a migration is not that it produces the right schema from nothing — it is
    /// that it produces the right schema from the previous one without taking anything with it.
    /// </para>
    /// </summary>
    public SqliteUserTestDatabase(string? targetMigration = null)
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"multisudoku-user-test-{Guid.NewGuid():N}.db");

        Context = NewContext();

        if (targetMigration is null)
            UserDatabase.Migrate(Context);
        else
            Context.GetService<IMigrator>().Migrate(targetMigration);
    }

    #endregion
    #region Public properties and methods

    /// <summary>The database file. It is deleted when the fixture is disposed.</summary>
    public string Path { get; }

    /// <summary>The context most tests use.</summary>
    public UserDbContext Context { get; }

    /// <summary>
    /// A second context over the same file, for asserting that something really reached the
    /// database rather than merely the first context's change tracker.
    /// </summary>
    public UserDbContext NewContext()
    {
        var context = UserDatabase.Open(Path);
        _contexts.Add(context);
        return context;
    }

    public void Dispose()
    {
        foreach (var context in _contexts)
            context.Dispose();

        // Connections are pooled, and a pooled connection keeps the file open — on Windows that
        // makes the delete below fail rather than the test fail, which is a confusing way to find out.
        PuzzleDatabase.ReleaseConnections(Path);

        foreach (string file in new[] { Path, Path + "-wal", Path + "-shm" })
        {
            try
            {
                if (File.Exists(file))
                    File.Delete(file);
            }
            catch (IOException)
            {
                // a leaked handle should not turn into a failing test run; the temp file will keep
            }
        }
    }

    #endregion
}
