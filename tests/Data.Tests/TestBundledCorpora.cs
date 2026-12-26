using SudokuLib.Data.Import;
using SudokuLib.Data.Seed;

namespace SudokuLib.Data.Tests;

/// <summary>
/// The concrete importers, against the corpora that actually ship with the repository.
/// <para>
/// This is the test that decides whether the data model was right: if the files in
/// <c>Resources</c> cannot be read into these tables without a schema change, the design in
/// <c>docs/persistence-plan.md</c> is wrong and better found out here.
/// </para>
/// <para>
/// Every case tolerates its corpus being missing, in the same way the rest of the repository does:
/// the players-forum set is not committed, and a fresh clone has three of the four.
/// </para>
/// </summary>
public class TestBundledCorpora
{
    [Fact]
    public async Task TestTheCrossPuzzlesImportWithTheirFileNameLabels()
    {
        using var db = await SeededDatabase();
        var importer = new CrossPuzzleImporter();

        var report = await importer.ImportAsync(db.Context);
        if (!report.Available)
            return;

        report.Rejected.Should().Be(0);
        report.Added.Should().Be(report.Read);

        using var fresh = db.NewContext();
        var puzzles = fresh.Puzzles.Where(p => p.PuzzleTypeId == "cross5-9x9").ToList();

        puzzles.Should().NotBeEmpty();
        puzzles.Should().OnlyContain(p => p.Givens.Length == 369);

        // the label the file name carries is kept as what the source claimed, never as a rating:
        // importing measures nothing, so the corpus arrives with its claims and no ratings at all
        puzzles.Should().NotContain(p => p.SourceDifficulty == null);
        fresh.Ratings.Should().BeEmpty();
    }

    [Fact]
    public async Task TestTheOpenSudokuSetsImportIntoOneCollectionEach()
    {
        using var db = await SeededDatabase();
        var importer = new OpenSudokuImporter();

        var report = await importer.ImportAsync(db.Context);
        if (!report.Available)
            return;

        report.Rejected.Should().Be(0);

        using var fresh = db.NewContext();
        var collections = fresh.Collections
            .Where(c => c.Id.StartsWith("opensudoku-"))
            .Select(c => new { c.Id, Count = c.Puzzles.Count })
            .ToList();

        collections.Should().HaveCount(4);
        collections.Should().NotContain(c => c.Count == 0);

        // the corpus's own idea of difficulty is kept, and kept apart from a rating
        fresh.Puzzles.Should().NotContain(p => p.SourceRef != null &&
                                               p.SourceRef.Contains("opensudoku") &&
                                               p.SourceDifficulty == null);
    }

    [Fact]
    public async Task TestTheTop1465Imports()
    {
        using var db = await SeededDatabase();

        var report = await new MagicTourImporter().ImportAsync(db.Context, limit: 50);
        if (!report.Available)
            return;

        report.Read.Should().Be(50);
        report.Rejected.Should().Be(0);

        db.NewContext().Puzzles.Should().OnlyContain(p => p.Givens.Length == 81);
    }

    [Fact]
    public async Task TestThePlayersForumCorpusImportsItsRatingsWhenItIsThere()
    {
        using var db = await SeededDatabase();
        var importer = new PlayersForumImporter();

        var report = await importer.ImportAsync(db.Context, limit: 25);

        if (!report.Available)
        {
            // 238 MB and deliberately not committed, so this is the normal state on a fresh clone
            report.Read.Should().Be(0);
            return;
        }

        report.Read.Should().Be(25);
        report.Rejected.Should().Be(0);

        // the Sudoku Explainer rating the corpus carries is what makes it worth having
        db.NewContext().Puzzles.Should().NotContain(p => p.SourceDifficulty == null);
    }

    [Fact]
    public async Task TestEveryBundledCorpusAgreesWithTheGeometryItClaims()
    {
        using var db = await SeededDatabase();

        // nothing rejected across every corpus means every clue string had one character per cell of
        // the geometry its puzzle type points at — the model's central claim about stored puzzles
        var reports = await CorpusCatalogue.ImportAsync(db.Context, CorpusCatalogue.Default, limit: 40);

        reports.Should().NotContain(r => r.Rejected > 0);
        reports.Where(r => r.Available).Should().NotBeEmpty();
    }

    [Fact]
    public async Task TestReimportingEveryCorpusChangesNothing()
    {
        using var db = await SeededDatabase();

        await CorpusCatalogue.ImportAsync(db.Context, CorpusCatalogue.Default, limit: 40);
        int afterFirst = db.NewContext().Puzzles.Count();

        var second = await CorpusCatalogue.ImportAsync(db.Context, CorpusCatalogue.Default, limit: 40);

        second.Should().NotContain(r => r.Added > 0);
        db.NewContext().Puzzles.Count().Should().Be(afterFirst);
    }

    #region Private and protected members

    private static async Task<SqliteTestDatabase> SeededDatabase()
    {
        var db = new SqliteTestDatabase();
        await CatalogueSeed.ApplyAsync(db.Context);
        return db;
    }

    #endregion
}
