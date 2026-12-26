using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Repositories;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// What a total-score bound is allowed to reach.
/// <para>
/// A score is what a solve cost. On a solve that did not finish, the stored total is the sum over
/// the deductions the catalogue managed before it stopped — which measures how far it got rather
/// than how hard the puzzle is, and measures it backwards: a puzzle abandoned two cells from the
/// end totals more than one abandoned on the first move. Both of those really are in the bundled
/// corpora, and before this the second answered "total score 400 to 600" alongside puzzles that
/// genuinely cost that much.
/// </para>
/// <para>
/// Its own store rather than the shared fixture, because the ratings here are written by hand: the
/// point is two puzzles with the same total and different fates, which no corpus obliges with.
/// </para>
/// </summary>
public class TestScoreFilter : IDisposable
{
    #region Fields

    private const string _finished =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    /// <summary>The clues of an SE 11.90 puzzle: one contradiction chain and then nothing.</summary>
    private const string _abandoned =
        "000000001000023045005100200002500010060002700800090000004200007030006000900080000";

    /// <summary>The same total against both, so only the fate can tell them apart.</summary>
    private const int _score = 500;

    private readonly string _path;
    private readonly PuzzleDbContext _context;
    private readonly PuzzleLibrary _library;
    private readonly string _catalogue = TechniqueMapper.CatalogueHash();

    public TestScoreFilter()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-score-{Guid.NewGuid():N}.db");

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        _library = new PuzzleLibrary(_context, new GeometryCatalog());

        Store(_finished, solved: true, cellsLeft: 0).GetAwaiter().GetResult();
        Store(_abandoned, solved: false, cellsLeft: 58).GetAwaiter().GetResult();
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
    #region Tests

    [Fact]
    public async Task TestAScoreBoundOnlyReachesThePuzzlesASolveGotThrough()
    {
        var page = await _library.ListAsync(
            new PuzzleFilterDto(MinTotalScore: _score, MaxTotalScore: _score, PageSize: 100));

        page.Puzzles.Should().HaveCount(1, "both are filed at 500 and only one of them cost it");
        page.Puzzles.Should().OnlyContain(p => p.Rating!.Solved);
        page.Total.Should().Be(1);
    }

    [Fact]
    public async Task TestTheOneNoSolveGotThroughIsStillFindable()
    {
        var page = await _library.ListAsync(new PuzzleFilterDto(Difficulty: "machine", PageSize: 100));

        page.Puzzles.Should().HaveCount(1);
        page.Puzzles.Should().OnlyContain(p => !p.Rating!.Solved);

        // and what it is worth knowing about it is how far the catalogue got, which is stored
        page.Puzzles[0].Rating!.Metrics!.CellsLeft.Should().Be(58);
    }

    [Fact]
    public async Task TestAScoreAndMachineTogetherAreRefusedRatherThanAnswered()
    {
        // Answering this would mean picking one of two readings and hiding the choice. Returning
        // nothing would blame the library for what the filter asked.
        var act = () => _library.ListAsync(
            new PuzzleFilterDto(Difficulty: "machine", MinTotalScore: _score));

        (await act.Should().ThrowAsync<ArgumentException>())
            .WithMessage("*cannot be asked for together*");
    }

    [Fact]
    public async Task TestAScoreBoundStillTakesADifficultyAlongsideIt()
    {
        var level = _context.Ratings.Single(r => r.Solved).Level.ToString();

        var page = await _library.ListAsync(new PuzzleFilterDto(
            Difficulty: level, MinTotalScore: _score, MaxTotalScore: _score, PageSize: 100));

        page.Puzzles.Should().HaveCount(1, "a level and a cost are both questions about a solve");
    }

    [Fact]
    public async Task TestARandomPickHonoursTheSameRule()
    {
        // the random pick goes through the same query, so it must not be able to answer a cost with
        // a puzzle that never had one
        for (int i = 0; i < 5; i++)
        {
            var puzzle = await _library.RandomAsync(
                new PuzzleFilterDto(MinTotalScore: _score, MaxTotalScore: _score));

            puzzle.Should().NotBeNull();
            puzzle!.Rating!.Solved.Should().BeTrue();
        }
    }

    #endregion
    #region Private and protected members

    private async Task Store(string clues, bool solved, int cellsLeft)
    {
        var (puzzle, _) = await new PuzzleWriter(_context).StoreAsync("classic-9x9", clues);

        await new PuzzleRepository(_context).SaveRatingAsync(new Rating
        {
            PuzzleId = puzzle.Id,
            EngineVersion = "test",
            CatalogueHash = _catalogue,
            MetricsVersion = Rating.CurrentMetricsVersion,
            Solved = solved,
            Level = SolverStrategyLevel.Expert,
            MaxLevel = SolverStrategyLevel.Expert,
            MaxScore = _score,
            TotalScore = _score,
            DeductionCount = 1,
            TechniqueCount = 1,
            CellsLeft = cellsLeft,
            StepCount = 1,
            RatedAt = DateTimeOffset.UtcNow
        });
    }

    #endregion
}
