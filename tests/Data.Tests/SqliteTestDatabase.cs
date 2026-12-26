namespace SudokuLib.Data.Tests;

/// <summary>
/// A throwaway database on disk, brought up by running the real migrations.
/// <para>
/// A file rather than <c>:memory:</c>, and the migrations rather than <c>EnsureCreated</c>, both on
/// purpose: the point of these tests is that the schema the migration produces is the one the model
/// expects, and neither an in-memory provider nor a model-built database would notice if the two
/// drifted apart.
/// </para>
/// </summary>
public sealed class SqliteTestDatabase : IDisposable
{
    #region Fields

    private readonly List<PuzzleDbContext> _contexts = [];

    #endregion
    #region Constructors

    public SqliteTestDatabase()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"multisudoku-test-{Guid.NewGuid():N}.db");

        Context = NewContext();
        PuzzleDatabase.Migrate(Context);
    }

    #endregion
    #region Public properties and methods

    /// <summary>The database file. It is deleted when the fixture is disposed.</summary>
    public string Path { get; }

    /// <summary>The context most tests use.</summary>
    public PuzzleDbContext Context { get; }

    /// <summary>
    /// A second context over the same file, for asserting that something really reached the
    /// database rather than merely the first context's change tracker.
    /// </summary>
    public PuzzleDbContext NewContext()
    {
        var context = PuzzleDatabase.Open(Path);
        _contexts.Add(context);
        return context;
    }

    /// <summary>
    /// Adds a geometry and a puzzle type to hang puzzles off, and returns the type's id.
    /// </summary>
    public string SeedType(
        string id = "classic-9x9",
        string geometryId = "standard-9x9",
        bool solvable = true)
    {
        if (!Context.Geometries.Any(g => g.Id == geometryId))
        {
            Context.Geometries.Add(new Geometry
            {
                Id = geometryId,
                Name = geometryId,
                Kind = "standard",
                Parameters = """{"blockRows":3,"blockCols":3}""",
                Size = 9,
                CellCount = 81,
                GridCount = 1,
                ExtentRows = 9,
                ExtentCols = 9,
                StructureHash = "test",
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        Context.PuzzleTypes.Add(new PuzzleType
        {
            Id = id,
            Name = id,
            GeometryId = geometryId,
            Solvable = solvable
        });

        Context.SaveChanges();
        return id;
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
