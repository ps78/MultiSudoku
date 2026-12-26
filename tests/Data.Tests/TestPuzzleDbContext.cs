namespace SudokuLib.Data.Tests;

/// <summary>
/// Tests against a real SQLite file brought up by the real migration, so that a model and a schema
/// that have drifted apart show up here rather than on the Pi.
/// </summary>
public class TestPuzzleDbContext
{
    #region The schema the migration produces

    [Fact]
    public void TestThePuzzleRoundTripsThroughTheDatabase()
    {
        using var db = new SqliteTestDatabase();
        string type = db.SeedType();

        db.Context.Puzzles.Add(new Puzzle
        {
            PublicId = "abcdef0123456789",
            ContentHash = new string('a', 64),
            PuzzleTypeId = type,
            Givens = "103",
            Solution = "123",
            GivenCount = 2,
            Name = "a puzzle",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        db.Context.SaveChanges();

        var stored = db.NewContext().Puzzles.Single();

        stored.PublicId.Should().Be("abcdef0123456789");
        stored.Givens.Should().Be("103");
        stored.Solution.Should().Be("123");
        stored.Name.Should().Be("a puzzle");
    }

    [Fact]
    public void TestListsAndDictionariesSurviveTheirJsonColumns()
    {
        using var db = new SqliteTestDatabase();

        db.Context.Geometries.Add(NewGeometry());
        db.Context.PuzzleTypes.Add(new PuzzleType
        {
            Id = "killer-9x9",
            Name = "Killer 9x9",
            GeometryId = "standard-9x9",
            Rules = ["anti-knight", "non-consecutive"],
            ConstraintKinds = ["killer-cage"],
            Solvable = false
        });
        db.Context.SaveChanges();

        var stored = db.NewContext().PuzzleTypes.Single();

        stored.Rules.Should().Equal("anti-knight", "non-consecutive");
        stored.ConstraintKinds.Should().Equal("killer-cage");
        stored.Solvable.Should().BeFalse();
    }

    [Fact]
    public void TestAConstraintKeepsItsCellsAndPayload()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "103");

        puzzle.Constraints.Add(new PuzzleConstraint
        {
            Ordinal = 0,
            Kind = "killer-cage",
            Cells = [4, 1, 7],
            Parameters = """{"sum":15}"""
        });
        db.Context.SaveChanges();

        var stored = db.NewContext().PuzzleConstraints.Single();

        stored.Cells.Should().Equal(4, 1, 7);
        stored.Parameters.Should().Be("""{"sum":15}""");
    }

    [Fact]
    public void TestARatingKeepsItsStrategyCounts()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "103");

        puzzle.Ratings.Add(NewRating(counts: new Dictionary<string, int>
        {
            ["Naked Single"] = 41,
            ["X-Wing"] = 2
        }));
        db.Context.SaveChanges();

        var stored = db.NewContext().Ratings.Single();

        stored.StrategyCounts.Should().HaveCount(2);
        stored.StrategyCounts["Naked Single"].Should().Be(41);
    }

    [Fact]
    public void TestTheDifficultyLevelIsStoredByNameNotByOrdinal()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "103");

        puzzle.Ratings.Add(NewRating(level: SolverStrategyLevel.Advanced));
        db.Context.SaveChanges();

        // inserting a level into the enum would silently re-label every stored rating if these were
        // ordinals, and a rating that quietly changes meaning is the exact failure this design exists
        // to remove
        db.Context.Database.OpenConnection();
        using var command = db.Context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT MaxLevel FROM Rating";

        command.ExecuteScalar().Should().Be("Advanced");
    }

    #endregion
    #region The constraints the schema enforces

    [Fact]
    public void TestTwoPuzzlesCannotShareAContentHash()
    {
        using var db = new SqliteTestDatabase();
        string type = db.SeedType();

        db.Context.Puzzles.Add(NewPuzzle(type, "103", publicId: "0000000000000001"));
        db.Context.SaveChanges();

        db.Context.Puzzles.Add(NewPuzzle(type, "203", publicId: "0000000000000002"));

        db.Context.Invoking(c => c.SaveChanges()).Should().Throw<DbUpdateException>();
    }

    [Fact]
    public void TestDeletingAPuzzleTakesItsConstraintsAndRatingsWithIt()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "103");

        puzzle.Constraints.Add(new PuzzleConstraint { Ordinal = 0, Kind = "thermo", Cells = [1, 2] });
        puzzle.Ratings.Add(NewRating());
        db.Context.SaveChanges();

        db.Context.Puzzles.Remove(puzzle);
        db.Context.SaveChanges();

        using var fresh = db.NewContext();
        fresh.PuzzleConstraints.Should().BeEmpty();
        fresh.Ratings.Should().BeEmpty();
    }

    [Fact]
    public void TestAPuzzleTypeCannotBeDeletedWhilePuzzlesUseIt()
    {
        using var db = new SqliteTestDatabase();
        AddPuzzle(db, "103");

        // through a context that is not tracking the puzzle, so the restriction is answered by the
        // database rather than by the change tracker noticing first
        var fresh = db.NewContext();
        fresh.PuzzleTypes.Remove(fresh.PuzzleTypes.Single());

        fresh.Invoking(c => c.SaveChanges()).Should().Throw<DbUpdateException>();
    }

    [Fact]
    public void TestAPuzzleOutlivesTheSourceItCameFrom()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "103");

        var source = new Source { Name = "opensudoku" };
        db.Context.Sources.Add(source);
        puzzle.Source = source;
        db.Context.SaveChanges();

        db.Context.Sources.Remove(source);
        db.Context.SaveChanges();

        var stored = db.NewContext().Puzzles.Single();
        stored.SourceId.Should().BeNull();
    }

    [Fact]
    public void TestAPuzzleCanBeInMoreThanOneCollection()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "103");

        db.Context.Collections.AddRange(
            new Collection { Id = "cross5", Name = "5-cross", CreatedAt = DateTimeOffset.UtcNow },
            new Collection { Id = "favourites", Name = "Favourites", CreatedAt = DateTimeOffset.UtcNow });

        db.Context.CollectionPuzzles.AddRange(
            new CollectionPuzzle { CollectionId = "cross5", PuzzleId = puzzle.Id, Ordinal = 4 },
            new CollectionPuzzle { CollectionId = "favourites", PuzzleId = puzzle.Id });

        db.Context.SaveChanges();

        var stored = db.NewContext().Puzzles.Include(p => p.Collections).Single();
        stored.Collections.Should().HaveCount(2);
    }

    #endregion
    #region Private and protected members

    private static Geometry NewGeometry() => new()
    {
        Id = "standard-9x9",
        Name = "Standard 9x9",
        Kind = "standard",
        Parameters = """{"blockRows":3,"blockCols":3}""",
        Size = 9,
        CellCount = 81,
        GridCount = 1,
        ExtentRows = 9,
        ExtentCols = 9,
        StructureHash = "test",
        CreatedAt = DateTimeOffset.UtcNow
    };

    private static Puzzle NewPuzzle(string type, string givens, string publicId) => new()
    {
        PublicId = publicId,
        // deliberately the same hash for both puzzles the uniqueness test stores
        ContentHash = new string('a', 64),
        PuzzleTypeId = type,
        Givens = givens,
        GivenCount = ValueStrings.CountGivens(givens),
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow
    };

    private static Rating NewRating(
        SolverStrategyLevel level = SolverStrategyLevel.Expert,
        Dictionary<string, int>? counts = null) => new()
        {
            EngineVersion = "1.0.0",
            CatalogueHash = "catalogue-a",
            Solved = true,
            MaxLevel = level,
            StrategyCounts = counts ?? [],
            RatedAt = DateTimeOffset.UtcNow
        };

    /// <summary>Seeds a type and stores one puzzle against it, returning the tracked puzzle.</summary>
    private static Puzzle AddPuzzle(SqliteTestDatabase db, string givens)
    {
        string type = db.SeedType();

        var puzzle = new Puzzle
        {
            PublicId = PuzzleContentHash.PublicIdFor(PuzzleContentHash.Compute(type, givens, null, [])),
            ContentHash = PuzzleContentHash.Compute(type, givens, null, []),
            PuzzleTypeId = type,
            Givens = givens,
            GivenCount = ValueStrings.CountGivens(givens),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        db.Context.Puzzles.Add(puzzle);
        db.Context.SaveChanges();

        return puzzle;
    }

    #endregion
}
