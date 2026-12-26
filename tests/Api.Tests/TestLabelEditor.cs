using SudokuLib.Data;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Naming a collection a run of dates at a time, and taking the names off again.
/// <para>
/// The two halves are scoped differently on purpose and that is most of what is worth pinning: the
/// naming takes a whole collection and only fills in the gaps, so that a series is a series; the
/// clearing takes whatever the listing is showing, so that undoing is an act of correction. A test
/// that let either drift into the other's shape would be a collection numbered in a way nothing
/// could read afterwards.
/// </para>
/// </summary>
public class TestLabelEditor : IDisposable
{
    #region Fields

    /// <summary>A 9x9 that falls to singles. These tests are about the column, not the solve.</summary>
    private const string _easy =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    private const string _collection = "series";

    private readonly string _path;
    private readonly PuzzleDbContext _context;
    private readonly LibraryEditor _editor;
    private readonly LabelEditor _labels;
    private readonly PuzzleLibrary _library;

    public TestLabelEditor()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-labels-{Guid.NewGuid():N}.db");

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        var catalog = new GeometryCatalog();

        _editor = new LibraryEditor(_context, new PuzzleService(catalog, new SolverPool(catalog)));
        _library = new PuzzleLibrary(_context, catalog);
        _labels = new LabelEditor(_context, _library);

        _editor.CreateCollectionAsync(new CollectionRequestDto("Series")).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _context.Dispose();
        PuzzleDatabase.ReleaseConnections(_path);

        foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (IOException)
            {
                // a leaked handle should not fail a test run
            }
        }
    }

    #endregion
    #region What a scheme spells

    [Theory]
    [InlineData(LabelSeriesDto.Daily, 0, "2026-03-14")]
    [InlineData(LabelSeriesDto.Daily, 1, "2026-03-15")]
    [InlineData(LabelSeriesDto.Daily, 20, "2026-04-03")]
    [InlineData(LabelSeriesDto.Weekly, 1, "2026-03-21")]
    [InlineData(LabelSeriesDto.Weekly, 3, "2026-04-04")]
    [InlineData(LabelSeriesDto.Monthly, 0, "2026 March")]
    [InlineData(LabelSeriesDto.Monthly, 1, "2026 April")]
    [InlineData(LabelSeriesDto.Monthly, 11, "2027 February")]
    public void TestWhatEachSchemeSpells(LabelSeriesDto scheme, int index, string expected) =>
        LabelEditor.LabelFor(scheme, new DateOnly(2026, 3, 14), index).Should().Be(expected);

    [Fact]
    public void TestAMonthIsSpelledTheSameWhateverTheServersLocaleIs()
    {
        // Invariant rather than current: the label is stored, and a store whose months are in
        // whatever language the machine was set to is a store nobody else can read.
        var previous = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");

        try
        {
            LabelEditor.LabelFor(LabelSeriesDto.Monthly, new DateOnly(2026, 5, 1), 0)
                .Should().Be("2026 May");
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    #endregion
    #region Naming a collection

    [Fact]
    public async Task TestTheUnnamedGetTheDatesInStoredOrder()
    {
        await StoreAsync(3);

        var applied = await _labels.ApplySeriesAsync(
            _collection, new LabelSeriesRequestDto("daily", new DateOnly(2026, 1, 30)));

        applied.Changed.Should().Be(3);
        applied.First.Should().Be("2026-01-30");
        applied.Last.Should().Be("2026-02-01");

        (await LabelsAsync()).Should().Equal("2026-01-30", "2026-01-31", "2026-02-01");
    }

    [Fact]
    public async Task TestADateIsSpentOnOnePuzzleOfEachDifficulty()
    {
        // What a day of a puzzle set is: the same date offered at every level, so whoever opens it
        // picks how hard a time they want. Five puzzles over three levels is two dates, not five.
        var ids = await StoreAsync(5);
        await RateAsync(ids[0], SolverStrategyLevel.Beginner);
        await RateAsync(ids[1], SolverStrategyLevel.Expert);
        await RateAsync(ids[2], SolverStrategyLevel.Advanced);
        await RateAsync(ids[3], SolverStrategyLevel.Beginner);
        await RateAsync(ids[4], SolverStrategyLevel.Advanced);

        var applied = await _labels.ApplySeriesAsync(
            _collection, new LabelSeriesRequestDto("daily", new DateOnly(2026, 5, 1)));

        applied.Changed.Should().Be(5, "every one of them is named");
        applied.First.Should().Be("2026-05-01");
        applied.Last.Should().Be("2026-05-02", "three levels deep, five puzzles is two days");

        // the first day carries one of each, the second only the two levels that had a second
        (await LabelOfAsync(ids[0])).Should().Be("2026-05-01", "first beginner");
        (await LabelOfAsync(ids[1])).Should().Be("2026-05-01", "the only expert");
        (await LabelOfAsync(ids[2])).Should().Be("2026-05-01", "first advanced");
        (await LabelOfAsync(ids[3])).Should().Be("2026-05-02", "second beginner");
        (await LabelOfAsync(ids[4])).Should().Be("2026-05-02", "second advanced");
    }

    [Fact]
    public async Task TestALevelThatRunsOutLeavesTheLaterDatesShorter()
    {
        // "One of each difficulty, if available": the level with fewer puzzles stops appearing, and
        // nothing is pulled across to fill the gap — a Tuesday with no expert is a Tuesday with no
        // expert, not a Tuesday with two beginners.
        var ids = await StoreAsync(4);
        await RateAsync(ids[0], SolverStrategyLevel.Beginner);
        await RateAsync(ids[1], SolverStrategyLevel.Beginner);
        await RateAsync(ids[2], SolverStrategyLevel.Beginner);
        await RateAsync(ids[3], SolverStrategyLevel.Expert);

        await _labels.ApplySeriesAsync(
            _collection, new LabelSeriesRequestDto("daily", new DateOnly(2026, 5, 1)));

        (await LabelsAsync()).Should().BeEquivalentTo(
            ["2026-05-01", "2026-05-01", "2026-05-02", "2026-05-03"]);
    }

    [Fact]
    public async Task TestThePuzzlesNothingHasRatedAreADifficultyOfTheirOwn()
    {
        // They are still puzzles somebody wants a date on. Naming most of a collection and silently
        // skipping the rest would be the one outcome nobody could act on.
        var ids = await StoreAsync(3);
        await RateAsync(ids[0], SolverStrategyLevel.Beginner);

        var applied = await _labels.ApplySeriesAsync(
            _collection, new LabelSeriesRequestDto("daily", new DateOnly(2026, 5, 1)));

        applied.Changed.Should().Be(3);

        (await LabelOfAsync(ids[0])).Should().Be("2026-05-01", "the only rated one");
        (await LabelOfAsync(ids[1])).Should().Be("2026-05-01", "first of the unrated");
        (await LabelOfAsync(ids[2])).Should().Be("2026-05-02", "second of the unrated");
    }

    [Fact]
    public async Task TestASolveThatDidNotFinishIsItsOwnDifficulty()
    {
        // `machine` is what a listing calls those, and it is a thing to want a puzzle of — so it
        // takes a place in the day like any level does.
        var ids = await StoreAsync(2);
        await RateAsync(ids[0], SolverStrategyLevel.Expert);
        await RateAsync(ids[1], SolverStrategyLevel.Expert, solved: false);

        await _labels.ApplySeriesAsync(
            _collection, new LabelSeriesRequestDto("daily", new DateOnly(2026, 5, 1)));

        (await LabelOfAsync(ids[0])).Should().Be("2026-05-01");
        (await LabelOfAsync(ids[1])).Should().Be("2026-05-01", "one expert and one machine is one day");
    }

    [Fact]
    public async Task TestAPuzzleSomebodyHasAlreadyNamedIsLeftAlone()
    {
        // Filling in gaps rather than renumbering: a name somebody typed is not a slot in a series,
        // and overwriting it would be the one thing this cannot be undone from.
        var ids = await StoreAsync(3);
        await _editor.SetLabelAsync(ids[1], new PuzzleLabelRequestDto("the good one"));

        var applied = await _labels.ApplySeriesAsync(
            _collection, new LabelSeriesRequestDto("weekly", new DateOnly(2026, 1, 5)));

        applied.Changed.Should().Be(2);

        // the dates skip over the named one and carry on, rather than starting again after it
        (await LabelsAsync()).Should().Equal("2026-01-05", "the good one", "2026-01-12");
    }

    [Fact]
    public async Task TestNamingACollectionWithNothingLeftToNameChangesNothing()
    {
        await StoreAsync(2);
        await _labels.ApplySeriesAsync(_collection, new LabelSeriesRequestDto("daily", new DateOnly(2026, 1, 1)));

        var again = await _labels.ApplySeriesAsync(
            _collection, new LabelSeriesRequestDto("daily", new DateOnly(2030, 1, 1)));

        again.Changed.Should().Be(0);
        again.First.Should().BeNull();
        (await LabelsAsync()).Should().Equal("2026-01-01", "2026-01-02");
    }

    [Fact]
    public async Task TestAWordThatIsNotASchemeIsRefused()
    {
        await StoreAsync(1);

        var apply = () => _labels.ApplySeriesAsync(
            _collection, new LabelSeriesRequestDto("fortnightly", new DateOnly(2026, 1, 1)));

        await apply.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestACollectionThatIsNotThereIsSaidToBeMissing()
    {
        // rather than answering "nothing to do", which is what an empty match set on its own would
        // have said about a name nobody has ever used
        var apply = () => _labels.ApplySeriesAsync(
            "no-such-collection", new LabelSeriesRequestDto("daily", new DateOnly(2026, 1, 1)));

        await apply.Should().ThrowAsync<KeyNotFoundException>();
    }

    #endregion
    #region Clearing

    [Fact]
    public async Task TestClearingTakesTheNamesOffWhatTheFilterMatches()
    {
        await StoreAsync(3);
        await _labels.ApplySeriesAsync(_collection, new LabelSeriesRequestDto("daily", new DateOnly(2026, 1, 1)));

        var cleared = await _labels.ClearAsync(new PuzzleFilterDto(CollectionId: _collection));

        cleared.Changed.Should().Be(3);
        (await LabelsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task TestAFilterThatReachesNothingClearsNothing()
    {
        // The shape filter is the cheapest one to be sure about: these are 9x9s, so asking about
        // 4x4s is asking about none of them, and the labels have to survive it.
        await StoreAsync(2);
        await _labels.ApplySeriesAsync(_collection, new LabelSeriesRequestDto("daily", new DateOnly(2026, 1, 1)));

        var cleared = await _labels.ClearAsync(
            new PuzzleFilterDto(CollectionId: _collection, GeometryId: "standard-4x4"));

        cleared.Changed.Should().Be(0);
        (await LabelsAsync()).Should().HaveCount(2);
    }

    [Fact]
    public async Task TestWhatIsCountedIsTheNamesThatWentRatherThanTheRowsLookedAt()
    {
        var ids = await StoreAsync(3);
        await _editor.SetLabelAsync(ids[0], new PuzzleLabelRequestDto("named"));

        var cleared = await _labels.ClearAsync(new PuzzleFilterDto(CollectionId: _collection));

        cleared.Changed.Should().Be(1, "two of the three never had a label to lose");
        (await LabelsAsync()).Should().BeEmpty();
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// <paramref name="count"/> distinct 9x9s in one collection, in a known order. Distinct because
    /// identity is the content, so storing the same grid twice is one row.
    /// </summary>
    private async Task<IReadOnlyList<string>> StoreAsync(int count)
    {
        var ids = new List<string>();

        // The positions that hold a clue. Blanking the i-th of those is what makes each puzzle a
        // different grid; blanking the i-th *character* does not, because most of them are already
        // blank and two such "changes" produce the same grid — which is one row, not two.
        int[] givens = [.. Enumerable.Range(0, _easy.Length).Where(i => _easy[i] != '0')];

        for (int i = 0; i < count; i++)
        {
            string values = _easy.Remove(givens[i], 1).Insert(givens[i], "0");

            var saved = await _editor.SavePuzzleAsync(
                _collection, new SavePuzzleRequestDto("standard-9x9", values));

            ids.Add(saved.Id);
        }

        return ids;
    }

    /// <summary>
    /// Gives a stored puzzle a rating from the current catalogue, so that "one of each difficulty"
    /// has difficulties to work with. Written straight to the table: what the solve actually cost
    /// is not what these tests are about, only what level it is filed under.
    /// </summary>
    private async Task RateAsync(string publicId, SolverStrategyLevel level, bool solved = true)
    {
        var puzzle = _context.Puzzles.Single(p => p.PublicId == publicId);

        await new Data.Repositories.PuzzleRepository(_context).SaveRatingAsync(new Data.Entities.Rating
        {
            PuzzleId = puzzle.Id,
            EngineVersion = "test",
            CatalogueHash = TechniqueMapper.CatalogueHash(),
            MetricsVersion = Data.Entities.Rating.CurrentMetricsVersion,
            Solved = solved,
            Level = level,
            MaxLevel = level,
            RatedAt = DateTimeOffset.UtcNow
        });
    }

    /// <summary>What one puzzle is called, or null when nothing has named it.</summary>
    private async Task<string?> LabelOfAsync(string publicId) =>
        (await _library.FindAsync(publicId))?.Label;

    /// <summary>The labels in the collection, in stored order, with the unnamed left out.</summary>
    private async Task<IReadOnlyList<string>> LabelsAsync()
    {
        var page = await _library.ListAsync(
            new PuzzleFilterDto(CollectionId: _collection, Sort: "id"));

        return [.. page.Puzzles.Select(p => p.Label).Where(l => l is not null).Select(l => l!)];
    }

    #endregion
}
