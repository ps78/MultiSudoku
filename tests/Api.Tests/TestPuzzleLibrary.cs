using SudokuLib.Data;
using SudokuLib.Data.Import;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// A small store built the way the real one is: migrate, seed the catalogue, import a slice of the
/// bundled corpora, rate a few of them.
/// <para>
/// The OpenSudoku set is imported first on purpose. Rating works through the queue in id order, and
/// a 5-cross human solve takes seconds to half a minute — so the puzzles that get rated here are
/// 9x9s, and the cross puzzles are present to prove the 369-cell path without being measured.
/// </para>
/// </summary>
public class PuzzleLibraryFixture : IDisposable
{
    private readonly string _path;

    public PuzzleLibraryFixture()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-api-{Guid.NewGuid():N}.db");

        Context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(Context);
        CatalogueSeed.ApplyAsync(Context).GetAwaiter().GetResult();

        new OpenSudokuImporter().ImportAsync(Context, limit: 10).GetAwaiter().GetResult();
        new CrossPuzzleImporter().ImportAsync(Context, limit: 3).GetAwaiter().GetResult();

        CatalogueHash = TechniqueMapper.CatalogueHash();
        RatedCount = new PuzzleAnalyser(Context, CatalogueHash)
            .AnalyseAsync(limit: 3).GetAwaiter().GetResult().Rated;

        Library = new PuzzleLibrary(Context, Catalog);
    }

    public GeometryCatalog Catalog { get; } = new();

    public PuzzleDbContext Context { get; }

    public PuzzleLibrary Library { get; }

    public string CatalogueHash { get; }

    /// <summary>How many puzzles the fixture rated. Zero when no corpus was present.</summary>
    public int RatedCount { get; }

    /// <summary>True when the bundled corpora were there to import.</summary>
    public bool HasPuzzles => Context.Puzzles.Any();

    public void Dispose()
    {
        Context.Dispose();
        PuzzleDatabase.ReleaseConnections(_path);

        foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            try
            {
                if (File.Exists(file))
                    File.Delete(file);
            }
            catch (IOException)
            {
                // a leaked handle should not fail a test run
            }
        }
    }
}

/// <summary>
/// The read path over the store.
/// <para>
/// What this class used to assert is worth remembering: that listing a collection did not build four
/// hundred <c>Sudoku</c> objects, and that fetching the n-th puzzle did not cost n. Both were
/// consequences of a library that read files and counted by parsing them. A database answers a count
/// with a count, so those tests are gone rather than ported — the shape they guarded against cannot
/// be written any more.
/// </para>
/// </summary>
public class TestPuzzleLibrary(PuzzleLibraryFixture fixture) : IClassFixture<PuzzleLibraryFixture>
{
    #region Collections

    [Fact]
    public async Task TestCollectionsReportWhatTheyHold()
    {
        var collections = await fixture.Library.GetCollectionsAsync();

        if (!fixture.HasPuzzles)
            return;   // the bundled corpora are not in this checkout

        collections.Should().NotBeEmpty();
        collections.Select(c => c.Id).Should().Contain("cross5");

        // a collection either holds puzzles or does not; there is no longer a third state for
        // "the files are missing", because a collection is not a folder
        collections.Where(c => c.Count > 0).Should().NotBeEmpty();
        collections.Should().NotContain(c => c.Count < 0);
    }

    [Fact]
    public async Task TestTheGeneratedCrossCollectionIsTheUsersToChange()
    {
        var collections = await fixture.Library.GetCollectionsAsync();

        if (!fixture.HasPuzzles) return;

        // The one importer-filled collection that is: these eighteen are files in this repository
        // rather than a corpus that gets refreshed, so nothing is waiting to undo a delete of it.
        collections.Single(c => c.Id == "cross5").Editable.Should().BeTrue();

        // and the rest still are not, which is what makes that a decision rather than the flag
        // having quietly stopped meaning anything
        collections.Where(c => c.Id != "cross5" && c.Count > 0)
            .Should().OnlyContain(c => !c.Editable);
    }

    #endregion
    #region Listing

    [Fact]
    public async Task TestPuzzlesAreListedWithTheirIdentity()
    {
        if (!fixture.HasPuzzles) return;

        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(CollectionId: "cross5"));

        page.Puzzles.Should().NotBeEmpty();
        page.Total.Should().Be(page.Puzzles.Count);

        // the id is the puzzle's own, not its position: nothing here is an index
        page.Puzzles.Select(p => p.Id).Should().OnlyHaveUniqueItems();
        page.Puzzles.Should().NotContain(p => p.Id.Length != 16);
        page.Puzzles.Should().OnlyContain(p => p.GeometryId == "cross5-9x9");
    }

    [Fact]
    public async Task TestEveryListedPuzzleNamesAGeometryTheCatalogueCanBuild()
    {
        if (!fixture.HasPuzzles) return;

        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(PageSize: 100));

        page.Puzzles.Should().NotBeEmpty();
        page.Puzzles.Should().OnlyContain(p => fixture.Catalog.Contains(p.GeometryId));
    }

    [Fact]
    public async Task TestPagingIsStableAndTheTotalIgnoresIt()
    {
        if (!fixture.HasPuzzles) return;

        var first = await fixture.Library.ListAsync(new PuzzleFilterDto(PageSize: 2, Page: 1));
        var second = await fixture.Library.ListAsync(new PuzzleFilterDto(PageSize: 2, Page: 2));

        first.Puzzles.Should().HaveCount(2);
        second.Puzzles.Should().HaveCount(2);
        second.Puzzles.Select(p => p.Id).Should().NotIntersectWith(first.Puzzles.Select(p => p.Id));

        // the count is of matches, not of the page
        first.Total.Should().Be(second.Total).And.BeGreaterThan(2);
    }

    [Fact]
    public async Task TestAnEmptyCollectionListsNothingRatherThanThrowing()
    {
        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(CollectionId: "no-such-collection"));

        page.Puzzles.Should().BeEmpty();
        page.Total.Should().Be(0);
    }

    [Fact]
    public async Task TestFilteringByTypeNarrowsTheListing()
    {
        if (!fixture.HasPuzzles) return;

        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(PuzzleTypeId: "cross5-9x9"));

        page.Puzzles.Should().NotBeEmpty();
        page.Puzzles.Should().OnlyContain(p => p.PuzzleTypeId == "cross5-9x9");
    }

    #endregion
    #region Difficulty

    [Fact]
    public async Task TestARatedPuzzleReportsWhatWasMeasuredAndThatItIsCurrent()
    {
        if (fixture.RatedCount == 0) return;

        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(PageSize: 100));
        var rated = page.Puzzles.Where(p => p.Rating is not null).ToList();

        rated.Should().NotBeEmpty();
        rated.Should().OnlyContain(p => p.Rating!.Current);
        rated.Should().NotContain(p => string.IsNullOrEmpty(p.Rating!.Label));
    }

    [Fact]
    public async Task TestAnUnratedPuzzleStillCarriesWhatItsSourceClaimed()
    {
        if (!fixture.HasPuzzles) return;

        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(CollectionId: "cross5"));

        // the cross puzzles are imported with the label from their file name and deliberately not
        // rated by this fixture: the two are different things and the api keeps them apart
        page.Puzzles.Should().NotContain(p => p.SourceDifficulty == null);
        page.Puzzles.Should().OnlyContain(p => p.Rating == null);
    }

    [Fact]
    public async Task TestFilteringByDifficultyOnlyCountsTheCurrentCatalogue()
    {
        if (fixture.RatedCount == 0) return;

        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(PageSize: 100));
        var level = page.Puzzles.First(p => p.Rating is not null).Rating!.Level;

        var filtered = await fixture.Library.ListAsync(new PuzzleFilterDto(Difficulty: level));

        filtered.Puzzles.Should().NotBeEmpty();
        filtered.Puzzles.Should().OnlyContain(p => p.Rating!.Level == level);
    }

    [Fact]
    public async Task TestAskingForMachineFindsOnlyWhatTheHumanSolverCouldNotFinish()
    {
        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(Difficulty: "machine"));

        // an easy 9x9 corpus produces none of these, so this is phrased as "no counter-example"
        page.Puzzles.Should().NotContain(p => p.Rating!.Solved);
    }

    [Fact]
    public async Task TestAnUnknownDifficultyIsRejected()
    {
        var act = () => fixture.Library.ListAsync(new PuzzleFilterDto(Difficulty: "fiendish"));

        await act.Should().ThrowAsync<ArgumentException>();
    }

    #endregion
    #region Total score

    [Fact]
    public async Task TestFilteringByTotalScoreKeepsWhatIsInsideTheRange()
    {
        if (fixture.RatedCount == 0) return;

        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(PageSize: 100));
        var rated = page.Puzzles.First(p => p.Rating?.Metrics is not null);
        int score = rated.Rating!.Metrics!.TotalScore;

        var filtered = await fixture.Library.ListAsync(
            new PuzzleFilterDto(MinTotalScore: score, MaxTotalScore: score, PageSize: 100));

        filtered.Puzzles.Should().Contain(p => p.Id == rated.Id);
        filtered.Puzzles.Should().OnlyContain(p => p.Rating!.Metrics!.TotalScore == score);
    }

    [Fact]
    public async Task TestATotalScoreBoundLeavesOutWhatWasNeverMeasured()
    {
        if (!fixture.HasPuzzles) return;

        // the cross puzzles carry a claimed difficulty and no rating, so there is no score to be
        // above a floor of zero — a filter on a measurement cannot include the unmeasured
        var filtered = await fixture.Library.ListAsync(new PuzzleFilterDto(MinTotalScore: 0, PageSize: 100));

        filtered.Puzzles.Should().OnlyContain(p => p.Rating != null && p.Rating.Current);
        filtered.Total.Should().Be(fixture.RatedCount);
    }

    [Fact]
    public async Task TestATotalScoreRangeNothingCanBeInsideIsRejected()
    {
        var act = () => fixture.Library.ListAsync(
            new PuzzleFilterDto(MinTotalScore: 500, MaxTotalScore: 100));

        await act.Should().ThrowAsync<ArgumentException>();
    }

    #endregion
    #region One puzzle

    [Fact]
    public async Task TestAPuzzleIsFoundByItsOwnId()
    {
        if (!fixture.HasPuzzles) return;

        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(CollectionId: "cross5"));
        var puzzle = await fixture.Library.FindAsync(page.Puzzles[0].Id);

        puzzle.Should().NotBeNull();
        puzzle!.GeometryId.Should().Be("cross5-9x9");
        puzzle.Values.Should().HaveLength(369);
        puzzle.State.Should().Be("Open");
        puzzle.Givens.Should().NotBeEmpty();
        puzzle.Cells.Should().NotBeNull();
    }

    [Fact]
    public async Task TestASingleGridPuzzleComesBackWithItsCells()
    {
        if (!fixture.HasPuzzles) return;

        var page = await fixture.Library.ListAsync(new PuzzleFilterDto(PuzzleTypeId: "classic-9x9"));
        if (page.Puzzles.Count == 0) return;

        var puzzle = await fixture.Library.FindAsync(page.Puzzles[0].Id);

        puzzle.Should().NotBeNull();
        puzzle!.GeometryId.Should().Be("standard-9x9");
        puzzle.Values.Should().HaveLength(81);
        puzzle.Cells.Should().HaveCount(81);
    }

    [Fact]
    public async Task TestAnUnknownIdFindsNothingRatherThanThrowing()
    {
        // the endpoint turns this into a 404; an exception would be a 500
        (await fixture.Library.FindAsync("0000000000000000")).Should().BeNull();
    }

    [Fact]
    public async Task TestARandomPuzzleComesFromTheMatchesOnly()
    {
        if (!fixture.HasPuzzles) return;

        for (int attempt = 0; attempt < 10; attempt++)
        {
            var puzzle = await fixture.Library.RandomAsync(new PuzzleFilterDto(CollectionId: "cross5"));

            puzzle.Should().NotBeNull();
            puzzle!.GeometryId.Should().Be("cross5-9x9");
        }
    }

    [Fact]
    public async Task TestARandomPuzzleIsNullWhenNothingMatches()
    {
        (await fixture.Library.RandomAsync(new PuzzleFilterDto(CollectionId: "no-such-collection")))
            .Should().BeNull();
    }

    [Fact]
    public async Task TestARandomPuzzleNeverComesBackExcluded()
    {
        if (!fixture.HasPuzzles) return;

        // everything in the collection but one, which is then the only answer there is
        var all = await fixture.Library.ListAsync(new PuzzleFilterDto(CollectionId: "cross5", PageSize: 100));
        if (all.Puzzles.Count < 2) return;

        string wanted = all.Puzzles[^1].Id;
        var excluded = all.Puzzles.Select(p => p.Id).Where(id => id != wanted).ToList();

        for (int attempt = 0; attempt < 10; attempt++)
        {
            var puzzle = await fixture.Library.RandomAsync(
                new PuzzleFilterDto(CollectionId: "cross5", ExcludePuzzleIds: excluded));

            puzzle.Should().NotBeNull();
            puzzle!.Id.Should().Be(wanted);
        }
    }

    [Fact]
    public async Task TestARandomPuzzleIsNullWhenEverythingMatchingIsExcluded()
    {
        if (!fixture.HasPuzzles) return;

        // The case the screen has to have an answer for: a bag somebody has emptied. Nothing is
        // the honest answer, and drawing one anyway would be the bug this filter exists to stop.
        var all = await fixture.Library.ListAsync(new PuzzleFilterDto(CollectionId: "cross5", PageSize: 100));
        var everything = all.Puzzles.Select(p => p.Id).ToList();

        everything.Should().NotBeEmpty();

        (await fixture.Library.RandomAsync(
            new PuzzleFilterDto(CollectionId: "cross5", ExcludePuzzleIds: everything)))
            .Should().BeNull();
    }

    #endregion
    #region Values, for batch work

    [Fact]
    public async Task TestTheValuesOfACollectionComeBackWithTheirGeometry()
    {
        if (!fixture.HasPuzzles) return;

        var values = await fixture.Library.GetValuesAsync("cross5");

        values.Should().NotBeEmpty();
        values.Should().OnlyContain(v => v.GeometryId == "cross5-9x9" && v.Values.Length == 369);
        values.Select(v => v.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task TestTheValuesLimitIsRespected()
    {
        if (!fixture.HasPuzzles) return;

        (await fixture.Library.GetValuesAsync("cross5", 2)).Should().HaveCount(2);
    }

    #endregion
}
