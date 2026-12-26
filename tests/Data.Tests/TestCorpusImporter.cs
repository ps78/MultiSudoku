using SudokuLib.Data.Import;
using SudokuLib.Data.Seed;

namespace SudokuLib.Data.Tests;

/// <summary>
/// The behaviour every importer inherits, driven by a made-up corpus so that the awkward cases —
/// a duplicate inside one batch, a grid that turns up in two collections, clues that do not fit
/// their geometry — can actually be arranged.
/// </summary>
public class TestCorpusImporter
{
    private const string _type = "classic-9x9";

    #region Storing

    [Fact]
    public async Task TestCandidatesBecomePuzzlesWithProvenance()
    {
        using var db = await SeededDatabase();

        var report = await Import(db, [Candidate(1, "fake-a", difficulty: "hard", name: "first")]);

        report.Read.Should().Be(1);
        report.Added.Should().Be(1);

        var stored = db.NewContext().Puzzles.Single();
        stored.Name.Should().Be("first");
        stored.SourceDifficulty.Should().Be("hard");
        stored.SourceRef.Should().Be("ref-1");
        stored.SourceId.Should().NotBeNull();
    }

    [Fact]
    public async Task TestImportingTheSameCorpusTwiceAddsNothing()
    {
        using var db = await SeededDatabase();
        var candidates = new[] { Candidate(1, "fake-a"), Candidate(2, "fake-a") };

        await Import(db, candidates);
        var second = await Import(db, candidates);

        second.Added.Should().Be(0);
        second.AlreadyPresent.Should().Be(2);
        db.NewContext().Puzzles.Should().HaveCount(2);
    }

    [Fact]
    public async Task TestARepeatedGridInOneBatchIsStoredOnce()
    {
        using var db = await SeededDatabase();

        // two rows with one content hash is a failed insert, not a duplicate, so this has to be
        // caught before the batch is saved rather than by the unique index
        var report = await Import(db, [Candidate(1, "fake-a"), Candidate(1, "fake-a")]);

        report.Added.Should().Be(1);
        report.AlreadyPresent.Should().Be(1);
        db.NewContext().Puzzles.Should().ContainSingle();
    }

    [Fact]
    public async Task TestTheSameGridInTwoCollectionsIsOnePuzzleWithTwoMemberships()
    {
        using var db = await SeededDatabase();

        await Import(db, [Candidate(1, "fake-a"), Candidate(1, "fake-b")]);

        using var fresh = db.NewContext();
        fresh.Puzzles.Should().ContainSingle();
        fresh.CollectionPuzzles.Should().HaveCount(2);
    }

    [Fact]
    public async Task TestAMembershipIsNotAddedTwice()
    {
        using var db = await SeededDatabase();
        var candidates = new[] { Candidate(1, "fake-a") };

        await Import(db, candidates);
        await Import(db, candidates);

        db.NewContext().CollectionPuzzles.Should().ContainSingle();
    }

    [Fact]
    public async Task TestPuzzlesAreStoredAcrossBatchBoundaries()
    {
        using var db = await SeededDatabase();

        var candidates = Enumerable.Range(1, 25).Select(i => Candidate(i, "fake-a"));
        var report = await Import(db, candidates, batchSize: 10);

        report.Added.Should().Be(25);
        db.NewContext().Puzzles.Should().HaveCount(25);
    }

    #endregion
    #region Rejecting

    [Fact]
    public async Task TestCluesThatDoNotFitTheGeometryAreRejected()
    {
        using var db = await SeededDatabase();

        // 80 characters where the geometry has 81 cells. A value string of the wrong length does not
        // mean a slightly wrong puzzle, it means every cell after the mistake is a different cell.
        var candidate = new ImportCandidate(_type, new string('0', 80), "fake-a", SourceRef: "short");

        var report = await Import(db, [candidate]);

        report.Rejected.Should().Be(1);
        report.Added.Should().Be(0);
        db.NewContext().Puzzles.Should().BeEmpty();
    }

    [Fact]
    public async Task TestAnUnknownPuzzleTypeIsRejectedRatherThanStored()
    {
        using var db = await SeededDatabase();

        var candidate = new ImportCandidate("killer-9x9", new string('0', 81), "fake-a");

        var report = await Import(db, [candidate]);

        report.Rejected.Should().Be(1);
        db.NewContext().Puzzles.Should().BeEmpty();
    }

    [Fact]
    public async Task TestAnUnavailableCorpusIsReportedRatherThanThrown()
    {
        using var db = await SeededDatabase();

        var report = await new FakeImporter([], available: false).ImportAsync(db.Context);

        report.Available.Should().BeFalse();
        report.Read.Should().Be(0);
    }

    #endregion
    #region Limits and provenance

    [Fact]
    public async Task TestALimitStopsTheRead()
    {
        using var db = await SeededDatabase();

        var candidates = Enumerable.Range(1, 50).Select(i => Candidate(i, "fake-a"));
        var report = await Import(db, candidates, limit: 7);

        report.Read.Should().Be(7);
        report.Added.Should().Be(7);
    }

    [Fact]
    public async Task TestTheSourceAndCollectionsAreCreated()
    {
        using var db = await SeededDatabase();

        await Import(db, [Candidate(1, "fake-a")]);

        using var fresh = db.NewContext();
        fresh.Sources.Select(s => s.Name).Should().Equal("fake");
        fresh.Collections.Select(c => c.Id).Should().BeEquivalentTo(["fake-a", "fake-b"]);
        fresh.Sources.Single().ImportedAt.Should().NotBeNull();
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// A 9x9 with a single clue, in a different cell for each seed. Two candidates with the same
    /// seed are deliberately the same puzzle, which is what most of these tests are about — so the
    /// grids have to be genuinely distinct for different seeds, and something like "seed, then
    /// zeroes" is not: that makes 1 and 10 the same puzzle.
    /// </summary>
    private static ImportCandidate Candidate(
        int seed,
        string collectionId,
        string? difficulty = null,
        string? name = null)
    {
        var cells = new char[81];
        Array.Fill(cells, ValueStrings.Blank);
        cells[seed % 81] = '1';

        return new ImportCandidate(
            PuzzleTypeId: _type,
            Givens: new string(cells),
            CollectionId: collectionId,
            Name: name,
            SourceRef: $"ref-{seed}",
            SourceDifficulty: difficulty);
    }

    private static async Task<SqliteTestDatabase> SeededDatabase()
    {
        var db = new SqliteTestDatabase();
        await CatalogueSeed.ApplyAsync(db.Context);
        return db;
    }

    private static Task<ImportReport> Import(
        SqliteTestDatabase db,
        IEnumerable<ImportCandidate> candidates,
        int limit = -1,
        int batchSize = CorpusImporter.DefaultBatchSize) =>
        new FakeImporter(candidates).ImportAsync(db.Context, limit, batchSize);

    private class FakeImporter(IEnumerable<ImportCandidate> candidates, bool available = true) : CorpusImporter
    {
        public override string Id => "fake";

        public override string Description => "a corpus that exists only in this test";

        public override SourceInfo Source => new("fake", "https://example.invalid", "none");

        public override IReadOnlyList<CollectionInfo> Collections =>
        [
            new("fake-a", "Fake A"),
            new("fake-b", "Fake B")
        ];

        public override bool IsAvailable => available;

        protected override IEnumerable<ImportCandidate> Read(int limit) => Limited(candidates, limit);
    }

    #endregion
}
