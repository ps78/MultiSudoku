using SudokuLib.Data;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Reading a named collection back: which names are in it, what is available under each, and
/// fetching one of them.
/// <para>
/// The other end of <see cref="TestLabelEditor"/>. Naming a collection a run of dates exists so
/// that a client can offer "the challenge of a day you pick, at a difficulty you pick", and that
/// needs two things to be true at once: the days have to be discoverable without guessing at a
/// calendar, and a day has to report only the difficulties it can actually serve. A screen built
/// from an index that got either wrong offers a tap that answers nothing.
/// </para>
/// <para>
/// Its own store rather than <see cref="PuzzleLibraryFixture"/>'s, because every test here writes
/// labels and ratings, and a fixture shared by a class is not a thing to mutate.
/// </para>
/// </summary>
public class TestCollectionLabels : IDisposable
{
    #region Fields

    /// <summary>A 9x9 that falls to singles. These tests are about the column, not the solve.</summary>
    private const string _easy =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    private const string _collection = "daily";

    private readonly string _path;
    private readonly PuzzleDbContext _context;
    private readonly LibraryEditor _editor;
    private readonly PuzzleLibrary _library;

    #endregion
    #region Constructors

    public TestCollectionLabels()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-index-{Guid.NewGuid():N}.db");

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        var catalog = new GeometryCatalog();

        _editor = new LibraryEditor(_context, new PuzzleService(catalog, new SolverPool(catalog)));
        _library = new PuzzleLibrary(_context, catalog);

        _editor.CreateCollectionAsync(new CollectionRequestDto("Daily", Id: _collection))
            .GetAwaiter().GetResult();
    }

    #endregion
    #region Interface implementation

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

        GC.SuppressFinalize(this);
    }

    #endregion
    #region The index

    [Fact]
    public async Task TestEachNameReportsWhatIsAvailableUnderIt()
    {
        var ids = await StoreAsync(4);
        await NameAsync(ids[0], "2026-05-01");
        await NameAsync(ids[1], "2026-05-01");
        await NameAsync(ids[2], "2026-05-02");
        await NameAsync(ids[3], "2026-05-02");
        await RateAsync(ids[0], SolverStrategyLevel.Beginner);
        await RateAsync(ids[1], SolverStrategyLevel.Expert);
        await RateAsync(ids[2], SolverStrategyLevel.Advanced);
        await RateAsync(ids[3], SolverStrategyLevel.Advanced);

        var index = await _library.GetLabelsAsync(_collection);

        index.Select(row => row.Label).Should().Equal("2026-05-01", "2026-05-02");
        index[0].Count.Should().Be(2);
        index[0].Difficulties.Should().Equal("beginner", "expert");

        // Two puzzles, one difficulty: the index says what can be asked for, not how many rows
        // there are behind it.
        index[1].Count.Should().Be(2);
        index[1].Difficulties.Should().Equal("advanced");
    }

    [Fact]
    public async Task TestTheDifficultiesComeBackEasiestFirst()
    {
        var ids = await StoreAsync(4);
        foreach (string id in ids)
            await NameAsync(id, "2026-05-01");

        // deliberately stored hardest first, so an index that merely echoed insertion order or
        // sorted the words alphabetically would be caught
        await RateAsync(ids[0], SolverStrategyLevel.Expert);
        await RateAsync(ids[1], SolverStrategyLevel.Intermediate);
        await RateAsync(ids[2], SolverStrategyLevel.Advanced);
        await RateAsync(ids[3], SolverStrategyLevel.Beginner);

        var index = await _library.GetLabelsAsync(_collection);

        index.Single().Difficulties
            .Should().Equal("beginner", "intermediate", "advanced", "expert");
    }

    [Fact]
    public async Task TestASolveThatDidNotFinishIsOfferedAsMachine()
    {
        // Not as whatever level the deductions it managed were filed at: that is how far the
        // catalogue got rather than how hard the puzzle is, and it is the word the filter takes.
        var ids = await StoreAsync(2);
        await NameAsync(ids[0], "2026-05-01");
        await NameAsync(ids[1], "2026-05-01");
        await RateAsync(ids[0], SolverStrategyLevel.Beginner);
        await RateAsync(ids[1], SolverStrategyLevel.Expert, solved: false);

        var index = await _library.GetLabelsAsync(_collection);

        index.Single().Difficulties.Should().Equal("beginner", "machine");
    }

    [Fact]
    public async Task TestAPuzzleNothingHasMeasuredCountsAndOffersNothing()
    {
        // It is in the collection, so it is in the count; but the difficulty filter only reaches a
        // current rating, so offering a word for it would offer a tap that comes back empty.
        var ids = await StoreAsync(2);
        await NameAsync(ids[0], "2026-05-01");
        await NameAsync(ids[1], "2026-05-01");
        await RateAsync(ids[0], SolverStrategyLevel.Beginner);

        var index = await _library.GetLabelsAsync(_collection);

        index.Single().Count.Should().Be(2);
        index.Single().Difficulties.Should().Equal("beginner");
    }

    [Fact]
    public async Task TestTheUnnamedAreOneGroupAtTheEnd()
    {
        var ids = await StoreAsync(3);
        await NameAsync(ids[2], "2026-05-01");
        foreach (string id in ids)
            await RateAsync(id, SolverStrategyLevel.Beginner);

        var index = await _library.GetLabelsAsync(_collection);

        index.Select(row => row.Label).Should().Equal("2026-05-01", null);
        index[1].Count.Should().Be(2, "the two nobody has named are one row, not two");
        index[1].Difficulties.Should().Equal("beginner");
    }

    [Fact]
    public async Task TestACollectionNobodyHasNamedAnythingInIsOneRow()
    {
        // What a collection that is not a series looks like: still worth asking, because the
        // difficulties are still the thing a screen has to offer from.
        var ids = await StoreAsync(3);
        await RateAsync(ids[0], SolverStrategyLevel.Beginner);
        await RateAsync(ids[1], SolverStrategyLevel.Expert);

        var index = await _library.GetLabelsAsync(_collection);

        index.Should().ContainSingle();
        index[0].Label.Should().BeNull();
        index[0].Count.Should().Be(3);
        index[0].Difficulties.Should().Equal("beginner", "expert");
    }

    [Fact]
    public async Task TestAnEmptyCollectionHasNoRowsAtAll()
    {
        (await _library.GetLabelsAsync(_collection)).Should().BeEmpty();
        (await _library.GetLabelsAsync("no-such-collection")).Should().BeEmpty();
    }

    #endregion
    #region Fetching by name

    [Fact]
    public async Task TestANameAndADifficultyReachOnePuzzle()
    {
        // The whole point of the index: what it offers is what can then be asked for.
        var ids = await StoreAsync(4);
        await NameAsync(ids[0], "2026-05-01");
        await NameAsync(ids[1], "2026-05-01");
        await NameAsync(ids[2], "2026-05-02");
        await NameAsync(ids[3], "2026-05-02");
        await RateAsync(ids[0], SolverStrategyLevel.Beginner);
        await RateAsync(ids[1], SolverStrategyLevel.Expert);
        await RateAsync(ids[2], SolverStrategyLevel.Beginner);
        await RateAsync(ids[3], SolverStrategyLevel.Expert);

        var page = await _library.ListAsync(new PuzzleFilterDto(
            CollectionId: _collection, Label: "2026-05-01", Difficulty: "expert"));

        page.Total.Should().Be(1);
        page.Puzzles.Single().Id.Should().Be(ids[1]);
    }

    [Fact]
    public async Task TestANameIsMatchedWholeRatherThanAsAPrefix()
    {
        // "2026-05-1" would otherwise mean eleven days, and a client stepping through dates would
        // hand back a puzzle from the wrong one without anything looking wrong.
        var ids = await StoreAsync(2);
        await NameAsync(ids[0], "2026-05-01");
        await NameAsync(ids[1], "2026-05-011");

        var page = await _library.ListAsync(
            new PuzzleFilterDto(CollectionId: _collection, Label: "2026-05-01"));

        page.Total.Should().Be(1);
        page.Puzzles.Single().Label.Should().Be("2026-05-01");
    }

    [Fact]
    public async Task TestANameNothingCarriesFindsNothingRatherThanEverything()
    {
        var ids = await StoreAsync(2);
        await NameAsync(ids[0], "2026-05-01");

        var page = await _library.ListAsync(
            new PuzzleFilterDto(CollectionId: _collection, Label: "2026-05-09"));

        page.Total.Should().Be(0);
        page.Puzzles.Should().BeEmpty();
    }

    [Fact]
    public async Task TestARandomPickHonoursTheName()
    {
        // The count behind a random pick shares the filter path with the listing, and a filter that
        // the count ignored would draw from the whole collection and skip into it.
        var ids = await StoreAsync(3);
        await NameAsync(ids[1], "2026-05-02");

        for (int attempt = 0; attempt < 5; attempt++)
        {
            var picked = await _library.RandomAsync(
                new PuzzleFilterDto(CollectionId: _collection, Label: "2026-05-02"));

            picked.Should().NotBeNull();
            picked!.Id.Should().Be(ids[1]);
        }
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// Stores <paramref name="count"/> distinct 9x9s in the collection and reports their public ids.
    /// <para>
    /// Each one drops a different clue from the same easy grid. Blanking the i-th <i>given</i>
    /// rather than the i-th character is what makes them different grids: most characters are
    /// already blank, so two such "changes" would produce one row and not two.
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<string>> StoreAsync(int count)
    {
        var ids = new List<string>();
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

    /// <summary>Names one stored puzzle, the way a person does.</summary>
    private Task NameAsync(string publicId, string label) =>
        _editor.SetLabelAsync(publicId, new PuzzleLabelRequestDto(label));

    /// <summary>
    /// Gives a stored puzzle a rating from the current catalogue. Written straight to the table:
    /// what the solve actually cost is not what these tests are about, only what it is filed under.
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

    #endregion
}
