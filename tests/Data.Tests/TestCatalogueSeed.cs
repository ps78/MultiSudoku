using SudokuLib.Data.Seed;

namespace SudokuLib.Data.Tests;

public class TestCatalogueSeed
{
    [Fact]
    public async Task TestSeedingWritesEveryBuiltInGeometryAndType()
    {
        using var db = new SqliteTestDatabase();

        int added = await CatalogueSeed.ApplyAsync(db.Context);

        added.Should().Be(
            CatalogueSeed.GeometryIds.Count +
            CatalogueSeed.PuzzleTypeIds.Count);

        using var fresh = db.NewContext();
        fresh.Geometries.Select(g => g.Id).Should().BeEquivalentTo(CatalogueSeed.GeometryIds);
        fresh.PuzzleTypes.Select(t => t.Id).Should().BeEquivalentTo(CatalogueSeed.PuzzleTypeIds);
    }

    [Fact]
    public async Task TestSeedingTwiceAddsNothing()
    {
        using var db = new SqliteTestDatabase();

        await CatalogueSeed.ApplyAsync(db.Context);
        int added = await CatalogueSeed.ApplyAsync(db.Context);

        // it runs on every start in the deployed host, so this is the property that matters most
        added.Should().Be(0);
    }

    [Fact]
    public async Task TestEverySeededTypePointsAtASeededGeometry()
    {
        using var db = new SqliteTestDatabase();
        await CatalogueSeed.ApplyAsync(db.Context);

        using var fresh = db.NewContext();
        var orphans = fresh.PuzzleTypes
            .Where(t => !fresh.Geometries.Any(g => g.Id == t.GeometryId))
            .Select(t => t.Id)
            .ToList();

        orphans.Should().BeEmpty();
    }

    [Fact]
    public async Task TestTheSummaryColumnsAreFilledIn()
    {
        using var db = new SqliteTestDatabase();
        await CatalogueSeed.ApplyAsync(db.Context);

        var cross = db.NewContext().Geometries.Single(g => g.Id == "cross5-9x9");

        cross.Size.Should().Be(9);
        cross.CellCount.Should().Be(369);
        cross.GridCount.Should().Be(5);
        cross.ExtentRows.Should().Be(21);
        cross.ExtentCols.Should().Be(21);
        cross.StructureHash.Should().NotBeEmpty();
    }

    [Fact]
    public async Task TestSeedingLeavesARowThatIsAlreadyThereExactlyAsItIs()
    {
        // This seed is what a store *starts* with, not what every start asserts. The shape editor
        // can rename a built-in and — while nothing is laid out on it — rearrange one, and writing
        // this list back over the row on every start is how both of those used to be undone by
        // morning.
        //
        // What it gives up is worth naming, because this test used to pin the opposite: a summary
        // that has gone stale is no longer repaired here, and a change to the built-in recipes
        // needs a migration to reach a database that already has the rows.
        using var db = new SqliteTestDatabase();
        await CatalogueSeed.ApplyAsync(db.Context);

        var geometry = db.Context.Geometries.Single(g => g.Id == "standard-9x9");
        geometry.Name = "Daily nine";
        geometry.Abbreviation = "D9";
        geometry.CellCount = 0;
        geometry.StructureHash = "deliberate";
        await db.Context.SaveChangesAsync();

        int added = await CatalogueSeed.ApplyAsync(db.Context);

        added.Should().Be(0, "nothing was missing");

        var after = db.NewContext().Geometries.Single(g => g.Id == "standard-9x9");
        after.Name.Should().Be("Daily nine");
        after.Abbreviation.Should().Be("D9");
        after.CellCount.Should().Be(0);
        after.StructureHash.Should().Be("deliberate");
    }

    [Fact]
    public async Task TestSeedingStillPutsBackABuiltInThatIsMissing()
    {
        // How a fresh database gets its shapes at all — and, as a consequence, why deleting a
        // built-in does not stick: telling "removed on purpose" from "never had it" would take a
        // column that says so.
        using var db = new SqliteTestDatabase();
        await CatalogueSeed.ApplyAsync(db.Context);

        db.Context.PuzzleTypes.RemoveRange(db.Context.PuzzleTypes.Where(t => t.GeometryId == "standard-4x4"));
        db.Context.Geometries.Remove(db.Context.Geometries.Single(g => g.Id == "standard-4x4"));
        await db.Context.SaveChangesAsync();

        await CatalogueSeed.ApplyAsync(db.Context);

        db.NewContext().Geometries.Any(g => g.Id == "standard-4x4").Should().BeTrue();
    }

    [Fact]
    public async Task TestTheCorpusSeedDoesNotWritePlayers()
    {
        using var corpus = new SqliteTestDatabase();

        await CatalogueSeed.ApplyAsync(corpus.Context);

        // the two stores are separate files with separate schemas: there is no Player table in the
        // corpus for a stray seed to write into, and this is what says so out loud
        var tables = corpus.Context.Database
            .SqlQuery<string>($"SELECT name FROM sqlite_master WHERE type = 'table'")
            .ToList();

        tables.Should().NotContain("Player").And.NotContain("PlayerResult");
    }
}
