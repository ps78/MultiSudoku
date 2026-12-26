using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace SudokuLib.Data.Tests;

/// <summary>
/// The migration that carried stored ratings across the rename of three techniques. A rating is
/// the result of a solve that costs seconds, and the store holds three million of them, so the
/// thing to hold is that a rename re-keys them rather than making them stale.
/// </summary>
public class TestOneNamePerTechnique
{
    #region Fields

    private const string Previous = "20260923181951_TechniqueMask";
    private const string Before = "901e186f68004613";
    private const string After = "5049d6599655cf8b";

    #endregion
    #region Tests

    [Fact]
    public void TestARatingUnderTheOldNamesIsCarriedAcross()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "a");
        MigrateTo(db, Previous);

        AddRating(db, puzzle, Before, new()
        {
            ["Full house"] = 30,
            ["Line-Block interaction"] = 2,
            ["BiValue Universal Grave"] = 1,
            ["2-String-Kite"] = 3,
        });

        MigrateTo(db, null);

        var rating = db.NewContext().Ratings.Single();
        rating.CatalogueHash.Should().Be(After);
        rating.StrategyCounts.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["Full house"] = 30,
            ["Line-block interaction"] = 2,
            ["Bi-value universal grave"] = 1,
            ["2-string kite"] = 3,
        });

        rating.StrategyCounts.Keys.Should().NotContain(
            name => SudokuLib.Strategies.Explain.TechniqueBits.SlugForName(name) == null,
            "every key has to be a name the running catalogue answers to");
    }

    [Fact]
    public void TestARatingFromAnOlderCatalogueIsLeftStale()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "a");
        MigrateTo(db, Previous);

        AddRating(db, puzzle, "0000000000000000", new() { ["BiValue Universal Grave"] = 1 });

        MigrateTo(db, null);

        var rating = db.NewContext().Ratings.Single();
        rating.CatalogueHash.Should().Be("0000000000000000");
        rating.StrategyCounts.Keys.Should().Equal("BiValue Universal Grave");
    }

    [Fact]
    public void TestAPuzzleAlreadyRatedUnderTheNewNamesKeepsThatRating()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "a");
        MigrateTo(db, Previous);

        AddRating(db, puzzle, Before, new() { ["2-String-Kite"] = 1 });
        AddRating(db, puzzle, After, new() { ["2-string kite"] = 5 });

        MigrateTo(db, null);

        var ratings = db.NewContext().Ratings.OrderBy(r => r.Id).ToList();
        ratings.Select(r => r.CatalogueHash).Should().Equal(Before, After);
        ratings[1].StrategyCounts["2-string kite"].Should().Be(5);
    }

    [Fact]
    public void TestUndoingItPutsTheOldNamesBack()
    {
        using var db = new SqliteTestDatabase();
        var puzzle = AddPuzzle(db, "a");

        AddRating(db, puzzle, After, new() { ["Line-block interaction"] = 4 });

        MigrateTo(db, Previous);

        // read in SQL for the reason AddRating writes in it: the model has columns this schema lacks
        using var context = PuzzleDatabase.Open(db.Path);
        context.Database.SqlQuery<string>($"SELECT CatalogueHash AS Value FROM Rating").Single()
            .Should().Be(Before);
        var counts = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(
            context.Database.SqlQuery<string>($"SELECT StrategyCounts AS Value FROM Rating").Single())!;
        counts.Keys.Should().Equal("Line-Block interaction");
    }

    #endregion
    #region Private members

    private static void MigrateTo(SqliteTestDatabase db, string? target)
    {
        using var context = PuzzleDatabase.Open(db.Path);
        context.GetService<IMigrator>().Migrate(target);
    }

    private static Puzzle AddPuzzle(SqliteTestDatabase db, string seed)
    {
        string type = db.SeedType();
        var puzzle = new Puzzle
        {
            PublicId = seed.PadRight(16, '0'),
            ContentHash = seed.PadRight(64, '0'),
            PuzzleTypeId = type,
            Givens = "103",
            Solution = "123",
            GivenCount = 2,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        db.Context.Puzzles.Add(puzzle);
        db.Context.SaveChanges();

        return puzzle;
    }

    /// <summary>
    /// A rating row, written in SQL that names only the columns the table had at
    /// <see cref="Previous"/>. Written through the model it would name every column the model has
    /// today, and a schema rolled back to before one of them was added has nowhere to put it.
    /// </summary>
    private static void AddRating(SqliteTestDatabase db, Puzzle puzzle, string hash,
        Dictionary<string, int> counts)
    {
        using var context = PuzzleDatabase.Open(db.Path);
        string json = System.Text.Json.JsonSerializer.Serialize(counts);
        string ratedAt = DateTimeOffset.UtcNow.ToString("O");

        context.Database.ExecuteSql($"""
            INSERT INTO Rating (PuzzleId, EngineVersion, CatalogueHash, MetricsVersion, Solved, Level,
                                MaxLevel, MaxScore, TotalScore, DeductionCount, TechniqueCount,
                                LongestEliminationRun, FirstMoveScore, FirstPlacementScore,
                                BacktrackCount, StepCount, StrategyCounts, ElapsedMs, RatedAt)
            VALUES ({puzzle.Id}, '1.0.0', {hash}, 0, 1, 'Undefined', 'Undefined', 0, 0, 0, 0, 0, 0, 0,
                    0, 0, {json}, 0, {ratedAt})
            """);
    }

    #endregion
}
