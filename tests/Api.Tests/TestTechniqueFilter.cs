using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Repositories;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Which puzzles a player learning a technique is offered.
///
/// <para>
/// Two halves, and the second is the one that does the work. "Needed an X-Wing" is common and on
/// its own useless: most puzzles that need an X-Wing also need something the learner has never
/// seen, and being handed one of those is being handed a wall. So a match has to have used at
/// least one technique being learnt <i>and</i> nothing outside what the player already has.
/// </para>
/// <para>
/// Its own store rather than the shared fixture, because the point is four puzzles whose technique
/// lists differ in exactly one way each, and no corpus obliges with that. Nothing here is solved:
/// the clue strings only have to be four different strings, because what is under test is the
/// stored list rather than the solve that produced it.
/// </para>
/// </summary>
public class TestTechniqueFilter : IDisposable
{
    #region Fields

    private const string _reachable =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    private const string _outOfReach =
        "000000001000023045005100200002500010060002700800090000004200007030006000900080000";

    private const string _nothingToLearn =
        "100007090030020008009600500005300900010080002600004000300000010040000007007000300";

    private const string _abandoned =
        "000000010400000000020000000000050407008000300001090000300400200050100000000806000";

    private readonly string _path;
    private readonly PuzzleDbContext _context;
    private readonly PuzzleLibrary _library;
    private readonly string _catalogue = TechniqueMapper.CatalogueHash();

    /// <summary>What the player has already ticked.</summary>
    private static readonly string[] _known = ["full-house", "cross-hatching", "hidden-single"];

    private static readonly string[] _learning = ["x-wing"];

    /// <summary>
    /// The public ids the four puzzles were stored under. A listing names a puzzle by its id rather
    /// than by its clues, so these are what the assertions can see.
    /// </summary>
    private readonly string _reachableId, _outOfReachId, _nothingToLearnId, _abandonedId;

    #endregion
    #region Constructors

    public TestTechniqueFilter()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-technique-{Guid.NewGuid():N}.db");

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        _library = new PuzzleLibrary(_context, new GeometryCatalog());

        // the lesson: an x-wing, and nothing the player has not met
        _reachableId = Store(_reachable, true, "full-house", "cross-hatching", "hidden-single", "x-wing");

        // an x-wing, but the solve also needed a technique from four bands further on
        _outOfReachId = Store(_outOfReach, true, "full-house", "cross-hatching", "x-wing", "als-xz");

        // entirely within reach, and so has nothing to teach
        _nothingToLearnId = Store(_nothingToLearn, true, "full-house", "cross-hatching", "hidden-single");

        // an x-wing within reach, on a solve that never finished
        _abandonedId = Store(_abandoned, false, "full-house", "cross-hatching", "x-wing");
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
    public async Task TestOnlyThePuzzleWithinReachIsOffered()
    {
        var page = await _library.ListAsync(new PuzzleFilterDto(
            LearningSlugs: _learning, KnownSlugs: _known, PageSize: 100));

        page.Puzzles.Should().HaveCount(1);
        page.Puzzles[0].Id.Should().Be(_reachableId);
    }

    [Fact]
    public async Task TestAPuzzleNeedingSomethingUnknownIsLeftOut()
    {
        var page = await _library.ListAsync(new PuzzleFilterDto(
            LearningSlugs: _learning, KnownSlugs: _known, PageSize: 100));

        page.Puzzles.Should().NotContain(p => p.Id == _outOfReachId,
            "the als-xz would stop the learner dead, whatever the x-wing taught them");
    }

    [Fact]
    public async Task TestLearningTheUnknownTechniqueBringsItBack()
    {
        // the same puzzle, once the player has met the thing that put it out of reach
        var page = await _library.ListAsync(new PuzzleFilterDto(
            LearningSlugs: _learning, KnownSlugs: [.. _known, "als-xz"], PageSize: 100));

        page.Puzzles.Should().Contain(p => p.Id == _outOfReachId);
    }

    [Fact]
    public async Task TestAPuzzleThatNeverNeedsTheTechniqueIsLeftOut()
    {
        var page = await _library.ListAsync(new PuzzleFilterDto(
            LearningSlugs: _learning, KnownSlugs: _known, PageSize: 100));

        page.Puzzles.Should().NotContain(p => p.Id == _nothingToLearnId,
            "there is no lesson in a puzzle the player could already solve");
    }

    [Fact]
    public async Task TestASolveThatDidNotFinishIsNeverOffered()
    {
        var page = await _library.ListAsync(new PuzzleFilterDto(
            LearningSlugs: _learning, KnownSlugs: _known, PageSize: 100));

        page.Puzzles.Should().NotContain(p => p.Id == _abandonedId,
            "what a solve managed before giving up does not say the techniques were enough");

        // and the mask is not merely filtered out, it was never written
        _context.Ratings.Single(r => r.Puzzle!.Givens == _abandoned)
                .TechniqueMask.Should().BeNull();
    }

    [Fact]
    public async Task TestTheTechniqueBeingLearntCountsAsAllowed()
    {
        // named in Learning and not in Known, so a solve that used it must not fail its own test
        var page = await _library.ListAsync(new PuzzleFilterDto(
            LearningSlugs: _learning, KnownSlugs: _known, PageSize: 100));

        page.Puzzles.Should().ContainSingle();
    }

    [Fact]
    public async Task TestARandomDrawHonoursTheSameRule()
    {
        for (int i = 0; i < 5; i++)
        {
            var puzzle = await _library.RandomAsync(new PuzzleFilterDto(
                LearningSlugs: _learning, KnownSlugs: _known));

            puzzle.Should().NotBeNull();
            puzzle!.Values.Should().Be(_reachable);
        }
    }

    [Fact]
    public async Task TestAskingWhatIsKnownWithoutSayingWhatIsBeingLearntIsRefused()
    {
        // it reads like a narrower question and is a different one: "a puzzle I could already
        // solve" has no technique it has to contain, so answering it would teach nothing
        var act = () => _library.ListAsync(new PuzzleFilterDto(KnownSlugs: _known));

        (await act.Should().ThrowAsync<ArgumentException>())
            .WithMessage("*have to be named alongside*");
    }

    [Fact]
    public async Task TestATechniqueThisBuildDoesNotHaveIsRefusedRatherThanIgnored()
    {
        // ignoring it would quietly widen what the player is offered, which is the one direction
        // a teaching filter must not fail in
        var act = () => _library.ListAsync(new PuzzleFilterDto(
            LearningSlugs: ["sue-de-coq"], KnownSlugs: _known));

        (await act.Should().ThrowAsync<ArgumentException>())
            .WithMessage("*sue-de-coq*");
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// Stores a puzzle whose measured solve used exactly these techniques, and returns its id.
    /// </summary>
    /// <remarks>
    /// The counts are keyed by display name because that is how the store keys them, and the names
    /// are looked up rather than typed so that renaming a technique cannot leave this test
    /// asserting against a name nothing has any more.
    /// </remarks>
    private string Store(string clues, bool solved, params string[] slugs)
    {
        var puzzle = new PuzzleWriter(_context).StoreAsync("classic-9x9", clues)
                                              .GetAwaiter().GetResult().Puzzle;

        new PuzzleRepository(_context).SaveRatingAsync(new Rating
        {
            PuzzleId = puzzle.Id,
            EngineVersion = "test",
            CatalogueHash = _catalogue,
            MetricsVersion = Rating.CurrentMetricsVersion,
            Solved = solved,
            Level = SolverStrategyLevel.Advanced,
            MaxLevel = SolverStrategyLevel.Advanced,
            MaxScore = 140,
            TotalScore = 400,
            DeductionCount = slugs.Length,
            TechniqueCount = slugs.Length,
            CellsLeft = solved ? 0 : 41,
            StepCount = slugs.Length,
            StrategyCounts = slugs.ToDictionary(NameOf, _ => 1),
            RatedAt = DateTimeOffset.UtcNow
        }).GetAwaiter().GetResult();

        return puzzle.PublicId;
    }

    private static string NameOf(string slug) =>
        StrategyFactory.Create().First(s => TechniqueCatalogue.SlugOf(s) == slug).Name;

    #endregion
}
